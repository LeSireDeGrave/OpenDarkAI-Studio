using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Odai;

public static class Structured
{
    private static readonly string[] Types = ["object", "array", "string", "integer", "number", "boolean", "null"];

    private static ApiFault InvalidSchema() => new(400, "unsupported_schema", "JSON Schema en dehors du sous-ensemble pris en charge.");

    public static void CheckSchema(JsonElement schema, int depth = 0)
    {
        if (depth > 12 || schema.ValueKind != JsonValueKind.Object ||
            !schema.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            !Types.Contains(type.GetString()) || schema.EnumerateObject().Select(p => p.Name).Distinct().Count() != schema.EnumerateObject().Count())
            throw InvalidSchema();
        var kind = type.GetString();
        foreach (var prop in schema.EnumerateObject())
        {
            switch (prop.Name)
            {
                case "type": break;
                case "properties" when kind == "object" && prop.Value.ValueKind == JsonValueKind.Object:
                    if (prop.Value.EnumerateObject().Select(p => p.Name).Distinct().Count() != prop.Value.EnumerateObject().Count())
                        throw InvalidSchema();
                    foreach (var property in prop.Value.EnumerateObject()) CheckSchema(property.Value, depth + 1);
                    break;
                case "required" when kind == "object" && prop.Value.ValueKind == JsonValueKind.Array:
                    var names = prop.Value.EnumerateArray().ToArray();
                    if (names.Any(v => v.ValueKind != JsonValueKind.String) ||
                        names.Select(v => v.GetString()).Distinct().Count() != names.Length ||
                        names.Any(v => !schema.TryGetProperty("properties", out var props) ||
                            props.ValueKind != JsonValueKind.Object || !props.TryGetProperty(v.GetString()!, out _)))
                        throw InvalidSchema();
                    break;
                case "additionalProperties" when kind == "object" && prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    break;
                case "items" when kind == "array":
                    CheckSchema(prop.Value, depth + 1);
                    break;
                case "enum" when prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0:
                    break;
                default: throw InvalidSchema();
            }
        }
    }

    public static bool Matches(JsonElement schema, JsonElement value)
    {
        var type = schema.GetProperty("type").GetString();
        var rightType = type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var n) && decimal.Truncate(n) == n,
            "number" => value.ValueKind == JsonValueKind.Number,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => false
        };
        if (!rightType || schema.TryGetProperty("enum", out var enumeration) &&
            !enumeration.EnumerateArray().Any(option => JsonElement.DeepEquals(option, value))) return false;

        if (type == "object")
        {
            if (schema.TryGetProperty("required", out var required) &&
                required.EnumerateArray().Any(r => !value.TryGetProperty(r.GetString()!, out _))) return false;
            var known = schema.TryGetProperty("properties", out var properties);
            var closed = schema.TryGetProperty("additionalProperties", out var extra) && extra.ValueKind == JsonValueKind.False;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in value.EnumerateObject())
            {
                if (!seen.Add(field.Name)) return false;
                if (known && properties.TryGetProperty(field.Name, out var property))
                {
                    if (!Matches(property, field.Value)) return false;
                }
                else if (closed) return false;
            }
        }
        if (type == "array" && schema.TryGetProperty("items", out var items))
            return value.EnumerateArray().All(item => Matches(items, item));
        return true;
    }

    public static JsonElement ValidateAnswer(JsonElement schema, string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            if (Matches(schema, document.RootElement)) return document.RootElement.Clone();
        }
        catch (JsonException) { }
        throw new ApiFault(502, "invalid_structured_output", "La sortie du modèle ne respecte pas le schéma.");
    }
}

public sealed class WorkQueue
{
    private readonly SemaphoreSlim pending;
    private readonly SemaphoreSlim running;
    private int active;
    private readonly ConcurrentDictionary<(string Owner, Guid Id), CancellationTokenSource> jobs = new();

    public WorkQueue(int concurrency, int queue)
    {
        pending = new(concurrency + queue, concurrency + queue);
        running = new(concurrency, concurrency);
        Concurrency = concurrency;
        QueueCapacity = queue;
    }

    public int InFlight => jobs.Count;
    public int Active => Volatile.Read(ref active);
    public int Concurrency { get; }
    public int QueueCapacity { get; }

    public async Task Run(string owner, Guid id, int? timeoutMs, CancellationToken disconnect,
        Func<CancellationToken, Task> work, CancellationToken stopping = default)
    {
        var timeout = timeoutMs ?? 90_000;
        if (timeout is < 1 or > 300_000) throw new ApiFault(400, "invalid_timeout", "Délai accepté : 1 à 300 000 ms.");
        disconnect.ThrowIfCancellationRequested();
        if (stopping.IsCancellationRequested) throw Stopping();
        if (!pending.Wait(0)) throw new ApiFault(429, "queue_full", "File d’attente saturée.");
        using var explicitCancel = new CancellationTokenSource();
        using var deadline = new CancellationTokenSource(timeout);
        using var combined = CancellationTokenSource.CreateLinkedTokenSource(disconnect, deadline.Token, explicitCancel.Token, stopping);
        var key = (owner, id);
        var registered = false;
        var acquired = false;
        try
        {
            if (!jobs.TryAdd(key, explicitCancel)) throw new ApiFault(409, "duplicate_request", "Identifiant déjà actif.");
            registered = true;
            await running.WaitAsync(combined.Token);
            acquired = true;
            Interlocked.Increment(ref active);
            stopping.ThrowIfCancellationRequested();
            combined.Token.ThrowIfCancellationRequested();
            await work(combined.Token);
        }
        catch (OperationCanceledException) when (!disconnect.IsCancellationRequested)
        {
            if (stopping.IsCancellationRequested) throw Stopping();
            throw explicitCancel.IsCancellationRequested
                ? new ApiFault(409, "cancelled", "Traitement annulé.")
                : new ApiFault(504, "timeout", "Délai expiré.");
        }
        finally
        {
            if (acquired)
            {
                Interlocked.Decrement(ref active);
                running.Release();
            }
            if (registered) jobs.TryRemove(key, out _);
            pending.Release();
        }
    }

    private static ApiFault Stopping() => new(503, "service_stopping", "Service en cours d’arrêt.");

    public bool Cancel(string owner, Guid id)
    {
        if (!jobs.TryGetValue((owner, id), out var token)) return false;
        try { token.Cancel(); return true; }
        catch (ObjectDisposedException) { return false; }
    }
}

public static class Identity
{
    public static Dictionary<string, byte[]> Read(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("ODAI_CLIENTS requis.");
        using var document = JsonDocument.Parse(raw);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            document.RootElement.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() !=
            document.RootElement.EnumerateObject().Count())
            throw new InvalidOperationException("Identités ODAI_CLIENTS invalides ou dupliquées.");
        var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? throw new InvalidOperationException("ODAI_CLIENTS invalide.");
        if (keys.Count is < 1 or > 16 || keys.Keys.Any(k => !ValidId(k)) ||
            keys.Values.Any(k => k is null || k.Length is < 32 or > 128 ||
                k.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) ||
            keys.Values.Distinct(StringComparer.Ordinal).Count() != keys.Count)
            throw new InvalidOperationException("Identités ou secrets ODAI_CLIENTS invalides ou dupliqués.");
        return keys.ToDictionary(p => p.Key, p => Hash(p.Value), StringComparer.Ordinal);
    }

    public static bool ValidId(string? value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string? Authenticate(Dictionary<string, byte[]> keys, string authorization)
    {
        if (!authorization.StartsWith("Bearer ", StringComparison.Ordinal) || authorization.Length > 135) return null;
        var hash = Hash(authorization[7..]);
        string? identity = null;
        foreach (var entry in keys)
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Value)) identity = entry.Key;
        return identity;
    }

    public static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
