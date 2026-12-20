using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Odai;

public sealed record Message(string Role, string Content);
public sealed record ChatRequest(string? Model, Message[] Messages, string? System, string? Language,
    string? Thinking, int? Context, int? MaxTokens, JsonElement? Schema, int? TimeoutMs, string? Provider,
    double? Temperature = null, string? Endpoint = null, string? ApiToken = null, int? KeepAliveSeconds = null);
public sealed record EmbedRequest(string? Model, string[] Input, int? TimeoutMs, string? Provider,
    string? Endpoint = null, string? ApiToken = null);
public sealed record Metrics(int? InputTokens, int? OutputTokens, double? TokensPerSecond, double? LoadMs,
    double? PromptMs = null, double? GenerationMs = null, double? EngineTotalMs = null);
public sealed record Delta(string? Content, string? Thinking, bool Done, string? Reason, Metrics? Metrics);
public sealed record Model(string Name, string Digest, long Size);
public sealed record ModelOptions(string[] Capabilities, bool? CanDisableThinking, bool CapabilitiesKnown = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quantization = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ContextLength = null);
public sealed record LocalModel(Model Model, ModelOptions Options, bool LocalVerified = true, int? Context = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LoadedContext = null);
public sealed record LocalTarget(string? Provider = null, string? Endpoint = null, string? ApiToken = null, bool Inventory = true, bool IncludeResidents = false);
public sealed record ResidentModel(string Name, long Bytes, long VramBytes, int Context);
public sealed record Embedding(float[][] Vectors, double? DurationMs, int? InputTokens);

public sealed class ApiFault(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public interface IAiProvider
{
    string Id { get; }
    string VectorIdentity => Id;
    Task<string> Version(CancellationToken token);
    Task<Model[]> Models(CancellationToken token);
    Task<ResidentModel[]> Residents(CancellationToken token);
    Task<string[]> Capabilities(string model, CancellationToken token);
    IAsyncEnumerable<Delta> Chat(string model, Message[] messages, bool think, int context, int maxTokens,
        JsonElement? schema, double temperature, CancellationToken token, int? keepAliveSeconds = null);
    Task<Embedding> Embed(string model, string[] input, CancellationToken token);
}

public sealed class Providers(Ollama local)
{
    public static readonly string[] Known = ["ollama-local", "lm-studio", "ollama-remote", "openai", "anthropic", "mistral", "gemini"];

    public IDisposable? Resolve(string? id, string? endpoint, string? apiToken, out IAiProvider provider)
    {
        switch (id)
        {
            case null or "ollama-local":
                if (!string.IsNullOrEmpty(apiToken))
                    throw new ApiFault(400, "invalid_provider_token", "Ce fournisseur ne prend pas de jeton.");
                var address = LocalAddress.Parse(endpoint, LocalAddress.Ollama, false);
                if (address.AbsoluteUri == LocalAddress.Ollama) { provider = local; return null; }
                var alternate = new Ollama(address);
                provider = alternate;
                return alternate;
            case "lm-studio":
                var lm = new LmStudio(LocalAddress.Parse(endpoint, LocalAddress.LmStudio, true), apiToken);
                provider = lm;
                return lm;
            default:
                throw new ApiFault(400, "provider_disabled", "Ce fournisseur est désactivé.");
        }
    }
}

public static class LocalAddress
{
    public const string Ollama = "http://127.0.0.1:11434/";
    public const string LmStudio = "http://127.0.0.1:1234/v1/";

    public static Uri Parse(string? value, string fallback, bool openAi)
    {
        if (!Uri.TryCreate(value ?? fallback, UriKind.Absolute, out var uri) || uri.Scheme != "http" ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.Port == 0 ||
            uri.Host is not ("127.0.0.1" or "localhost" or "[::1]") ||
            (uri.AbsolutePath != "/" && (!openAi || uri.AbsolutePath is not ("/v1" or "/v1/"))))
            throw new ApiFault(400, "invalid_local_address", "Utilisez une adresse HTTP de boucle locale.");
        return new UriBuilder("http", uri.Host == "localhost" ? "127.0.0.1" : uri.Host,
            uri.Port, openAi ? "/v1/" : "/").Uri;
    }

    internal static SocketsHttpHandler Transport() => new()
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(3)
    };

    internal static ApiFault Unexpected() => new(502, "unexpected_provider", "Réponse inattendue du service local.");

    internal static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

public sealed class Ollama : IAiProvider, IDisposable
{
    private static readonly SocketsHttpHandler Transport = LocalAddress.Transport();
    private readonly HttpClient http;

    public Ollama() : this(new Uri(LocalAddress.Ollama)) { }

    internal Ollama(Uri address)
    {
        http = new HttpClient(Transport, disposeHandler: false)
        {
            BaseAddress = address, Timeout = Timeout.InfiniteTimeSpan
        };
    }

    internal Ollama(HttpMessageHandler transport)
    {
        http = new HttpClient(transport)
        {
            BaseAddress = new Uri("http://127.0.0.1:11434/"), Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public string Id => "ollama-local";
    public string VectorIdentity => Id + "|" + http.BaseAddress!.AbsoluteUri;

    private async Task<HttpResponseMessage> Send(string path, object? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        if (path == "api/chat" && (int)status >= 400)
        {
            using var failed = response;
            using var reader = new StreamReader(await failed.Content.ReadAsStreamAsync(token));
            var buffer = new char[2048];
            var count = await reader.ReadBlockAsync(buffer.AsMemory(), token);
            if (IsMemoryError(new string(buffer, 0, count))) throw MemoryError();
        }
        response.Dispose();
        throw status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ApiFault(401, "provider_authentication", "Le fournisseur local demande une authentification."),
            _ when path is "api/version" or "api/tags" => LocalAddress.Unexpected(),
            HttpStatusCode.NotFound => new ApiFault(404, "model_missing", "Modèle local indisponible."),
            HttpStatusCode.BadRequest => new ApiFault(422, "provider_rejected", "Ollama a refusé la requête."),
            _ => new ApiFault(502, "provider_error", "Ollama a renvoyé une erreur.")
        };
    }

    private static bool IsMemoryError(string? error) => error is not null &&
        (error.Contains("out of memory", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("more system memory", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("not enough memory", StringComparison.OrdinalIgnoreCase));

    private static ApiFault MemoryError() => new(502, "provider_memory", "Ollama signale une mémoire insuffisante.");

    private async Task<JsonDocument> Read(string path, object? body, CancellationToken token)
    {
        using var response = await Send(path, body, token);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    public async Task<string> Version(CancellationToken token)
    {
        using var data = await Read("api/version", null, token);
        return data.RootElement.TryGetProperty("version", out var version) &&
            version.ValueKind == JsonValueKind.String && version.GetString() is { Length: > 0 } value &&
            char.IsAsciiDigit(value[0]) ? value : throw LocalAddress.Unexpected();
    }

    public async Task<Model[]> Models(CancellationToken token)
    {
        using var data = await Read("api/tags", null, token);
        return data.RootElement.GetProperty("models").EnumerateArray().Where(IsLocalModel).Select(m => new Model(
            m.GetProperty("name").GetString()!, m.GetProperty("digest").GetString()!,
            m.GetProperty("size").GetInt64())).ToArray();
    }

    public async Task<ResidentModel[]> Residents(CancellationToken token)
    {
        using var data = await Read("api/ps", null, token);
        return data.RootElement.GetProperty("models").EnumerateArray().Select(m => new ResidentModel(
            m.GetProperty("name").GetString()!, m.GetProperty("size").GetInt64(),
            m.GetProperty("size_vram").GetInt64(), Int(m, "context_length") ?? 0)).ToArray();
    }

    public async Task<string[]> Capabilities(string model, CancellationToken token)
    {
        var options = await ModelControls(model, token);
        if (!options.CapabilitiesKnown) throw new ApiFault(422, "capability_unknown", "Capacités du modèle inconnues.");
        return options.Capabilities;
    }

    public async Task<ModelOptions> ModelControls(string model, CancellationToken token)
    {
        using var data = await Read("api/show", new { model }, token);
        var root = data.RootElement;
        if (!root.TryGetProperty("capabilities", out var declared) || declared.ValueKind != JsonValueKind.Array)
            return new([], null, false);
        var capabilities = declared.EnumerateArray().Select(v => v.GetString()!).ToArray();
        bool? canDisable = !capabilities.Contains("thinking") ? true : null;
        if (root.TryGetProperty("thinking", out var thinking) && thinking.ValueKind == JsonValueKind.Object &&
            thinking.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array)
            canDisable = values.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.False);
        var quantization = root.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object
            ? Text(details, "quantization_level") : null;
        int? contextLength = null;
        if (root.TryGetProperty("model_info", out var info) && info.ValueKind == JsonValueKind.Object)
            foreach (var property in info.EnumerateObject())
                if (property.Name.EndsWith(".context_length", StringComparison.Ordinal) &&
                    property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetInt32(out var length) && length > 0)
                    contextLength = contextLength is int known ? Math.Min(known, length) : length;
        return new ModelOptions(capabilities, canDisable, Quantization: quantization, ContextLength: contextLength);
    }

    public async IAsyncEnumerable<Delta> Chat(string model, Message[] messages, bool think, int context,
        int maxTokens, JsonElement? schema, double temperature, [EnumeratorCancellation] CancellationToken token,
        int? keepAliveSeconds = null)
    {
        var request = new Dictionary<string, object?>
        {
            ["model"] = model, ["messages"] = messages, ["stream"] = true, ["think"] = think,
            ["keep_alive"] = keepAliveSeconds is int seconds ? seconds : "2m",
            ["options"] = new { num_ctx = context, num_predict = maxTokens, temperature }
        };
        if (schema is not null) request.Add("format", schema);
        using var response = await Send("api/chat", request, token);
        await using var body = await response.Content.ReadAsStreamAsync(token);
        using var reader = new StreamReader(body);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            using var json = JsonDocument.Parse(line);
            var e = json.RootElement;
            if (e.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String && IsMemoryError(error.GetString())) throw MemoryError();
                throw new ApiFault(502, "provider_error", "Ollama a interrompu le traitement.");
            }
            var done = e.GetProperty("done").GetBoolean();
            var hasMessage = e.TryGetProperty("message", out var message);
            var count = Int(e, "eval_count");
            var duration = Long(e, "eval_duration");
            var metrics = done ? new Metrics(Int(e, "prompt_eval_count"), count,
                duration > 0 && count is int n ? n * 1e9 / duration.Value : null,
                Long(e, "load_duration") / 1e6, Long(e, "prompt_eval_duration") / 1e6,
                duration / 1e6, Long(e, "total_duration") / 1e6) : null;
            yield return new Delta(hasMessage ? Text(message, "content") : null,
                hasMessage ? Text(message, "thinking") : null, done, Text(e, "done_reason"), metrics);
            if (done) yield break;
        }
        throw new ApiFault(502, "incomplete_stream", "Flux Ollama incomplet.");
    }

    public async Task<Embedding> Embed(string model, string[] input, CancellationToken token)
    {
        using var data = await Read("api/embed", new { model, input, truncate = false, options = new { num_ctx = 4096 } }, token);
        var root = data.RootElement;
        var vectors = root.GetProperty("embeddings").Deserialize<float[][]>() ?? throw new JsonException();
        if (vectors.Length != input.Length || vectors.Length == 0 || vectors[0] is not { Length: > 0 } ||
            vectors.Any(v => v is null || v.Length != vectors[0].Length || v.Any(x => !float.IsFinite(x))))
            throw new ApiFault(502, "invalid_embeddings", "Vecteurs Ollama inattendus.");
        return new Embedding(vectors, Long(root, "total_duration") / 1e6, Int(root, "prompt_eval_count"));
    }

    private static bool IsLocalModel(JsonElement model)
    {
        var name = model.GetProperty("name").GetString() ?? "";
        return name.Length > 0 && !name.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) &&
            !name.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) && !IsRemote(model);
    }

    internal static bool IsRemote(JsonElement model) => model.EnumerateObject().Any(p =>
        (p.Name is "remote_host" or "remote_model" or "remote_url" or "cloud" or "is_cloud" or "is_remote" or "remote" &&
        p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False) &&
        (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString() != "")) ||
        (p.Name is "source" or "location" && p.Value.ValueKind == JsonValueKind.String &&
        p.Value.GetString() is "remote" or "cloud" or "lm-link"));

    private static string? Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) ? v.GetString() : null;
    private static int? Int(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : null;
    private static long? Long(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.TryGetInt64(out var n) ? n : null;
    public void Dispose() => http.Dispose();
}
