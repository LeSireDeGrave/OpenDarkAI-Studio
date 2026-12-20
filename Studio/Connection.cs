using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Threading;
using Odai;

namespace Studio;

internal sealed record Settings(string Model = "qwen3.5:9b", string Language = "fr", int Context = 4096,
    string Thinking = "off", double Temperature = 0, string TranslationLanguage = "en")
{
    private static string PathName => Path.Combine(StudioOptions.Root, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(PathName))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathName)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName, JsonSerializer.Serialize(this));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

internal sealed class ServiceError(string code, int status = 0) : Exception(code)
{
    public int Status { get; } = status;
    public string UserMessage => Message switch
    {
        "model_missing" => Ui.T("Le modèle sélectionné n’est plus disponible. Actualisez les modèles."),
        "thinking_unsupported" => Ui.T("Ce modèle ne permet pas le réglage de Thinking demandé."),
        "timeout" => Ui.T("Le délai a expiré. Votre saisie est conservée."),
        "queue_full" => Ui.T("Core est occupé (HTTP 429). Réessayez manuellement plus tard."),
        "cancelled" => Ui.T("Traitement arrêté."),
        "unauthorized" => Ui.T("Core est accessible. Saisissez le jeton de cette instance dans Paramètres."),
        "incompatible" => Ui.T("Cette instance Core ne fournit pas le contrat Studio requis."),
        "provider_unavailable" or "provider_refused" => Ui.T("Le fournisseur local ne répond pas. Votre saisie est conservée."),
        "provider_authentication" => Ui.T("Authentification du fournisseur requise ou jeton refusé."),
        "reindex_required" => Ui.T("Les vecteurs sont incompatibles. Réindexez les documents de session."),
        "capability_unknown" => Ui.T("Origine locale ou capacités inconnues pour ce modèle."),
        "model_capability" => Ui.T("Ce modèle ne prend pas en charge cet usage."),
        "provider_context" => Ui.T("Le modèle LM Studio ne fournit pas le contexte demandé. Ajustez le contexte dans Studio ou dans LM Studio."),
        "invalid_chat" => Ui.T("Le texte ou les réglages dépassent les limites du contexte sélectionné."),
        "version_exists" => Ui.T("Le document est déjà présent dans l’index."),
        "fact_not_indexed" => Ui.T("La valeur indiquée dépasse les limites d’un passage indexé."),
        "core_unavailable" => Ui.T("Core est indisponible. Aucune demande ne sera renvoyée automatiquement."),
        _ => Ui.F("La demande a échoué{0}. Votre saisie est conservée.", Status == 0 ? "" : $" (HTTP {Status})")
    };
}

internal sealed class Connection : IAsyncDisposable
{
    private readonly int port;
    private readonly SemaphoreSlim connecting = new(1, 1);
    private string? secret = Environment.GetEnvironmentVariable("ODAI_TOKEN");
    private OdaiClient? client;
    private Process? owned;
    public bool IsOwned => owned is { HasExited: false };
    public Guid Instance { get; private set; }

    public Connection()
    {
        port = int.TryParse(Environment.GetEnvironmentVariable("ODAI_PORT"), out var configured)
            && configured is >= 1024 and <= 65535 ? configured : 11435;
    }

    public void SetSharedToken(string value)
    {
        if (IsOwned || !ValidSecret(value)) return;
        secret = value;
        client?.Dispose();
        client = null;
    }

    private static bool ValidSecret(string? value) => value is { Length: >= 32 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<Guid> Connect(bool start, CancellationToken token)
    {
        await connecting.WaitAsync(token);
        try
        {
            try { return await ReadInstance(token); }
            catch (ServiceError e) when (e.Message == "core_unavailable" && start) { }
            if (IsOwned) return await WaitForInstance(token);
            owned?.Dispose();
            // The empty credential probe never discloses a private token to an unknown listener.
            using (var probe = new OdaiClient(port, ""))
            {
                try
                {
                    using var response = await probe.Send(HttpMethod.Get, "v1/instance", null, null, token);
                    throw new ServiceError("unauthorized");
                }
                catch (HttpRequestException e) when (e.InnerException is System.Net.Sockets.SocketException
                    { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused }) { }
            }
            var executable = Path.Combine(AppContext.BaseDirectory, "OpenDarkAI.Core.exe");
            var dll = Path.Combine(AppContext.BaseDirectory, "OpenDarkAI.Core.dll");
            if (!File.Exists(dll)) throw new ServiceError("core_unavailable");
            var info = new ProcessStartInfo(File.Exists(executable) ? executable : "dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
            };
            if (info.FileName == "dotnet") info.ArgumentList.Add(dll);
            info.ArgumentList.Add("--stop-on-stdin");
            var newSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            info.Environment["ODAI_CLIENTS"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["studio-session"] = newSecret });
            info.Environment["ODAI_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.Environment.Remove("ODAI_TOKEN");
            owned = Process.Start(info) ?? throw new ServiceError("core_unavailable");
            client?.Dispose();
            client = null;
            secret = newSecret;
            return await WaitForInstance(token);
        }
        finally { connecting.Release(); }
    }

    private async Task<Guid> WaitForInstance(CancellationToken token)
    {
        while (IsOwned)
        {
            try { return await ReadInstance(token); }
            catch (ServiceError e) when (e.Message == "core_unavailable") { await Task.Delay(180, token); }
        }
        throw new ServiceError("core_unavailable");
    }

    private async Task<Guid> ReadInstance(CancellationToken token)
    {
        try
        {
            var status = await Json(HttpMethod.Get, "v1/instance", null, token);
            if (!status.TryGetProperty("studioProtocol", out var protocol) || protocol.GetInt32() != 1)
                throw new ServiceError("incompatible");
            return Instance = status.GetProperty("instanceId").GetGuid();
        }
        catch (ServiceError e) when (e.Status == 404) { throw new ServiceError("incompatible"); }
    }

    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, Guid? id, CancellationToken token)
    {
        client ??= new OdaiClient(port, ValidSecret(secret) ? secret! : "");
        HttpResponseMessage response;
        try { response = await client.Send(method, path, body, id, token); }
        catch (HttpRequestException) { throw new ServiceError("core_unavailable"); }
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            string? code = null;
            try
            {
                using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                if (error.RootElement.TryGetProperty("code", out var value)) code = value.GetString();
            }
            catch (JsonException) { }
            throw new ServiceError(code ?? (response.StatusCode == HttpStatusCode.Unauthorized ? "unauthorized" :
                response.StatusCode == HttpStatusCode.TooManyRequests ? "queue_full" : "http_error"), (int)response.StatusCode);
        }
    }

    public async Task<JsonElement> Json(HttpMethod method, string path, object? body, CancellationToken token)
    {
        using var response = await Send(method, path, body, null, token);
        if (response.StatusCode == HttpStatusCode.NoContent) return default;
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var data = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return data.RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        client?.Dispose();
        if (owned is not null)
        {
            using (owned)
            {
                if (!owned.HasExited)
                {
                    try
                    {
                        await owned.StandardInput.WriteLineAsync("stop");
                        await owned.StandardInput.FlushAsync();
                        using var timeout = new CancellationTokenSource(5500);
                        await owned.WaitForExitAsync(timeout.Token);
                    }
                    catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException)
                    {
                        try { if (!owned.HasExited) owned.Kill(); } catch (InvalidOperationException) { }
                    }
                }
            }
        }
    }
}
