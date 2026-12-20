using System.Diagnostics;
using System.Text;
using Studio;
using Odai;

if (args.Length != 1 || !Directory.Exists(args[0]))
    throw new ArgumentException("Supply an existing disposable qualification directory.");
var root = Path.GetFullPath(args[0]);
var work = new ProjectWorkspace(root);
var count = 0;
void Require(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
    count++;
}
void Rejected(Action action, string description)
{
    try { action(); }
    catch (IOException) { Require(true, description); return; }
    throw new InvalidOperationException("Unexpected operation: " + description);
}
void Write(string path, string value) => File.WriteAllText(Path.Combine(root, path), value, new UTF8Encoding(true));
async Task<CheckResult> Check(string kind, string path)
{
    var result = await work.Check(kind, path, CancellationToken.None);
    Console.WriteLine(result.Command + "\n" + result.Output + "\n" + result.Error + "\nExit: " + result.ExitCode);
    return result;
}

Write("fixture.py", "def add(a, b):\r\n    return a - b\r\nassert add(2, 3) == 5\r\n");
Write("data.json", "{\"value\": 5}");
Write(".env.txt", "SYNTHETIC SECRET");
var original = work.Read("fixture.py");
Require(work.Files().Contains("fixture.py") && !work.Files().Contains(".env.txt"), "file enumeration and exclusion");
Require(work.Search("return a - b", 10, CancellationToken.None).Contains("fixture.py:2"), "symbol/text search");
Rejected(() => work.Read("../outside.txt"), "path traversal rejected");
Rejected(() => work.Read(".env.txt"), "private-name exclusion");
Rejected(() => work.Propose(original, "nonexistent", "new"), "nonexistent passage rejected");
var proposal = work.Propose(original, "return a - b", "return a + b");
var multiline = work.Propose(original, "def add(a, b):\n    return a - b", "def add(a, b):\n    return a + b");
Require(multiline.After.Contains("def add(a, b):\r\n    return a + b"), "LF model patch preserves CRLF source");
Require(proposal.State == "Proposé" && work.Read("fixture.py").Text == original.Text, "proposal has no write");
Require((await Check("python-test", "fixture.py")).ExitCode != 0, "real Python assertion failure");
work.Apply(proposal);
Require(work.Read("fixture.py").Text.Contains("return a + b"), "apply exact replacement");
Require(work.Read("fixture.py").Bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }), "UTF-8 BOM preserved");
Require((await Check("python-test", "fixture.py")).ExitCode == 0, "real Python test succeeds after fix");
Require((await Check("python-compile", "fixture.py")).ExitCode == 0, "Python syntax verification");
work.Undo(proposal);
Require(work.Read("fixture.py").Bytes.AsSpan().SequenceEqual(original.Bytes), "undo restores original bytes");
var conflict = work.Propose(original, "return a - b", "return a + b");
Write("fixture.py", original.Text + "# external\r\n");
Rejected(() => work.Apply(conflict), "external modification blocks apply");
Require(work.Read("fixture.py").Text.EndsWith("# external\r\n"), "external modification preserved");
var changed = work.Propose(work.Read("fixture.py"), "return a - b", "return a + b");
work.Apply(changed);
Write("fixture.py", work.Read("fixture.py").Text + "# later\r\n");
Rejected(() => work.Undo(changed), "external modification blocks undo");
Require(work.Read("fixture.py").Text.EndsWith("# later\r\n"), "independent subsequent edit preserved");
var creation = work.ProposeNew("new_test.py", "assert True\n");
Require(!File.Exists(Path.Combine(root, "new_test.py")), "new file proposal has no write");
work.Apply(creation);
Require(work.Read("new_test.py").Text == "assert True\n", "create source file");
work.Undo(creation);
Require(!File.Exists(Path.Combine(root, "new_test.py")), "undo created file");
Require((await Check("json-check", "data.json")).ExitCode == 0, "valid JSON");
Write("data.json", "{oops}");
Require((await Check("json-check", "data.json")).ExitCode != 0, "invalid JSON");
Write("slow.py", "import time\ntime.sleep(30)\n");
using (var cancel = new CancellationTokenSource(750))
{
    var stopped = await work.Check("python-test", "slow.py", cancel.Token);
    Require(stopped.Cancelled && stopped.ExitCode != 0, "running child process cancelled");
}

Directory.CreateDirectory(Path.Combine(root, "cs"));
Write("cs/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>");
Write("cs/Program.cs", "System.Console.WriteLine(unknown);");
var info = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
foreach (var arg in new[] { "restore", Path.Combine(root, "cs", "App.csproj"), "--ignore-failed-sources", "--nologo" })
    info.ArgumentList.Add(arg);
using (var restore = Process.Start(info)!)
{
    await restore.WaitForExitAsync();
    Require(restore.ExitCode == 0, "local .NET fixture restore");
}
Require((await Check("dotnet-build", "cs/App.csproj")).ExitCode != 0, "real C# compiler error");
var cs = work.Propose(work.Read("cs/Program.cs"), "unknown", "\"ok\"");
work.Apply(cs);
Require((await Check("dotnet-build", "cs/App.csproj")).ExitCode == 0, "real C# compilation after correction");

Directory.CreateDirectory(Path.Combine(root, "rust", "src"));
Write("rust/Cargo.toml", "[package]\nname = \"odai_fixture\"\nversion = \"0.1.0\"\nedition = \"2021\"\n");
File.WriteAllText(Path.Combine(root, "rust", "Cargo.toml"), work.Read("rust/Cargo.toml").Text, new UTF8Encoding(false));
File.WriteAllText(Path.Combine(root, "rust", "src", "lib.rs"), "pub fn add(a: i32, b: i32) -> i32 { a + b }\n", new UTF8Encoding(false));
Require((await Check("rust-check", "rust/Cargo.toml")).ExitCode == 0, "real offline Rust check");

var blocks = MarkdownView.CodeBlocks("Un programme.\r\n\r\n```cpp bonjour.cpp\r\n#include <iostream>\r\nint main() { return 0; }\r\n```\r\n\r\n```python tests.py\nassert True\n```");
Require(blocks.Length == 2 && blocks[0].FileName == "bonjour.cpp" && blocks[1].FileName == "tests.py", "independent code blocks and suggested names");
Require(MarkdownView.CodeBlocks("### Fichier : `bonjour.cpp`\n\n```cpp\nint main() {}\n```")[0].FileName == "bonjour.cpp",
    "filename inferred from explicit preceding Markdown heading");
Require(MarkdownView.CodeBlocks("```cpp\n// bonjour.cpp\nint main() {}\n```")[0].FileName == "bonjour.cpp",
    "filename inferred from first source comment");
Require(blocks[0].Text == "#include <iostream>\r\nint main() { return 0; }\r\n" && blocks[1].Text == "assert True\n",
    "fenced code extracted exactly including CRLF and LF");
var incomplete = MarkdownView.CodeBlocks("```rs filename=../demo.rs\nfn main() {}\n");
Require(incomplete.Length == 1 && !incomplete[0].Complete && incomplete[0].FileName == "demo.rs", "incomplete code and safe suggested filename");
var detected = new LocalModel(new Model("fixture", "digest", 100), new ModelOptions(["completion"], true), Context: 32768);
var fast = ProgrammingBudgets.Select(ProgrammingProfile.Fast, 4096, detected, 20);
var balanced = ProgrammingBudgets.Select(ProgrammingProfile.Balanced, 4096, detected, 20);
var deep = ProgrammingBudgets.Select(ProgrammingProfile.Deep, 4096, detected, 20, true);
Require(fast.Context == 2048 && fast.Output == 512 && balanced.Context == 4096 && balanced.Output == 2048 &&
    deep.Context == 8192 && deep.Output == 4096, "profile budgets adapt to request and available context");
Require(ProgrammingBudgets.Select(ProgrammingProfile.Deep, 4096, detected, 20).Context == 4096, "deep context limited without measured headroom");
var messages = Enumerable.Range(0, 40).SelectMany(i => new[]
{ new Message("user", new string('u', 180)), new Message("assistant", new string('a', 250)) }).ToArray();
var bounded = balanced.Select(messages, "last question", out var partial);
Require(partial && bounded.Length <= 31 && bounded[^1].Content == "last question", "long history is bounded and partial context is reported");
var historyRoot = Path.Combine(root, "history");
Directory.CreateDirectory(historyRoot);
File.Delete(Path.Combine(historyRoot, "programming-history.json"));
File.Delete(Path.Combine(historyRoot, "programming-settings.json"));
StudioOptions.Root = historyRoot;
var history = ProgrammingHistory.Load();
var conversation = new ProgrammingConversation { Title = "Synthetic Rust question", Draft = "Unsent local draft" };
conversation.Exchanges.Add(new("Prompt", "Answer with code", "fixture", "stop", DateTimeOffset.UtcNow, ["fixture.rs"]));
history.Conversations.Add(conversation);
history.Current = conversation.Id;
Require(history.Save(true), "local archive saved");
var recovered = ProgrammingHistory.Load();
Require(recovered.Conversations.Count == 1 && recovered.Current == conversation.Id &&
    recovered.Conversations[0].Draft == conversation.Draft && recovered.Conversations[0].Matches("fixture.rs"),
    "history and draft survive reload and attachment names are searchable");
var archive = Path.Combine(historyRoot, "programming-history.json");
File.WriteAllText(archive, "invalid archive");
var malformed = ProgrammingHistory.Load();
Require(malformed.ReadError && !malformed.Save(true) && File.ReadAllText(archive) == "invalid archive",
    "malformed history retained without overwriting");
var preference = new ProgrammingPreferences(ProgrammingProfile.Deep, 0, false, false);
Require(preference.Save() && ProgrammingPreferences.Load() == preference, "programming preferences save and reload");
Console.WriteLine($"PASS {count} assertions");
