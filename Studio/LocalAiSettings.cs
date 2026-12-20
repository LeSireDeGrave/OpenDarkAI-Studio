using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Odai;

namespace Studio;

internal sealed record LocalAiSettings(
    string ChatProvider = "ollama-local", string? ChatModel = null,
    string EmbeddingProvider = "ollama-local", string? EmbeddingModel = "qwen3-embedding:0.6b",
    string OllamaAddress = LocalAddress.Ollama, string LmAddress = LocalAddress.LmStudio,
    string? OllamaPath = null, string? LmPath = null, bool AutoStart = false,
    string? CorrectionModel = null, string? OllamaModelsDirectory = null)
{
    internal const string Ollama = "ollama-local", LmStudio = "lm-studio";
    private static string PathName => Path.Combine(StudioOptions.Root, "local-ai.json");

    internal static LocalAiSettings Load()
    {
        try { return JsonSerializer.Deserialize<LocalAiSettings>(File.ReadAllText(PathName)) ?? new(); }
        catch (Exception e) when (LocalSession.StorageError(e) || e is JsonException) { return new(); }
    }

    internal void Save()
    {
        Directory.CreateDirectory(StudioOptions.Root);
        LocalSession.Atomic(PathName, JsonSerializer.SerializeToUtf8Bytes(this));
    }

    internal string Address(string provider) => provider == LmStudio ? LmAddress : OllamaAddress;
    internal string? Executable(string provider) => provider == LmStudio ? LmPath : OllamaPath;
    internal LocalTarget Target(string provider, string? token) =>
        new(provider, Address(provider), provider == LmStudio ? token : null);

    internal static Uri Validate(string provider, string? address) => LocalAddress.Parse(address,
        provider == LmStudio ? LocalAddress.LmStudio : LocalAddress.Ollama, provider == LmStudio);
}

internal sealed record LocalProbe(string Provider, string Version, LocalModel[] Models, ResidentModel[]? Residents = null,
    int? OllamaTagCount = null);

internal sealed record LocalInstallation(string? Path, bool InvalidSavedPath, bool ApplicationOpen);

internal static class LocalPrograms
{
    internal static LocalInstallation Detect(string provider, string? saved)
    {
        var lm = provider == LocalAiSettings.LmStudio;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] names = lm
            ? OperatingSystem.IsWindows() ? ["lms.exe", "LM Studio.exe"] : ["lms", "lm-studio"]
            : OperatingSystem.IsWindows() ? ["ollama.exe"] : ["ollama"];
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Concat(lm
                ? [Path.Combine(home, ".lmstudio", "bin"), Path.Combine(local, "Programs", "LM Studio"),
                    Path.Combine(local, "LM Studio"), Path.Combine(programFiles, "LM Studio")]
                : [Path.Combine(local, "Programs", "Ollama"), Path.Combine(programFiles, "Ollama"),
                    "/usr/local/bin", "/usr/bin", "/opt/ollama"]);
        var invalid = !string.IsNullOrWhiteSpace(saved) && !Valid(provider, saved);
        var path = invalid || string.IsNullOrWhiteSpace(saved) ? null : saved;
        path ??= directories.Select(d => d.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .SelectMany(d => names.Select(n => Path.Combine(d, n))).FirstOrDefault(p => Valid(provider, p));
        var opened = lm && (IsRunning("LM Studio") || IsRunning("lm-studio"));
        return new(path, invalid, opened);
    }

    internal static bool IsCli(string path) => Path.GetFileName(path).Equals(
        OperatingSystem.IsWindows() ? "lms.exe" : "lms", StringComparison.OrdinalIgnoreCase);

    internal static bool Valid(string provider, string path)
    {
        var name = Path.GetFileName(path);
        string[] expected = provider == LocalAiSettings.LmStudio
            ? OperatingSystem.IsWindows() ? ["lms.exe", "LM Studio.exe"] : ["lms", "lm-studio"]
            : OperatingSystem.IsWindows() ? ["ollama.exe"] : ["ollama"];
        if (!Path.IsPathFullyQualified(path) || !expected.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
        if (OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            using var file = File.OpenRead(path);
            if (OperatingSystem.IsWindows())
            {
                using var pe = new PEReader(file);
                var header = pe.PEHeaders;
                return header.PEHeader is not null && header.CoffHeader.Characteristics.HasFlag(Characteristics.ExecutableImage)
                    && !header.CoffHeader.Characteristics.HasFlag(Characteristics.Dll);
            }
            return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception e) when (LocalSession.StorageError(e) || e is BadImageFormatException or ArgumentException)
        { return false; }
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try { return processes.Length != 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static FileStream? TryStartLease()
    {
        // Same per-user lock even when Studio is run with several preference profiles.
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenDarkAI Studio");
        Directory.CreateDirectory(root);
        try { return File.Open(Path.Combine(root, "local-ai-start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33 or 11) { return null; }
    }

    internal static async Task Start(string provider, string path, Uri address, CancellationToken token, string? modelsDirectory = null)
    {
        if (!Valid(provider, path)) throw new ServiceError("invalid_executable");
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path)! };
        if (provider == LocalAiSettings.Ollama)
        {
            info.ArgumentList.Add("serve");
            info.Environment["OLLAMA_HOST"] = address.Authority;
            info.Environment["OLLAMA_NO_CLOUD"] = "1";
            if (modelsDirectory is not null) info.Environment["OLLAMA_MODELS"] = modelsDirectory;
        }
        else if (IsCli(path))
        {
            if (!await HasStartCommand(path, token)) throw new ServiceError("lm_cli_unverified");
            foreach (var arg in new[] { "server", "start", "--port", address.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--bind", address.Host.Trim('[', ']') })
                info.ArgumentList.Add(arg);
        }
        else throw new ServiceError("lm_enable_server");
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new ServiceError("provider_start_failed");
    }

    private static async Task<bool> HasStartCommand(string path, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "server", "start", "--help" }) info.ArgumentList.Add(arg);
        using var process = Process.Start(info);
        if (process is null) return false;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var errors = process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            var help = await output + await errors;
            return process.ExitCode == 0 && help.Contains("--port", StringComparison.Ordinal) &&
                help.Contains("--bind", StringComparison.Ordinal) && help.Contains("server", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
            if (token.IsCancellationRequested) throw;
            return false;
        }
    }
}
