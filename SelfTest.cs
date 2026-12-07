using System.Text.Json;

namespace Odai;

internal static class SelfTest
{
    public static async Task<int> Run()
    {
        static void Check(bool success, string description)
        {
            if (!success) throw new InvalidOperationException(description);
        }

        using var schema = JsonDocument.Parse("""{"type":"object","properties":{"ville":{"type":"string"},"total":{"type":"integer"}},"required":["ville","total"],"additionalProperties":false}""");
        Structured.CheckSchema(schema.RootElement);
        Check(Structured.ValidateAnswer(schema.RootElement, """{"ville":"Lormeval","total":12}""").GetProperty("total").GetInt32() == 12,
            "Validation schéma");
        foreach (var invalid in new[] { """{"ville":"Lormeval","total":"12"}""", """{"ville":"A","ville":"B","total":12}""",
            """{"ville":"A","total":12,"extra":false}""", """{"ville":"A"}""" })
        {
            try
            {
                Structured.ValidateAnswer(schema.RootElement, invalid);
                throw new InvalidOperationException("JSON invalide accepté.");
            }
            catch (ApiFault f) when (f.Code == "invalid_structured_output") { }
        }
        using var unknown = JsonDocument.Parse("""{"type":"object","$ref":"https://example.invalid"}""");
        try { Structured.CheckSchema(unknown.RootElement); throw new InvalidOperationException("Mot-clé accepté."); }
        catch (ApiFault f) when (f.Code == "unsupported_schema") { }
        Check(new Calculation("add", new Calculation("subtract", 36, 12).Evaluate(), 7).Evaluate() == 31, "Calcul décimal");
        var words = string.Concat(Enumerable.Repeat("É😀á", 500));
        var chunks = LocalIndex.Split(words).ToArray();
        Check(chunks.Length > 1 && chunks.All(c => words.AsSpan(c.Start, c.Text.Length).SequenceEqual(c.Text)),
            "Découpage avec provenance");
        Check(chunks[^1].Start + chunks[^1].Text.Length == words.Length, "Fin du document");

        var queue = new WorkQueue(1, 1);
        var active = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.Run("a", active, 10_000, default, async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var queued = queue.Run("a", Guid.NewGuid(), 3_000, default, _ => Task.CompletedTask);
        try
        {
            await queue.Run("b", Guid.NewGuid(), null, default, _ => Task.CompletedTask);
            throw new InvalidOperationException("File pleine acceptée.");
        }
        catch (ApiFault f) when (f.Code == "queue_full") { }
        Check(!queue.Cancel("b", active) && queue.Cancel("a", active), "Annulation et isolation");
        try { await first; throw new InvalidOperationException("Annulation perdue."); }
        catch (ApiFault f) when (f.Code == "cancelled") { }
        await queued;
        var blocked = queue.Run("a", Guid.NewGuid(), 20, default, token => Task.Delay(Timeout.Infinite, token));
        try { await blocked; throw new InvalidOperationException("Délai perdu."); }
        catch (ApiFault f) when (f.Code == "timeout") { }
        using var stopping = new CancellationTokenSource();
        var running = queue.Run("a", Guid.NewGuid(), 2_000, default, token => Task.Delay(Timeout.Infinite, token), stopping.Token);
        var waiting = queue.Run("b", Guid.NewGuid(), 2_000, default, _ => Task.CompletedTask, stopping.Token);
        Check(queue.Active == 1 && queue.InFlight == 2, "Mesure de charge");
        stopping.Cancel();
        foreach (var job in new[] { running, waiting })
        {
            try { await job; throw new InvalidOperationException("Arrêt ignoré."); }
            catch (ApiFault f) when (f.Code == "service_stopping") { }
        }
        Check(queue.InFlight == 0 && queue.Active == 0, "Restitution des places");
        try { Identity.Read("""{"app":"abcdefghijklmnopqrstuvwxyz123456","app":"abcdefghijklmnopqrstuvwxyz654321"}""");
            throw new InvalidOperationException("Identité dupliquée acceptée."); }
        catch (InvalidOperationException e) when (e.Message.Contains("ODAI_CLIENTS", StringComparison.Ordinal)) { }
        var wire = new StudioProviderContract();
        using (var provider = new Ollama(wire))
        {
            foreach (var think in new[] { false, true })
            {
                var finished = false;
                await foreach (var frame in provider.Chat("qwen3.5:9b", [new("user", "Bonjour")],
                    think, 4096, 512, null, 0, default))
                    finished = frame.Done;
                using var json = JsonDocument.Parse(wire.Body!);
                var payload = json.RootElement;
                Check(finished && wire.Url == "http://127.0.0.1:11434/api/chat" &&
                    payload.GetProperty("think").GetBoolean() == think &&
                    payload.GetProperty("options").GetProperty("num_ctx").GetInt32() == 4096 &&
                    payload.GetProperty("options").GetProperty("temperature").GetDouble() == 0,
                    "Contrat fournisseur Thinking et contexte.");
            }
        }
        Console.WriteLine("Tests automatisés : schéma, calcul, Unicode/provenance, saturation, isolation, annulation, arrêt et délai réussis.");
        return 0;
    }
}

internal sealed class StudioProviderContract : HttpMessageHandler
{
    public string? Body { get; private set; }
    public string? Url { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Url = request.RequestUri?.AbsoluteUri;
        Body = await request.Content!.ReadAsStringAsync(token);
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("""{"done":true,"done_reason":"stop","message":{"content":"Bonjour","thinking":"Séparé"}}""")
        };
    }
}
