using System.Text.Json;
using Odai;

namespace Studio;

internal enum ProgrammingProfile { Fast, Balanced, Deep }

internal sealed record ProgrammingPreferences(ProgrammingProfile Profile = ProgrammingProfile.Balanced,
    int KeepAliveSeconds = 300, bool Preload = false, bool SaveHistory = true)
{
    private static string PathName => Path.Combine(StudioOptions.Root, "programming-settings.json");

    internal static ProgrammingPreferences Load()
    {
        try
        {
            if (File.Exists(PathName) && JsonSerializer.Deserialize<ProgrammingPreferences>(File.ReadAllText(PathName)) is { } value)
                return value with { Profile = Enum.IsDefined(value.Profile) ? value.Profile : ProgrammingProfile.Balanced,
                    KeepAliveSeconds = Math.Clamp(value.KeepAliveSeconds, 0, 1800) };
        }
        catch (Exception e) when (LocalSession.StorageError(e) || e is JsonException) { }
        return new();
    }

    internal bool Save()
    {
        try
        {
            Directory.CreateDirectory(StudioOptions.Root);
            LocalSession.Atomic(PathName, JsonSerializer.SerializeToUtf8Bytes(this));
            return true;
        }
        catch (Exception e) when (LocalSession.StorageError(e)) { return false; }
    }
}

internal sealed record ProgrammingExchange(string Prompt, string Response, string Model, string State,
    DateTimeOffset At, string[] Attachments);

internal sealed class ProgrammingConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    public string Draft { get; set; } = "";
    public List<ProgrammingExchange> Exchanges { get; set; } = [];

    internal string Caption => string.IsNullOrWhiteSpace(Title) ? Ui.T("Nouvelle conversation") : Title;
    internal Message[] Messages() => Exchanges.Where(x => !string.IsNullOrWhiteSpace(x.Response))
        .SelectMany(x => new[] { new Message("user", x.Prompt),
            new Message("assistant", x.Response + (x.State == "stop" ? "" : "\n\n[" + Ui.T("Réponse incomplète") + "]")) }).ToArray();

    internal bool Matches(string query) => string.IsNullOrWhiteSpace(query) ||
        Caption.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Exchanges.Any(x => x.Prompt.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            x.Response.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            x.Attachments.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase)));
}

internal sealed class ProgrammingHistory
{
    private static string PathName => Path.Combine(StudioOptions.Root, "programming-history.json");
    private sealed record Archive(int Version, Guid? Current, ProgrammingConversation[] Conversations);
    internal List<ProgrammingConversation> Conversations { get; } = [];
    internal Guid? Current { get; set; }
    internal bool ReadError { get; private set; }

    internal static ProgrammingHistory Load()
    {
        var history = new ProgrammingHistory();
        if (!File.Exists(PathName)) return history;
        try
        {
            var archive = JsonSerializer.Deserialize<Archive>(File.ReadAllText(PathName));
            if (archive is not { Version: 1 } || archive.Conversations is null) throw new JsonException();
            if (archive.Conversations.Any(x => x is null || x.Exchanges is null || x.Title is null || x.Draft is null ||
                x.Exchanges.Any(e => e is null || e.Prompt is null || e.Response is null || e.Attachments is null)))
                throw new JsonException();
            history.Conversations.AddRange(archive.Conversations);
            history.Current = archive.Current;
        }
        catch (Exception e) when (LocalSession.StorageError(e) || e is JsonException)
        { history.ReadError = true; }
        return history;
    }

    internal bool Save(bool enabled)
    {
        if (!enabled) return true;
        if (ReadError) return false;
        try
        {
            Directory.CreateDirectory(StudioOptions.Root);
            LocalSession.Atomic(PathName, JsonSerializer.SerializeToUtf8Bytes(
                new Archive(1, Current, [.. Conversations])));
            return true;
        }
        catch (Exception e) when (LocalSession.StorageError(e)) { return false; }
    }
}

internal static class ProgrammingBudgets
{
    internal static ChatBudget Select(ProgrammingProfile profile, int configured, LocalModel? model, int inputLength,
        bool deepFits = false)
    {
        var context = Math.Clamp(configured, 1024, 32768);
        if (profile == ProgrammingProfile.Fast) context = Math.Min(context, 2048);
        if (profile == ProgrammingProfile.Deep && deepFits) context = Math.Max(context, 8192);
        if (model?.Context is > 0) context = Math.Min(context, model.Context.Value);
        var maximum = profile switch
        {
            ProgrammingProfile.Fast => 512,
            ProgrammingProfile.Deep => 4096,
            _ => 2048
        };
        var available = Math.Max(1, context - 400 - (inputLength + 1) / 2);
        return new(context, Math.Min(Math.Min(maximum, context / 2), available));
    }
}
