using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Odai;

if (args.FirstOrDefault() == "demo") return await Demo.Run(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "self-test") return await SelfTest.Run();

var credentials = Identity.Read(Environment.GetEnvironmentVariable("ODAI_CLIENTS"));
var port = ConfigurationValue("ODAI_PORT", 11435, 1024, 65535);
var queue = new WorkQueue(ConfigurationValue("ODAI_CONCURRENCY", 1, 1, 4), ConfigurationValue("ODAI_QUEUE", 8, 0, 32));
var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
builder.Configuration.Sources.Clear();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 256 * 1024;
    options.Limits.MaxConcurrentConnections = 64;
    options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
    options.Listen(IPAddress.Loopback, port, listener => listener.Protocols = HttpProtocols.Http1);
});
var app = builder.Build();
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine($"ODAI écoute sur 127.0.0.1:{port}."));
if (args.Contains("--stop-on-stdin", StringComparer.Ordinal))
    _ = Task.Run(async () =>
    {
        await Console.In.ReadLineAsync();
        app.Lifetime.StopApplication();
    });
using var ollama = new Ollama();
var providers = new Providers(ollama);
var index = new LocalIndex();
var wire = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var instanceId = Guid.NewGuid();

app.Use(async (http, next) =>
{
    try
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (http.Request.Host.ToUriComponent() != $"127.0.0.1:{port}" ||
            http.Request.Headers.ContainsKey("Origin") || http.Request.Headers.ContainsKey("Upgrade") ||
            http.Request.Headers.Keys.Any(k => k.Equals("Forwarded", StringComparison.OrdinalIgnoreCase) ||
                k.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase)) ||
            !IPAddress.Loopback.Equals(http.Connection.RemoteIpAddress))
            throw new ApiFault(403, "local_only", "Accès local direct requis.");
        var authorization = http.Request.Headers.Authorization;
        var owner = authorization.Count == 1 ? Identity.Authenticate(credentials, authorization.ToString()) : null;
        if (owner is null) throw new ApiFault(401, "unauthorized", "Authentification requise.");
        http.Items["owner"] = owner;
        await next(http);
    }
    catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { }
    catch (Exception error)
    {
        if (http.RequestAborted.IsCancellationRequested) return;
        var fault = error switch
        {
            ApiFault supplied => supplied,
            Microsoft.AspNetCore.Http.BadHttpRequestException bad => new ApiFault(bad.StatusCode, "invalid_http", "Requête HTTP invalide."),
            HttpRequestException or IOException => new ApiFault(503, "provider_unavailable", "Transport fournisseur indisponible."),
            JsonException => new ApiFault(502, "provider_protocol", "Réponse fournisseur illisible."),
            _ => new ApiFault(500, "internal_error", "Erreur interne.")
        };
        var body = new { type = "error", code = fault.Code, message = fault.Message };
        if (http.Response.HasStarted) await Event(http, body, http.RequestAborted);
        else
        {
            http.Response.StatusCode = fault.Status;
            http.Response.ContentType = "application/json";
            await http.Response.WriteAsJsonAsync(body, http.RequestAborted);
        }
    }
});

app.MapGet("/v1/health", (HttpContext http) => Run(http, 5_000, async token =>
    await http.Response.WriteAsJsonAsync(new { status = "ready", provider = ollama.Id, version = await ollama.Version(token) }, token)));
app.MapGet("/v1/providers", () => Providers.Known.Select(id => new { id, enabled = id is "ollama-local" or "lm-studio" }));
app.MapGet("/v1/modes", () => new[] { "EXTRACTIVE", "GROUNDED", "GENERATIVE", "DETERMINISTIC" });
app.MapGet("/v1/instance", () => new { instanceId, studioProtocol = 1 });
app.MapGet("/v1/model-capabilities", (HttpContext http, string model) => Run(http, 10_000, async token =>
{
    var installed = (await ollama.Models(token)).SingleOrDefault(m => m.Name == model && m.Size > 0)
        ?? throw new ApiFault(404, "model_missing", "Modèle local non installé.");
    await http.Response.WriteAsJsonAsync(await ollama.ModelControls(installed.Name, token), token);
}));
app.MapGet("/v1/work", () => new { active = queue.Active, admitted = queue.InFlight, concurrency = queue.Concurrency,
    queueCapacity = queue.QueueCapacity });
app.MapGet("/v1/models", (HttpContext http) => Run(http, 10_000, async token =>
    await http.Response.WriteAsJsonAsync(await ollama.Models(token), token)));
app.MapPost("/v1/local-ai/probe", async (HttpContext http) =>
{
    var target = await Read<LocalTarget>(http);
    using var scope = providers.Resolve(target.Provider, target.Endpoint, target.ApiToken, out var provider);
    await Run(http, 8000, async token =>
    {
        string version;
        LocalModel[] models;
        try
        {
            version = await provider.Version(token);
            if (!target.Inventory) models = [];
            else if (provider is LmStudio lm) models = await lm.Inventory(token);
            else
            {
                var server = (Ollama)provider;
                var found = new List<LocalModel>();
                foreach (var model in (await server.Models(token)).Where(m => m.Size > 0).DistinctBy(m => m.Name))
                {
                    ModelOptions options;
                    try { options = await server.ModelControls(model.Name, token); }
                    catch (Exception e) when (e is ApiFault { Code: not "provider_authentication" } or
                        JsonException or KeyNotFoundException or InvalidOperationException)
                    { options = new([], null, false); }
                    found.Add(new(model, options, Context: options.ContextLength));
                }
                models = [.. found];
            }
        }
        catch (HttpRequestException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        { throw new ApiFault(503, "provider_refused", "Connexion au fournisseur refusée."); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw LocalAddress.Unexpected(); }
        if (!target.IncludeResidents)
        {
            await http.Response.WriteAsJsonAsync(new { provider = provider.Id, version, models }, token);
            return;
        }
        ResidentModel[]? residents = null;
        try { residents = await provider.Residents(token); }
        catch (Exception e) when (e is ApiFault or HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException) { }
        await http.Response.WriteAsJsonAsync(new { provider = provider.Id, version, models, residents }, token);
    });
});
app.MapGet("/v1/resources", (HttpContext http) => Run(http, 10_000, async token =>
    await http.Response.WriteAsJsonAsync(new { processRamBytes = Environment.WorkingSet, logicalCpus = Environment.ProcessorCount,
        inFlightIncludingThisRequest = queue.InFlight, active = queue.Active, concurrency = queue.Concurrency,
        queueCapacity = queue.QueueCapacity, clientIndex = index.Stats(Owner(http)), residents = await ollama.Residents(token) }, token)));

app.MapPost("/v1/chat", async (HttpContext http) =>
{
    var req = await Read<ChatRequest>(http);
    using var scope = providers.Resolve(req.Provider, req.Endpoint, req.ApiToken, out var provider);
    var context = req.Context ?? 4096;
    var limit = req.MaxTokens ?? 512;
    var language = req.Language ?? "fr";
    var thinking = req.Thinking ?? "off";
    var temperature = req.Temperature ?? 0;
    if (context is < 1024 or > 32768 || limit < 1 || limit > Math.Min(context / 2, 4096) ||
        req.KeepAliveSeconds is < 0 or > 1800 ||
        thinking is not ("off" or "on" or "hidden") || !ValidLanguage(language) || !double.IsFinite(temperature) ||
        temperature is < 0 or > 1.5 ||
        req.System?.Length > 4_000 || req.Messages is not { Length: > 0 and <= 32 } ||
        req.Messages.Any(m => m is null || m.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(m.Content)) ||
        req.Messages[^1].Role != "user" || req.Messages.Sum(m => (long)m.Content.Length) + (req.System?.Length ?? 0) > context * 3L)
        throw new ApiFault(400, "invalid_chat", "Messages, langue, contexte ou options de génération invalides.");
    if (req.Schema is { } schema) Structured.CheckSchema(schema);
    var messages = new[] { new Message("system", $"Langue de réponse : {language}. N’invente ni fait ni source. "
        + "Pour une transformation de texte, conserve le sens et ne déduis aucun fait absent du texte.\n" + req.System) }
        .Concat(req.Messages).ToArray();
    await Run(http, req.TimeoutMs, async token =>
    {
        var model = await SelectModel(provider, DefaultModel(provider, req.Model, "qwen3.5:9b"), "completion", token);
        if (thinking != "off" && !(await provider.Capabilities(model.Name, token)).Contains("thinking"))
            throw new ApiFault(422, "thinking_unsupported", "Le modèle ne prend pas en charge Thinking.");
        http.Response.ContentType = "application/x-ndjson";
        var text = new StringBuilder();
        var stopwatch = Stopwatch.StartNew();
        await foreach (var delta in provider.Chat(model.Name, messages, thinking != "off", context, limit, req.Schema, temperature, token, req.KeepAliveSeconds))
        {
            if (req.Schema is not null && delta.Content is { } content)
            {
                if (text.Length + content.Length > 65_536) throw new ApiFault(502, "output_too_large", "Sortie structurée trop longue.");
                text.Append(content);
            }
            if (thinking == "on" && !string.IsNullOrEmpty(delta.Thinking))
                await Event(http, new { type = "thinking", text = delta.Thinking }, token);
            if (req.Schema is null && !string.IsNullOrEmpty(delta.Content))
                await Event(http, new { type = "delta", text = delta.Content }, token);
            if (!delta.Done) continue;
            if (req.Schema is { } contract)
                await Event(http, new { type = "structured", value = Structured.ValidateAnswer(contract, text.ToString()),
                    validity = "schema_only" }, token);
            await Event(http, new { type = "done", model = model.Name, reason = delta.Reason, provider = provider.Id,
                mode = "GENERATIVE", review = "human_required", executionMs = stopwatch.Elapsed.TotalMilliseconds, metrics = delta.Metrics }, token);
        }
    });
});

app.MapPost("/v1/embeddings", async (HttpContext http) =>
{
    var req = await Read<EmbedRequest>(http);
    using var scope = providers.Resolve(req.Provider, req.Endpoint, req.ApiToken, out var provider);
    if (req.Input is not { Length: > 0 and <= 32 } || req.Input.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 6000))
        throw new ApiFault(400, "invalid_embedding", "Un lot de 1 à 32 textes courts est requis.");
    await Run(http, req.TimeoutMs, async token =>
    {
        var model = await SelectModel(provider, DefaultModel(provider, req.Model, "qwen3-embedding:0.6b"), "embedding", token);
        var result = await provider.Embed(model.Name, req.Input, token);
        await http.Response.WriteAsJsonAsync(new { model = model.Name, model.Digest, result.Vectors, result.DurationMs,
            result.InputTokens }, token);
    });
});

app.MapPut("/v1/spaces/{space}/documents/{id}", async (HttpContext http, string space, string id) =>
{
    ValidateId(space);
    ValidateId(id);
    var body = await Read<DocumentInput>(http);
    using var scope = providers.Resolve(body.Provider, body.Endpoint, body.ApiToken, out var provider);
    await Run(http, null, async token =>
    {
        var model = await SelectVectorModel(provider, body.Model, token);
        var update = await index.Put(Owner(http), space, id, body with { ApiToken = null }, model, provider, token);
        await http.Response.WriteAsJsonAsync(new { id, body.Version, update.Chunks, update.EmbeddedChunks, update.ReusedChunks }, token);
    });
});
app.MapPost("/v1/spaces/{space}/search", async (HttpContext http, string space) =>
{
    ValidateId(space);
    var body = await Read<SearchInput>(http);
    using var scope = providers.Resolve(body.Provider, body.Endpoint, body.ApiToken, out var provider);
    await Run(http, body.TimeoutMs, async token =>
    {
        var model = body.Strategy == "lexical" ? null : await SelectVectorModel(provider, body.Model, token);
        await http.Response.WriteAsJsonAsync(await index.Search(Owner(http), space, body, model, provider, token), token);
    });
});
app.MapPost("/v1/spaces/{space}/grounded", async (HttpContext http, string space) =>
{
    ValidateId(space);
    var body = await Read<GroundedInput>(http);
    await Run(http, body.TimeoutMs, async token =>
        await http.Response.WriteAsJsonAsync(index.Grounded(Owner(http), space, body), token));
});
app.MapPost("/v1/spaces/{space}/citations/verify", async (HttpContext http, string space) =>
{
    ValidateId(space);
    var body = await Read<CitationCheck>(http);
    await Run(http, null, async token =>
        await http.Response.WriteAsJsonAsync(index.Verify(Owner(http), space, body), token));
});
app.MapDelete("/v1/spaces/{space}/documents/{id}", (HttpContext http, string space, string id) => Delete(http, space, id));
app.MapDelete("/v1/spaces/{space}", (HttpContext http, string space) => Delete(http, space, null));
app.MapDelete("/v1/requests/{id:guid}", (HttpContext http, Guid id) =>
    queue.Cancel(Owner(http), id) ? Results.Accepted() : Results.NotFound(new { code = "request_missing" }));
app.MapPost("/v1/calculate", async (HttpContext http) =>
{
    var req = await Read<Calculation>(http);
    await http.Response.WriteAsJsonAsync(new { result = req.Evaluate() }, http.RequestAborted);
});
app.MapPost("/v1/extract", async (HttpContext http) =>
{
    var req = await Read<ExtractInput>(http);
    await http.Response.WriteAsJsonAsync(ExtractiveSummary.From(req), http.RequestAborted);
});
app.MapPost("/v1/deterministic", async (HttpContext http) =>
{
    var req = await Read<DeterministicInput>(http);
    await http.Response.WriteAsJsonAsync(Deterministic.Run(req), http.RequestAborted);
});

await app.RunAsync();
return 0;

async Task<T> Read<T>(HttpContext http)
{
    if (!http.Request.HasJsonContentType()) throw new ApiFault(415, "expected_json", "Content-Type application/json requis.");
    try
    {
        return await http.Request.ReadFromJsonAsync<T>(wire, http.RequestAborted)
            ?? throw new ApiFault(400, "invalid_body", "Corps JSON requis.");
    }
    catch (JsonException) { throw new ApiFault(400, "invalid_body", "Corps JSON invalide."); }
}

async Task Run(HttpContext http, int? timeout, Func<CancellationToken, Task> work)
{
    var raw = http.Request.Headers["X-Request-Id"].ToString();
    var id = Guid.NewGuid();
    if (raw.Length != 0 && (!Guid.TryParseExact(raw, "D", out id) || id == Guid.Empty))
        throw new ApiFault(400, "invalid_request_id", "X-Request-Id doit être un UUID non vide.");
    http.Response.Headers["X-Request-Id"] = id.ToString();
    await queue.Run(Owner(http), id, timeout, http.RequestAborted, work, app.Lifetime.ApplicationStopping);
}

async Task Event(HttpContext http, object body, CancellationToken token)
{
    await http.Response.WriteAsync(JsonSerializer.Serialize(body, wire) + "\n", token);
    await http.Response.Body.FlushAsync(token);
}

async Task<IResult> Delete(HttpContext http, string space, string? id)
{
    ValidateId(space);
    if (id is not null) ValidateId(id);
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
    deadline.CancelAfter(TimeSpan.FromSeconds(90));
    try
    {
        return await index.Delete(Owner(http), space, id, deadline.Token)
            ? Results.NoContent() : Results.NotFound(new { code = "document_missing" });
    }
    catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested)
    {
        throw new ApiFault(504, "timeout", "Délai expiré.");
    }
}

static string Owner(HttpContext http) => (string)http.Items["owner"]!;
static void ValidateId(string id)
{
    if (!Identity.ValidId(id)) throw new ApiFault(400, "invalid_identifier", "Identifiant invalide.");
}
static bool ValidLanguage(string text) => text.Length is >= 2 and <= 24
    && text.Split('-').All(part => part.Length is >= 2 and <= 8 && part.All(char.IsAsciiLetterOrDigit));
static int ConfigurationValue(string name, int fallback, int min, int max)
{
    var raw = Environment.GetEnvironmentVariable(name);
    if (raw is null) return fallback;
    return int.TryParse(raw, out var value) && value >= min && value <= max
        ? value : throw new InvalidOperationException($"{name} invalide.");
}
static async Task<Model> SelectModel(IAiProvider provider, string name, string capability, CancellationToken token)
{
    var model = (await provider.Models(token)).FirstOrDefault(m => m.Name == name)
        ?? throw new ApiFault(404, "model_missing", "Modèle local non installé.");
    if (model.Size <= 0)
        throw new ApiFault(422, "capability_unknown", "Origine locale et capacités du modèle non vérifiées.");
    if (!(await provider.Capabilities(model.Name, token)).Contains(capability))
        throw new ApiFault(422, "model_capability", "Capacité indisponible pour ce modèle.");
    return model;
}
static string DefaultModel(IAiProvider provider, string? name, string ollamaDefault) =>
    name ?? (provider is Ollama ? ollamaDefault : throw new ApiFault(400, "model_required", "Choisissez un modèle local."));

static async Task<Model> SelectVectorModel(IAiProvider provider, string? name, CancellationToken token)
{
    var model = await SelectModel(provider, DefaultModel(provider, name, "qwen3-embedding:0.6b"), "embedding", token);
    if (provider is not LmStudio) return model;
    // LM Studio metadata does not expose a weights checksum. Also sample the vector space.
    var sample = await provider.Embed(model.Name, ["OpenDarkAI: local vector identity."], token);
    var signature = string.Join(",", sample.Vectors[0].Select(v => MathF.Round(v * 10000).ToString(
        System.Globalization.CultureInfo.InvariantCulture)));
    return model with { Digest = LocalAddress.Digest(model.Digest + "|" + signature) };
}

internal sealed record Calculation(string Operation, decimal Left, decimal Right)
{
    public decimal Evaluate()
    {
        try
        {
            return Operation switch
            {
                "add" => Left + Right, "subtract" => Left - Right, "multiply" => Left * Right,
                "divide" when Right != 0 => Left / Right,
                _ => throw new ApiFault(422, "invalid_calculation", "Opération invalide ou division par zéro.")
            };
        }
        catch (OverflowException) { throw new ApiFault(422, "invalid_calculation", "Capacité décimale dépassée."); }
    }
}
