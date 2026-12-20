using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Odai;

internal sealed class LmStudio : IAiProvider, IDisposable
{
    private static readonly SocketsHttpHandler Transport = LocalAddress.Transport();
    private readonly HttpClient http;
    private LocalModel[]? inventory;
    public string Id => "lm-studio";
    public string VectorIdentity => Id + "|" + http.BaseAddress!.AbsoluteUri;
    internal string ApiVersion { get; private set; } = "api/v1";

    internal LmStudio(Uri address, string? token)
    {
        if (token is not null && (token.Length > 1024 || token.Any(c => c <= ' ' || c >= '\x7f')))
            throw new ApiFault(400, "invalid_provider_token", "Jeton du fournisseur invalide.");
        http = new HttpClient(Transport, disposeHandler: false)
        {
            BaseAddress = address, Timeout = Timeout.InfiniteTimeSpan
        };
        if (!string.IsNullOrEmpty(token))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<HttpResponseMessage> Send(string path, object? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ApiFault(401, "provider_authentication", "Le fournisseur local demande une authentification."),
            HttpStatusCode.NotFound when path == "/api/v1/models" =>
                new ApiFault(404, "native_inventory_missing", "Inventaire natif indisponible."),
            _ when body is null => LocalAddress.Unexpected(),
            HttpStatusCode.NotFound => new ApiFault(404, "model_missing", "Modèle local indisponible."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                new ApiFault(422, "provider_rejected", "LM Studio a refusé la requête."),
            _ => new ApiFault(502, "provider_error", "LM Studio a renvoyé une erreur.")
        };
    }

    private async Task<JsonDocument> Read(string path, object? body, CancellationToken token)
    {
        using var response = await Send(path, body, token);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    internal async Task<LocalModel[]> Inventory(CancellationToken token)
    {
        if (inventory is not null) return inventory;
        try
        {
            using var json = await Read("/api/v1/models", null, token);
            inventory = json.RootElement.GetProperty("models").EnumerateArray().Where(m => !Ollama.IsRemote(m))
                .SelectMany(NativeModels).DistinctBy(m => m.Model.Name, StringComparer.Ordinal).ToArray();
        }
        catch (ApiFault e) when (e.Code == "native_inventory_missing")
        {
            using var json = await Read("models", null, token);
            if (Text(json.RootElement, "object") != "list") throw LocalAddress.Unexpected();
            inventory = json.RootElement.GetProperty("data").EnumerateArray().Where(m => !Ollama.IsRemote(m))
                .Select(m => new LocalModel(new(m.GetProperty("id").GetString() ?? throw new JsonException(), "", 0),
                    new([], null, false), false)).ToArray();
            ApiVersion = "v1/models";
        }
        return inventory;
    }

    private static IEnumerable<LocalModel> NativeModels(JsonElement model)
    {
        var key = model.GetProperty("key").GetString() ?? throw new JsonException();
        var size = model.GetProperty("size_bytes").GetInt64();
        var type = model.GetProperty("type").GetString();
        if (size <= 0 || key.Length == 0) yield break;
        var options = type switch
        {
            "llm" => new ModelOptions(["completion"], null),
            "embedding" => new ModelOptions(["embedding"], null),
            "decision" => new ModelOptions([], null),
            _ => new ModelOptions([], null, false)
        };
        if (model.TryGetProperty("quantization", out var quantization) && quantization.ValueKind == JsonValueKind.Object)
            options = options with { Quantization = Text(quantization, "name") };
        var signature = JsonSerializer.Serialize(new
        {
            key, size, type, publisher = Text(model, "publisher"), architecture = Text(model, "architecture"),
            quantization = quantization.ValueKind != JsonValueKind.Undefined ? quantization.GetRawText() : null
        });
        var instances = model.GetProperty("loaded_instances").EnumerateArray().Where(i => !Ollama.IsRemote(i)).ToArray();
        var context = Number(model, "max_context_length");
        foreach (var instance in instances)
        {
            var name = instance.GetProperty("id").GetString() ?? throw new JsonException();
            if (name.Length == 0) continue;
            var configuration = instance.TryGetProperty("config", out var config) ? config.GetRawText() : "";
            yield return new(new(name, LocalAddress.Digest(name == key ? signature : signature + configuration), size), options,
                Context: Number(config, "context_length") ?? context, LoadedContext: Number(config, "context_length"));
        }
        yield return new(new(key, LocalAddress.Digest(signature), size), options, Context: context);
    }

    public async Task<string> Version(CancellationToken token)
    {
        await Inventory(token);
        return ApiVersion;
    }

    public async Task<Model[]> Models(CancellationToken token) =>
        (await Inventory(token)).Select(m => m.Model).ToArray();

    public Task<ResidentModel[]> Residents(CancellationToken token) => Task.FromResult(Array.Empty<ResidentModel>());

    public async Task<string[]> Capabilities(string model, CancellationToken token)
    {
        var entry = (await Inventory(token)).SingleOrDefault(m => m.Model.Name == model)
            ?? throw new ApiFault(404, "model_missing", "Modèle local indisponible.");
        if (!entry.Options.CapabilitiesKnown) throw new ApiFault(422, "capability_unknown", "Capacités du modèle inconnues.");
        return entry.Options.Capabilities;
    }

    public async IAsyncEnumerable<Delta> Chat(string model, Message[] messages, bool think, int context,
        int maxTokens, JsonElement? schema, double temperature, [EnumeratorCancellation] CancellationToken token,
        int? keepAliveSeconds = null)
    {
        if ((await Inventory(token)).First(m => m.Model.Name == model).Context is int loaded && context > loaded)
            throw new ApiFault(422, "provider_context", "Le contexte LM Studio est inférieur au contexte demandé.");
        var request = new Dictionary<string, object?>
        {
            ["model"] = model, ["messages"] = messages, ["stream"] = true,
            ["max_tokens"] = maxTokens, ["temperature"] = temperature
        };
        if (schema is not null)
            request["response_format"] = new { type = "json_schema", json_schema = new { name = "response", strict = true, schema } };
        using var response = await Send("chat/completions", request, token);
        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw LocalAddress.Unexpected();
        await using var body = await response.Content.ReadAsStreamAsync(token);
        using var reader = new StreamReader(body);
        string? reason = null;
        var data = new System.Text.StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0) data.Append('\n');
                data.Append(line.AsSpan(5).TrimStart());
                if (data.Length > 262144) throw LocalAddress.Unexpected();
            }
            if (line.Length != 0 || data.Length == 0) continue;
            var payload = data.ToString();
            data.Clear();
            if (payload == "[DONE]")
            {
                if (reason is null) break;
                yield return new Delta(null, null, true, reason, null);
                yield break;
            }
            using var json = JsonDocument.Parse(payload);
            var chunk = json.RootElement;
            if (chunk.TryGetProperty("error", out _))
                throw new ApiFault(502, "provider_error", "LM Studio a interrompu le traitement.");
            foreach (var choice in chunk.GetProperty("choices").EnumerateArray())
            {
                reason = Text(choice, "finish_reason") ?? reason;
                if (choice.TryGetProperty("delta", out var delta) && Text(delta, "content") is { Length: > 0 } content)
                    yield return new Delta(content, null, false, null, null);
            }
        }
        throw new ApiFault(502, "incomplete_stream", "Flux LM Studio incomplet.");
    }

    public async Task<Embedding> Embed(string model, string[] input, CancellationToken token)
    {
        using var data = await Read("embeddings", new { model, input, encoding_format = "float" }, token);
        var root = data.RootElement;
        var items = root.GetProperty("data").EnumerateArray().OrderBy(e => e.GetProperty("index").GetInt32()).ToArray();
        if (items.Length != input.Length || items.Where((e, i) => e.GetProperty("index").GetInt32() != i).Any())
            throw LocalAddress.Unexpected();
        var vectors = items.Select(e => e.GetProperty("embedding").Deserialize<float[]>() ?? throw new JsonException()).ToArray();
        if (vectors[0].Length == 0 || vectors.Any(v => v.Length != vectors[0].Length || v.Any(x => !float.IsFinite(x))))
            throw new ApiFault(502, "invalid_embeddings", "Vecteurs LM Studio inattendus.");
        return new Embedding(vectors, null, root.TryGetProperty("usage", out var usage) &&
            usage.TryGetProperty("prompt_tokens", out var tokens) ? tokens.GetInt32() : null);
    }

    private static string? Text(JsonElement node, string key) =>
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int? Number(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var number) &&
        number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) && value > 0 ? value : null;

    public void Dispose() => http.Dispose();
}
