using System.Net.Http.Json;
using System.Text.Json;

namespace Studio;

internal sealed record OllamaCatalogModel(string Tag, double PackageGb, double RamGib, double VramGib, bool Embedding)
{
    // Published package sizes. Memory figures are planning allowances for one model at 4K context.
    internal static readonly OllamaCatalogModel[] Models =
    [
        new("qwen2.5:1.5b", 0.986, 4, 2.5, false),
        new("qwen2.5:3b", 1.9, 5, 3.5, false),
        new("qwen2.5:7b", 4.7, 9, 7, false),
        new("qwen2.5:14b", 9, 15, 12, false),
        new("qwen3-embedding:0.6b", 0.639, 3, 2, true),
        new("qwen3-embedding:4b", 2.5, 6, 4, true)
    ];

    internal static double? Gib(ulong? bytes) => bytes / 1073741824d;

    internal int Fit(PcHardware? hardware)
    {
        if (hardware is null || Gib(hardware.TotalRam) is not double total || Gib(hardware.FreeRam) is not double available) return -1;
        var dedicated = Gib(hardware.Adapters.Select(adapter => adapter.Dedicated).DefaultIfEmpty().Max());
        if (dedicated >= VramGib && available >= 3 && total >= Math.Max(6, RamGib - 2)) return 2;
        return available >= RamGib && total >= RamGib + 2 ? 1 : 0;
    }

    internal bool FitsContext(int context) => Embedding || context <= 4096;
}

internal sealed record OllamaPullProgress(string Status, long? Completed = null, long? Total = null);

internal static class OllamaSetupApi
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(3)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static async Task<int> InventoryCount(Uri address, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await Http.GetAsync(new Uri(address, "api/tags"), limit.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: limit.Token);
        if (!json.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        return models.GetArrayLength();
    }

    internal static async Task Pull(Uri address, OllamaCatalogModel model, Action<OllamaPullProgress> report, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "api/pull"))
        {
            Content = JsonContent.Create(new { model = model.Tag, stream = true })
        };
        using var headers = CancellationTokenSource.CreateLinkedTokenSource(token);
        headers.CancelAfter(TimeSpan.FromMinutes(3));
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new ServiceError("pull_http", (int)response.StatusCode);
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = new StreamReader(body);
        while (true)
        {
            using var inactivity = CancellationTokenSource.CreateLinkedTokenSource(token);
            inactivity.CancelAfter(TimeSpan.FromMinutes(3));
            string? line;
            try { line = await reader.ReadLineAsync(inactivity.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new ServiceError("pull_timeout"); }
            if (line is null) throw new ServiceError("incomplete_stream");
            if (line.Length == 0) continue;
            using var frame = JsonDocument.Parse(line);
            var value = frame.RootElement;
            if (value.TryGetProperty("error", out var error))
            {
                var detail = error.ValueKind == JsonValueKind.String ? error.GetString() : null;
                throw new ServiceError(detail?.Contains("no space", StringComparison.OrdinalIgnoreCase) == true ||
                    detail?.Contains("disk full", StringComparison.OrdinalIgnoreCase) == true ? "pull_disk" : "pull_provider");
            }
            if (!value.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String)
                throw new JsonException();
            var phase = status.GetString()!;
            if (phase == "success") return;
            var total = Number(value, "total");
            var completed = Number(value, "completed");
            report(new(phase, completed >= 0 && completed <= total ? completed : null, total > 0 ? total : null));
        }

        static long? Number(JsonElement frame, string key) =>
            frame.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                ? number : null;
    }
}

internal sealed record OllamaModelFolder(string Path, int Manifests, bool CountLimited)
{
    internal static OllamaModelFolder? Inspect(string? path, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path) ||
            (OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal))) return null;
        var full = System.IO.Path.GetFullPath(path);
        foreach (var candidate in new[] { full, System.IO.Path.Combine(full, "models") })
        {
            token.ThrowIfCancellationRequested();
            var blobs = System.IO.Path.Combine(candidate, "blobs");
            var manifests = new[] { "manifests", "manifests-v2" }.Select(name => System.IO.Path.Combine(candidate, name));
            var count = 0;
            var scan = new EnumerationOptions
            {
                RecurseSubdirectories = true, MaxRecursionDepth = 8, AttributesToSkip = FileAttributes.ReparsePoint
            };
            if (!IsLocalDirectory(blobs)) continue;
            foreach (var directory in manifests.Where(IsLocalDirectory))
            foreach (var _ in Directory.EnumerateFiles(directory, "*", scan))
            {
                token.ThrowIfCancellationRequested();
                if (++count == 500) return new(candidate, count, true);
            }
            if (count > 0) return new(candidate, count, false);
        }
        return null;

        static bool IsLocalDirectory(string candidate) =>
            Directory.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) == 0;
    }
}
