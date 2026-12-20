using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Studio;

internal sealed record SourceFile(string RelativePath, string Text, byte[] Bytes, Encoding Encoding, string EncodingName, bool Exists = true)
{
    internal byte[] Encode(string value) => [.. Encoding.GetPreamble(), .. Encoding.GetBytes(value)];
}

internal sealed record SourceChange(SourceFile Before, string After)
{
    internal byte[] Bytes => Before.Encode(After);
    internal string State { get; set; } = "Proposé";
}

internal sealed class ProjectWorkspace
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    { ".git", ".svn", ".hg", ".vs", ".idea", ".codex", ".agents", ".aws", ".ssh", "bin", "obj",
      "node_modules", "target", "dist", "build", "Release", ".venv", "venv", "__pycache__", "packages" };
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".cs", ".csproj", ".sln", ".slnx", ".props", ".targets", ".py", ".rs", ".toml", ".json", ".jsonc",
      ".js", ".jsx", ".ts", ".tsx", ".html", ".css", ".scss", ".md", ".txt", ".xml", ".xaml", ".axaml",
      ".yaml", ".yml", ".ini", ".sql", ".c", ".h", ".cpp", ".hpp", ".go", ".java", ".kt", ".swift", ".sh", ".ps1", ".rb" };
    private readonly List<SourceChange> applied = [];
    internal string Root { get; }
    internal IReadOnlyList<SourceChange> Applied => applied;

    internal ProjectWorkspace(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(Root) || new DirectoryInfo(Root).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(Ui.T("Projet absent ou inaccessible."));
    }

    private static bool ExcludedName(string name) =>
        Excluded.Contains(name) || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("secret", StringComparison.OrdinalIgnoreCase) || name.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".key", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase);

    internal string Resolve(string relative)
    {
        if (!Directory.Exists(Root) || File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(Ui.T("Projet absent ou inaccessible."));
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            throw new IOException(Ui.T("Chemin hors projet ou exclu."));
        var path = Root;
        foreach (var segment in relative.Replace('\\', '/').Split('/'))
        {
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." || ExcludedName(segment) ||
                segment != segment.TrimEnd(' ', '.'))
                throw new IOException(Ui.T("Chemin hors projet ou exclu."));
            path = Path.Combine(path, segment);
            if (File.Exists(path) || Directory.Exists(path))
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException(Ui.T("Chemin hors projet ou exclu."));
            }
        }
        return path;
    }

    internal IEnumerable<string> Files(Action<string>? excluded = null)
    {
        var directories = new Stack<string>();
        directories.Push(Root);
        while (directories.TryPop(out var folder))
        {
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { excluded?.Invoke(Path.GetRelativePath(Root, folder)); continue; }
            foreach (var entry in entries.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(entry);
                var relative = Path.GetRelativePath(Root, entry);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { excluded?.Invoke(relative); continue; }
                if (ExcludedName(name) || attributes.HasFlag(FileAttributes.ReparsePoint))
                { excluded?.Invoke(relative); continue; }
                if (attributes.HasFlag(FileAttributes.Directory)) directories.Push(entry);
                else if (TextExtensions.Contains(Path.GetExtension(name))) yield return relative;
                else excluded?.Invoke(relative);
            }
        }
    }

    internal SourceFile Read(string relative)
    {
        var path = Resolve(relative);
        if (!TextExtensions.Contains(Path.GetExtension(path)) || !File.Exists(path) || new FileInfo(path).Length > 512 * 1024)
            throw new IOException(Ui.T("Fichier absent, exclu ou trop volumineux."));
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 512 * 1024) throw new IOException(Ui.T("Fichier absent, exclu ou trop volumineux."));
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        Encoding encoding = bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? new UTF8Encoding(true, true) :
            bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }) ? new UnicodeEncoding(false, true, true) :
            bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }) ? new UnicodeEncoding(true, true, true) : new UTF8Encoding(false, true);
        string text;
        try { text = encoding.GetString(bytes, encoding.GetPreamble().Length, bytes.Length - encoding.GetPreamble().Length); }
        catch (DecoderFallbackException) { throw new IOException(Ui.T("Encodage non pris en charge.")); }
        if (text.Contains('\0')) throw new IOException(Ui.T("Encodage non pris en charge."));
        return new(relative, text, bytes, encoding, encoding.WebName + (encoding.GetPreamble().Length > 0 ? " BOM" : ""));
    }

    internal SourceChange Propose(SourceFile file, string oldText, string newText)
    {
        // Model text often uses LF while an existing Windows file uses CRLF.
        // Match the exact passage using the file's line ending and preserve it in the replacement.
        if (file.Text.Contains("\r\n", StringComparison.Ordinal) && !oldText.Contains('\r'))
        {
            oldText = oldText.Replace("\n", "\r\n");
            newText = newText.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }
        var position = file.Text.IndexOf(oldText, StringComparison.Ordinal);
        if (oldText.Length == 0 || position < 0 ||
            file.Text.IndexOf(oldText, position + 1, StringComparison.Ordinal) >= 0)
            throw new IOException(Ui.T("Le passage à remplacer doit être unique et exact."));
        return new(file, file.Text[..position] + newText + file.Text[(position + oldText.Length)..]);
    }

    internal SourceChange ProposeNew(string relative, string content)
    {
        var path = Resolve(relative);
        if (!TextExtensions.Contains(Path.GetExtension(path)) || !Directory.Exists(Path.GetDirectoryName(path)) ||
            File.Exists(path) || Directory.Exists(path) || Encoding.UTF8.GetByteCount(content) > 512 * 1024)
            throw new IOException(Ui.T("Création impossible dans ce chemin."));
        return new(new(relative, "", [], new UTF8Encoding(false, true), "utf-8", false), content);
    }

    internal void Apply(SourceChange change)
    {
        if (change.State != "Proposé") throw new IOException(Ui.T("Modification déjà traitée."));
        if (change.Bytes.Length > 512 * 1024) throw new IOException(Ui.T("Fichier absent, exclu ou trop volumineux."));
        if (change.Before.Exists) Replace(change.Before.RelativePath, change.Before.Bytes, change.Bytes);
        else WriteNew(change.Before.RelativePath, change.Bytes);
        change.State = "Appliqué";
        applied.Add(change);
    }

    internal void Undo(SourceChange change)
    {
        if (!applied.Contains(change) || change.State == "Annulé")
            throw new IOException(Ui.T("Modification déjà traitée."));
        if (change.Before.Exists) Replace(change.Before.RelativePath, change.Bytes, change.Before.Bytes);
        else RemoveNew(change.Before.RelativePath, change.Bytes);
        change.State = "Annulé";
        applied.Remove(change);
    }

    private void WriteNew(string relative, byte[] bytes)
    {
        var path = Resolve(relative);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".studio-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var buffer = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                buffer.Write(bytes);
                buffer.Flush(true);
            }
            File.Move(temporary, Resolve(relative), false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void RemoveNew(string relative, byte[] expected)
    {
        if (!Read(relative).Bytes.AsSpan().SequenceEqual(expected))
            throw new IOException(Ui.T("Modification externe détectée. Rechargez le fichier."));
        var path = Resolve(relative);
        var backup = path + ".studio-" + Guid.NewGuid().ToString("N") + ".bak";
        File.Move(path, backup, false);
        if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(expected))
        {
            if (!File.Exists(path)) File.Move(backup, path, false);
            throw new IOException(Ui.T("Modification externe détectée. Rechargez le fichier."));
        }
        File.Delete(backup);
    }

    private void Replace(string relative, byte[] expected, byte[] replacement)
    {
        var path = Resolve(relative);
        if (!Read(relative).Bytes.AsSpan().SequenceEqual(expected))
            throw new IOException(Ui.T("Modification externe détectée. Rechargez le fichier."));
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".studio-" + Guid.NewGuid().ToString("N") + ".tmp");
        var backup = temporary + ".bak";
        var preserveBackup = false;
        try
        {
            using (var buffer = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                buffer.Write(replacement);
                buffer.Flush(true);
            }
            if (!Read(relative).Bytes.AsSpan().SequenceEqual(expected))
                throw new IOException(Ui.T("Modification externe détectée. Rechargez le fichier."));
            // Replace atomically and retain the actual displaced file until the comparison is confirmed.
            File.Replace(temporary, Resolve(relative), backup);
            preserveBackup = true;
            if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(expected))
            {
                preserveBackup = true;
                if (Read(relative).Bytes.AsSpan().SequenceEqual(replacement))
                {
                    File.Replace(backup, Resolve(relative), null);
                    preserveBackup = false;
                }
                throw new IOException(Ui.T("Modification externe détectée. Rechargez le fichier.") +
                    (preserveBackup ? " " + backup : ""));
            }
            preserveBackup = false;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            if (!preserveBackup && File.Exists(backup)) File.Delete(backup);
        }
    }

    internal string Search(string query, int limit, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query)) return "";
        var matches = new List<string>();
        var errors = new List<string>();
        foreach (var file in Files())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var lines = Read(file).Text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                    matches.Add($"{file}:{i + 1}: {lines[i].TrimEnd('\r')[..Math.Min(lines[i].TrimEnd('\r').Length, 240)]}");
                    if (matches.Count == limit)
                        return string.Join('\n', matches) + "\n" + Ui.T("Résultats partiels.");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { if (errors.Count < 8) errors.Add(file + ": " + e.Message); }
        }
        return string.Join('\n', matches.Concat(errors));
    }

    internal async Task<CheckResult> Check(string kind, string path, CancellationToken token)
    {
        // The allowed commands still execute project code with the current user's privileges.
        // Only explicit project authorization enables them. No arbitrary shell arguments.
        string executable;
        string[] arguments;
        var absolute = Resolve(path);
        var extension = Path.GetExtension(absolute).ToLowerInvariant();
        if (kind is "dotnet-build" or "dotnet-test" && extension is ".csproj" or ".sln" or ".slnx")
        {
            executable = "dotnet";
            arguments = [kind == "dotnet-build" ? "build" : "test", absolute, "--no-restore", "--nologo"];
        }
        else if (kind is "python-compile" or "python-test" && extension == ".py")
        {
            executable = OperatingSystem.IsWindows() ? "python.exe" : "python3";
            arguments = kind == "python-compile"
                ? ["-I", "-B", "-c", "import sys,tokenize; p=sys.argv[1]; compile(tokenize.open(p).read(),p,'exec'); print('Syntax OK')", absolute]
                : ["-B", absolute];
        }
        else if (kind == "rust-check" && Path.GetFileName(absolute) == "Cargo.toml")
        {
            executable = "cargo";
            arguments = ["check", "--offline", "--manifest-path", absolute];
        }
        else if (kind == "cpp-compile" && extension is ".cpp" or ".cxx" or ".cc" || kind == "c-compile" && extension == ".c")
        {
            var names = kind == "cpp-compile" ? new[] { "g++", "clang++" } : new[] { "gcc", "clang" };
            executable = names.SelectMany(name => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                    .Where(p => Path.IsPathFullyQualified(p.Trim('"'))).Select(p => Path.Combine(p.Trim('"'),
                        OperatingSystem.IsWindows() ? name + ".exe" : name)))
                .FirstOrDefault(File.Exists) ?? throw new IOException(Ui.T("Compilateur C/C++ indisponible."));
            arguments = [kind == "cpp-compile" ? "-std=c++17" : "-std=c17", "-fsyntax-only", absolute];
        }
        else if (kind == "json-check" && extension == ".json")
        {
            try { using var json = JsonDocument.Parse(Read(path).Text); return new("JSON parse " + path, "JSON OK", "", 0); }
            catch (JsonException e) { return new("JSON parse " + path, "", e.Message, 1); }
        }
        else throw new IOException(Ui.T("Vérification indisponible pour ce fichier."));
        if (!File.Exists(absolute)) throw new IOException(Ui.T("Fichier absent, exclu ou trop volumineux."));
        var info = new ProcessStartInfo(executable) { WorkingDirectory = Root, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        if (kind is "python-compile" or "python-test") info.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info };
        try { if (!process.Start()) throw new IOException(Ui.T("Commande indisponible.")); }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException(Ui.T("Commande indisponible.") + " " + e.Message); }
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var output = ReadOutput(process.StandardOutput);
        var error = ReadOutput(process.StandardError);
        await process.WaitForExitAsync();
        return new(executable + " " + string.Join(" ", arguments.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a)),
            await output, await error, process.ExitCode, token.IsCancellationRequested);
    }

    private static async Task<string> ReadOutput(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[2048];
        while (await reader.ReadAsync(buffer) is var count && count > 0)
            if (text.Length < 64_000) text.Append(buffer, 0, Math.Min(count, 64_000 - text.Length));
        return text.Length == 64_000 ? text + "\n" + Ui.T("Résultats partiels.") : text.ToString();
    }
}

internal sealed record CheckResult(string Command, string Output, string Error, int ExitCode, bool Cancelled = false);
