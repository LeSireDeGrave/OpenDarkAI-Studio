using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Odai;

namespace Studio;

internal sealed record NvidiaSample(string Name, string Driver, long TotalMiB, long UsedMiB, long FreeMiB, double? Utilization);

internal static class NvidiaMonitor
{
    internal static async Task<NvidiaSample[]> Read(CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        using var process = new Process { StartInfo = new ProcessStartInfo("nvidia-smi")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        } };
        process.StartInfo.ArgumentList.Add("--query-gpu=name,driver_version,memory.total,memory.used,memory.free,utilization.gpu");
        process.StartInfo.ArgumentList.Add("--format=csv,noheader,nounits");
        try
        {
            if (!process.Start()) return [];
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            if (process.ExitCode != 0) return [];
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(',').Select(v => v.Trim()).ToArray())
                .Where(values => values.Length == 6 && long.TryParse(values[2], out _) && long.TryParse(values[3], out _) && long.TryParse(values[4], out _))
                .Select(values => new NvidiaSample(values[0], values[1], long.Parse(values[2], CultureInfo.InvariantCulture),
                    long.Parse(values[3], CultureInfo.InvariantCulture), long.Parse(values[4], CultureInfo.InvariantCulture),
                    double.TryParse(values[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var utilization) ? utilization : null)).ToArray();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return []; }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { return []; }
        finally
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
}

internal static class OllamaPerformance
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(4)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static Uri Endpoint(LocalTarget target, string path)
    {
        if (target.Provider != LocalAiSettings.Ollama) throw new IOException(Ui.T("Fonction disponible avec Ollama."));
        return new Uri(LocalAddress.Parse(target.Endpoint, LocalAddress.Ollama, false), path);
    }

    internal static async Task<ResidentModel[]> Residents(LocalTarget target, CancellationToken token)
    {
        using var response = await Client.GetAsync(Endpoint(target, "api/ps"), token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        return json.RootElement.GetProperty("models").EnumerateArray().Select(model => new ResidentModel(
            model.GetProperty("name").GetString() ?? "", model.GetProperty("size").GetInt64(),
            model.GetProperty("size_vram").GetInt64(),
            model.TryGetProperty("context_length", out var context) && context.TryGetInt32(out var value) ? value : 0)).ToArray();
    }

    internal static async Task<bool> DeepFits(LocalTarget target, LocalModel? model, CancellationToken token)
    {
        if (model is null || target.Provider != LocalAiSettings.Ollama || model.Context is not >= 8192) return false;
        try
        {
            var gpus = await NvidiaMonitor.Read(token).ConfigureAwait(false);
            if (gpus.Length != 1) return false;
            var residents = await Residents(target, token).ConfigureAwait(false);
            if (residents.Any(r => r.Name != model.Model.Name)) return false;
            var current = residents.FirstOrDefault(r => r.Name == model.Model.Name);
            // The on-disk weight size plus headroom is a conservative eligibility estimate.
            // Actual placement is measured after loading; it is never asserted in advance.
            const long headroom = 2L * 1024 * 1024 * 1024;
            var budget = gpus[0].FreeMiB * 1024L * 1024L + (current?.VramBytes ?? 0);
            return budget >= model.Model.Size + headroom;
        }
        catch (Exception e) when (e is IOException or HttpRequestException or JsonException or InvalidOperationException) { return false; }
    }

    internal static async Task<ResidentModel[]> Load(LocalTarget target, string model, int context, int seconds,
        CancellationToken token)
    {
        // Verify local installation immediately before requesting a load. An existing different
        // resident could be used by another application, so leave it alone.
        using var installed = await Client.GetAsync(Endpoint(target, "api/tags"), token).ConfigureAwait(false);
        installed.EnsureSuccessStatusCode();
        using var inventory = JsonDocument.Parse(await installed.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        if (!inventory.RootElement.GetProperty("models").EnumerateArray().Any(v =>
            v.GetProperty("name").GetString() == model && !model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) &&
            !model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) && v.GetProperty("size").GetInt64() > 0 &&
            !v.EnumerateObject().Any(p => p.Name is "remote_host" or "remote_model" or "remote_url" or "cloud" or "is_cloud"
                && p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False)
                && (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString() != ""))))
            throw new ServiceError("model_missing");
        if (seconds > 0 && (await Residents(target, token).ConfigureAwait(false)).Any(r => r.Name != model))
            throw new IOException(Ui.T("Un autre modèle est chargé. Libérez-le avant le préchargement."));
        using var response = await Client.PostAsJsonAsync(Endpoint(target, "api/generate"), new
        {
            model, stream = false, keep_alive = seconds, options = new { num_ctx = context }
        }, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await Residents(target, token).ConfigureAwait(false);
    }
}

internal sealed record ProgrammingMeasurement(string Model, LocalTarget Target, int Context, double? FirstReceivedMs,
    double? FirstRenderMs, double TotalMs, Metrics? Engine, int UiUpdates, double UiRenderMs, string State);
