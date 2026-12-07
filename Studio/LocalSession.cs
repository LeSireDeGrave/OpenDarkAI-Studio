using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Studio;

internal sealed record StudioOptions(string Language = "fr", bool Draft = false)
{
    internal static string Root { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenDarkAI Studio");
    private static string PathName => Path.Combine(Root, "studio-options.json");
    internal static StudioOptions Load()
    {
        try { return JsonSerializer.Deserialize<StudioOptions>(File.ReadAllText(PathName)) ?? new(); }
        catch (Exception e) when (LocalSession.StorageError(e) || e is JsonException) { return new(); }
    }
    internal void Save()
    {
        Directory.CreateDirectory(Root);
        LocalSession.Atomic(PathName, JsonSerializer.SerializeToUtf8Bytes(this));
    }
}

internal sealed record ProductBuild(string? Version, string? Commit, DateTimeOffset? BuiltAtUtc)
{
    internal static ProductBuild Current { get; } = Read();
    private static ProductBuild Read()
    {
        var assembly = typeof(ProductBuild).Assembly;
        string? Meta(string key) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(m => m.Key == key)?.Value;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var commit = Meta("SourceRevisionId");
        return new(info?.Split('+')[0] ?? assembly.GetName().Version?.ToString(),
            commit is { Length: >= 7 and <= 64 } && commit.All(char.IsAsciiHexDigit) ? commit : null,
            DateTimeOffset.TryParseExact(Meta("BuiltAtUtc"), "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var stamp) ? stamp.ToUniversalTime() : null);
    }
}

internal sealed class LocalSession
{
    internal const int Limit = 128 * 1024;
    internal static LocalSession? Current { get; private set; }
    private static string Sessions => Path.Combine(StudioOptions.Root, "sessions");
    private static string Reports => Path.Combine(StudioOptions.Root, "diagnostics");
    private readonly string directory;
    private readonly FileStream ownership;
    private readonly Queue<string> events = new();
    private int captured;
    private bool closed;
    internal bool Interrupted { get; private set; }
    internal string? InterruptionReason { get; private set; }
    internal List<string> PendingDrafts { get; } = [];

    private LocalSession()
    {
        Directory.CreateDirectory(Sessions);
        Directory.CreateDirectory(Reports);
        directory = Path.Combine(Sessions, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        ownership = File.Open(Path.Combine(directory, "owner"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Atomic(Path.Combine(directory, "running"), []);
        Event("started");
        Scan();
    }

    internal static LocalSession? Start()
    {
        try { return Current = new LocalSession(); }
        catch (Exception e) when (StorageError(e)) { return null; }
    }

    private void Scan()
    {
        foreach (var old in SessionDirectories())
        {
            if (old == directory) continue;
            try
            {
                using var claim = File.Open(Path.Combine(old, "owner"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var running = Path.Combine(old, "running");
                if (File.Exists(running))
                {
                    var recorded = File.Exists(Path.Combine(old, "recorded"));
                    if (!recorded) WriteReport("unknown", null, []);
                    InterruptionReason = recorded ? "fatal" : "unknown";
                    File.Delete(running);
                    Interrupted = true;
                }
                foreach (var temp in Directory.EnumerateFiles(old, "*.tmp")
                    .Where(p => Path.GetFileName(p).Split('.') is [("running" or "draft" or "recorded"), var id, "tmp"] &&
                        Guid.TryParseExact(id, "N", out _)))
                    File.Delete(temp);
                var path = Path.Combine(old, "draft");
                if (StudioOptions.Load().Draft && File.Exists(path)) PendingDrafts.Add(path);
                else File.Delete(path);
                if (!File.Exists(path)) File.Delete(Path.Combine(old, "recorded"));
            }
            catch (Exception e) when (StorageError(e)) { }
            PruneSession(old);
        }
    }

    private static IEnumerable<string> SessionDirectories() => Directory.EnumerateDirectories(Sessions)
        .Where(d => Guid.TryParseExact(Path.GetFileName(d), "N", out _) &&
            (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0);

    private static void PruneSession(string path)
    {
        try
        {
            var files = Directory.GetFileSystemEntries(path);
            if (files.Length == 1 && Path.GetFileName(files[0]) == "owner")
            {
                File.Delete(files[0]);
                Directory.Delete(path);
            }
        }
        catch (Exception e) when (StorageError(e) || e is InvalidOperationException or NotSupportedException) { }
    }

    internal void Event(string code)
    {
        if (code is not ("started" or "unobserved_task" or "queue_full" or "provider_unavailable" or
            "core_unavailable" or "cancelled" or "timeout" or "complete")) return;
        lock (events)
        {
            if (events.Count == 64) events.Dequeue();
            events.Enqueue(code);
        }
    }

    internal void Fatal(Exception exception)
    {
        if (Interlocked.Exchange(ref captured, 1) != 0) return;
        try
        {
            string[] snapshot;
            lock (events) snapshot = [.. events];
            WriteReport("fatal", exception, snapshot);
            Atomic(Path.Combine(directory, "recorded"), []);
        }
        catch (Exception)
        {
            // The diagnostic must never replace the original exception.
        }
    }

    private static string SafeName(string? name) => name is { Length: > 0 and <= 120 } &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '+' or '\x60')
        ? name : "unknown";

    private static bool Trusted(Assembly? assembly)
    {
        var name = assembly?.GetName().Name ?? "";
        return assembly is { IsDynamic: false } && (name.StartsWith("System.", StringComparison.Ordinal) ||
            name.StartsWith("Avalonia", StringComparison.Ordinal) || name.StartsWith("OpenDarkAI.", StringComparison.Ordinal));
    }

    private static void WriteReport(string reason, Exception? exception, string[] codes)
    {
        using var mutex = new Mutex(false, "ODAI-report-" +
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Reports)))[..24]);
        bool acquired;
        try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException();
        try
        {
            var traces = new List<object>();
            for (var e = exception; e is not null && traces.Count < 8; e = e.InnerException)
            {
                var methods = new StackTrace(e, false).GetFrames().Take(48).Select(frame =>
                {
                    var method = frame.GetMethod();
                    var type = method?.DeclaringType;
                    return Trusted(type?.Assembly)
                        ? new { type = SafeName(type?.FullName), method = SafeName(method?.Name) }
                        : new { type = "unknown", method = "unknown" };
                }).ToArray();
                var kind = e.GetType();
                traces.Add(new { type = Trusted(kind.Assembly) ? SafeName(kind.FullName) : "unknown",
                    hResult = e.HResult, methods });
            }
            var date = DateTimeOffset.UtcNow;
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                date, reason, product = ProductBuild.Current, os = Environment.OSVersion.VersionString,
                architecture = RuntimeInformation.OSArchitecture.ToString(),
                runtime = RuntimeInformation.FrameworkDescription, events = codes.Take(64), exceptions = traces
            });
            if (payload.Length > Limit) throw new IOException();
            var old = ReportFiles();
            foreach (var extra in old.Skip(9)) File.Delete(extra.FullName);
            Atomic(Path.Combine(Reports, $"{date.UtcTicks:D19}-{Guid.NewGuid():N}.json"), payload);
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static FileInfo[] ReportFiles() => new DirectoryInfo(Reports).EnumerateFiles("*.json")
        .Where(f => f.Name.Length == 57 && f.Name[19] == '-' &&
            f.Name.AsSpan(0, 19).IndexOfAnyExceptInRange('0', '9') < 0 &&
            Guid.TryParseExact(f.Name.AsSpan(20, 32), "N", out _) &&
            (f.Attributes & FileAttributes.ReparsePoint) == 0)
        .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToArray();

    internal static string? LatestReport()
    {
        try
        {
            var file = ReportFiles().FirstOrDefault();
            return file is { Length: <= Limit } ? File.ReadAllText(file.FullName) : null;
        }
        catch (Exception e) when (StorageError(e)) { return null; }
    }

    internal bool Draft(string text)
    {
        if (closed) return false;
        if (text.Length == 0 || !StudioOptions.Load().Draft) { ClearDraft(); return true; }
        if (Encoding.UTF8.GetByteCount(text) > Limit) return false;
        Atomic(Path.Combine(directory, "draft"), Encoding.UTF8.GetBytes(text));
        if (!StudioOptions.Load().Draft) ClearDraft();
        return true;
    }

    internal void ClearDraft() => File.Delete(Path.Combine(directory, "draft"));

    internal void DisableDrafts()
    {
        foreach (var dir in SessionDirectories())
            File.Delete(Path.Combine(dir, "draft"));
        PendingDrafts.Clear();
    }

    internal string? ReadDraft(string path)
    {
        try { return new FileInfo(path) is { Exists: true, Length: <= Limit } ? File.ReadAllText(path) : null; }
        catch (Exception e) when (StorageError(e)) { return null; }
    }

    internal void RemoveDraft(string path)
    {
        File.Delete(path);
        PendingDrafts.Remove(path);
        var old = Path.GetDirectoryName(path)!;
        if (!File.Exists(Path.Combine(old, "running"))) File.Delete(Path.Combine(old, "recorded"));
        PruneSession(old);
    }

    internal void Close()
    {
        if (closed || captured != 0) return;
        closed = true;
        try
        {
            ClearDraft();
            File.Delete(Path.Combine(directory, "running"));
        }
        catch (Exception e) when (StorageError(e)) { }
        finally { ownership.Dispose(); }
        PruneSession(directory);
    }

    internal static void Atomic(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException;
}
