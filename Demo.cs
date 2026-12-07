using System.Net;
using System.Text;
using System.Text.Json;

namespace Odai;

public sealed class OdaiClient : IDisposable
{
    private readonly HttpClient http;

    public OdaiClient(int port, string secret)
    {
        if (port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = Timeout.InfiniteTimeSpan
        };
        http.DefaultRequestHeaders.Authorization = new("Bearer", secret);
    }

    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, Guid? id, CancellationToken token)
    {
        if (!path.StartsWith("v1/", StringComparison.Ordinal) || path.Contains('\\') || path.Contains('#') ||
            !Uri.TryCreate(http.BaseAddress, path, out var uri) || uri.Authority != http.BaseAddress!.Authority ||
            !uri.AbsolutePath.StartsWith("/v1/", StringComparison.Ordinal))
            throw new ArgumentException("Attendu : un chemin relatif dans v1.", nameof(path));
        using var request = new HttpRequestMessage(method, uri);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (id is not null) request.Headers.Add("X-Request-Id", id.Value.ToString());
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    public void Dispose() => http.Dispose();
}

internal static class Demo
{
    public static async Task<int> Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var secret = Environment.GetEnvironmentVariable("ODAI_TOKEN");
        if (string.IsNullOrEmpty(secret))
        {
            Console.Error.WriteLine("ODAI_TOKEN requis.");
            return 2;
        }
        var port = int.TryParse(Environment.GetEnvironmentVariable("ODAI_PORT"), out var configured) ? configured : 11435;
        using var client = new OdaiClient(port, secret);
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            var task = args.ElementAtOrDefault(0) ?? "models";
            var input = args.ElementAtOrDefault(1) ?? "Une bibliotèque de cartier prête des livres.";
            var model = args.ElementAtOrDefault(2);
            var thinking = args.ElementAtOrDefault(3) ?? "off";
            var outputLanguage = task == "translate" ? "en" : "fr";
            var instruction = task switch
            {
                "correct" => "Corrige uniquement l’orthographe du texte. Préserve le sens.",
                "rephrase" => "Reformule le texte sans ajouter de fait.",
                "summarize" => "Résume le texte sans ajouter de fait.",
                "translate" => "Traduis le texte en anglais.",
                "json" => "Extrais la ville uniquement.",
                _ => null
            };
            var schema = JsonSerializer.Deserialize<JsonElement>("""{"type":"object","properties":{"ville":{"type":"string"}},"required":["ville"],"additionalProperties":false}""");
            var (method, path, body) = task switch
            {
                "models" or "health" or "resources" => (HttpMethod.Get, "v1/" + task, (object?)null),
                "embed" => (HttpMethod.Post, "v1/embeddings", new { input = new[] { input } } as object),
                "extract" => (HttpMethod.Post, "v1/extract", new { text = input } as object),
                "index" => (HttpMethod.Put, "v1/spaces/demo/documents/doc", new { version = args.ElementAtOrDefault(2) ?? "v1", title = "Document fictif", text = input } as object),
                "search" => (HttpMethod.Post, "v1/spaces/demo/search", new { query = input } as object),
                "delete" => (HttpMethod.Delete, "v1/spaces/demo", null),
                "cancel" when Guid.TryParse(input, out var id) => (HttpMethod.Delete, "v1/requests/" + id, null),
                "chat" or "correct" or "rephrase" or "summarize" or "translate" or "json" =>
                    (HttpMethod.Post, "v1/chat", new
                    {
                        model, messages = new[] { new Message("user", input) }, system = instruction,
                        language = outputLanguage, thinking, schema = task == "json" ? (JsonElement?)schema : null
                    } as object),
                _ => throw new ArgumentException("Commande inconnue. Utilisez models, health, resources, chat, correct, rephrase, summarize, extract, translate, json, embed, index, search, delete ou cancel.")
            };
            var requestId = Guid.NewGuid();
            Console.Error.WriteLine($"Demande {requestId:D}");
            using var response = await client.Send(method, path, body, requestId, stop.Token);
            if (response.Content.Headers.ContentType?.MediaType != "application/x-ndjson")
            {
                Console.WriteLine(await response.Content.ReadAsStringAsync(stop.Token));
                return response.IsSuccessStatusCode ? 0 : 1;
            }
            await using var stream = await response.Content.ReadAsStreamAsync(stop.Token);
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(stop.Token) is { } line)
            {
                Console.WriteLine(line);
                using var item = JsonDocument.Parse(line);
                var type = item.RootElement.GetProperty("type").GetString();
                if (type == "done") return 0;
                if (type == "error") return 1;
            }
            return 1;
        }
        catch (OperationCanceledException) { return 130; }
        catch (Exception e) when (e is HttpRequestException or ArgumentException)
        {
            Console.Error.WriteLine("Commande invalide ou serveur ODAI inaccessible.");
            return 1;
        }
        finally { Console.CancelKeyPress -= handler; }
    }
}
