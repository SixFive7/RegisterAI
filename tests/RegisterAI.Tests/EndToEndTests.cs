// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The published executable against the fake harness, out of process: golden documents,
/// a repeat, a timeout, a non-ASCII path through every hop, and the documents' shape
/// against the schema describe publishes.
/// </summary>
internal sealed class EndToEndTests
{
    /// <summary>
    /// Register, status and unregister, each against a committed golden document with the
    /// scratch folder and the version replaced by placeholders.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task RegisterStatusAndUnregisterMatchTheirGoldenDocuments()
    {
        using var scratch = Scratch.Create("golden");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[][] runs =
        [
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", root, "--env", "DEMO_HOME=secret-value", .. fakes.Arguments, "--", server, "--stdio"],
            ["status", "--name", "demo", "--owned-root", root, .. fakes.Arguments, "--", server, "--stdio"],
            ["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. fakes.Arguments],
        ];

        foreach (var arguments in runs)
        {
            var run = await Tool.RunAsync(sandbox, arguments);

            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(run.Output).DoesNotContain("secret-value");

            using var document = Tool.Document(run);
            var normal = Normalize(run.Output, scratch.Folder);
            var golden = Path.Combine(RepositoryTree.Root, "tests", "RegisterAI.Tests", "Golden", arguments[0] + ".json");

            if (!File.Exists(golden))
            {
                await File.WriteAllTextAsync(golden, normal);
                throw new InvalidOperationException($"'{golden}' did not exist and was written from this run. Read it, and commit it if it is right.");
            }

            await Assert.That(normal).IsEqualTo(await File.ReadAllTextAsync(golden));
        }
    }

    /// <summary>A second register changes nothing, runs only the reads, and exits 0.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARepeatedRegisterChangesNothing()
    {
        using var scratch = Scratch.Create("repeat2");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Path.Combine(Directory.CreateDirectory(scratch.In("apps")).FullName, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] register = ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", server];

        _ = await Tool.RunAsync(sandbox, register);
        var again = await Tool.RunAsync(sandbox, register);

        using var document = Tool.Document(again);
        var results = document.RootElement.GetProperty("results");

        await Assert.That(again.ExitCode).IsEqualTo(0);
        await Assert.That(results[0].GetProperty("action").GetString()).IsEqualTo("none");
        await Assert.That(results[1].GetProperty("action").GetString()).IsEqualTo("none");
        await Assert.That(results[0].GetProperty("ran").GetArrayLength()).IsEqualTo(0);

        // Codex: its list, and the settings of the caller's own entry. No app-server.
        await Assert.That(string.Join(' ', results[1].GetProperty("ran").EnumerateArray().Select(ran => ran.GetProperty("argv").EnumerateArray().Last().GetString())))
            .IsEqualTo("--json demo");
    }

    /// <summary>
    /// The Codex settings through the published executable and the fake harness as a
    /// process: written in one conversation with app-server over its pipes, read back,
    /// reported by status, and left alone by a repeat that starts no app-server. No
    /// app-server it starts begins the plugin sync, which would take its lock under
    /// <c>.tmp</c> in Codex's home and leave a stand-in for the sync's git running after
    /// it, holding the app-server's output. An app-server that never answers
    /// is stopped when the budget is spent, and one that is not there exits at once; in
    /// both the entry stays registered, and the exit code is 6.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCodexSettingsAreWrittenOverAppServersPipesAndReadBack()
    {
        using var scratch = Scratch.Create("settings");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Path.Combine(Directory.CreateDirectory(scratch.In("apps")).FullName, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] register(params string[] options) => ["register", "--name", "demo", "--harness", "codex", .. fakes.Arguments, .. options, "--", server];

        var first = await Tool.RunAsync(sandbox, register("--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700"));

        await Assert.That(first.ExitCode).IsEqualTo(0);

        using (var document = Tool.Document(first))
        {
            var result = document.RootElement.GetProperty("results")[0];

            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
            await Assert.That(ResultText.Settings(result.GetProperty("after"))).IsEqualTo("approve 60 700");
            await Assert.That(ResultText.Ran(result)).IsEqualTo("list add list get app-server get");
            await Assert.That(result.GetProperty("said").GetString()!).Contains("config/value/write mcp_servers.demo.tool_timeout_sec = 700: ok");
        }

        using (var status = Tool.Document(await Tool.RunAsync(sandbox, ["status", "--name", "demo", "--harness", "codex", .. fakes.Arguments, "--", server])))
        {
            await Assert.That(ResultText.Settings(status.RootElement.GetProperty("results")[0])).IsEqualTo("approve 60 700");
        }

        using (var again = Tool.Document(await Tool.RunAsync(sandbox, register("--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700"))))
        {
            var result = again.RootElement.GetProperty("results")[0];

            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("none");
            await Assert.That(ResultText.Ran(result)).IsEqualTo("list get");
        }

        // A talk starts only while what a write needs is left: 3 s of a --timeout of 10, or
        // of the default 30. On a loaded machine on 2026-12-21 the list and the get before
        // it left 1.2 s of a --timeout of 3, where 1.5 s was needed. The silent app-server is
        // stopped when the budget is spent, so its arm takes its whole --timeout; the absent
        // one exits at once and keeps the default.
        foreach (var (mode, timeout, why) in new (string, string[], string)[]
        {
            ("silent", ["--timeout", "10"], "tool_timeout_sec should be 800 and is not known: 'codex app-server' did not answer in time and was stopped"),
            ("absent", [], "tool_timeout_sec should be 800 and is 700: 'codex app-server' exited 1"),
        })
        {
            sandbox["FAKEHARNESS_APPSERVER"] = mode;

            var clock = Stopwatch.StartNew();
            var run = await Tool.RunAsync(sandbox, register(["--tool-timeout", "800", .. timeout]));
            clock.Stop();

            using var document = Tool.Document(run);
            var result = document.RootElement.GetProperty("results")[0];
            var appServer = result.GetProperty("ran").EnumerateArray().Single(ran => ran.GetProperty("argv").EnumerateArray().Last().GetString() is "app-server");

            await Assert.That(run.ExitCode).IsEqualTo(6);
            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("none");
            await Assert.That(result.GetProperty("after").GetProperty("state").GetString()).IsEqualTo("ours");
            await Assert.That(ResultText.Advice(result, "settings-not-set")!).Contains(why);
            await Assert.That(result.GetProperty("error").GetString()!).Contains(why);
            await Assert.That(appServer.GetProperty("timedOut").GetBoolean()).IsEqualTo(mode is "silent");
            await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(50));
        }

        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();
    }

    /// <summary>
    /// A harness that hangs is stopped when the run's budget is spent: the run fails with
    /// exit code 1 well before the harness would have finished.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AHangingHarnessIsStoppedWhenTheBudgetIsSpent()
    {
        using var scratch = Scratch.Create("timeout");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var script = scratch.In("script.json");

        await File.WriteAllTextAsync(script, "{\"rules\":[{\"args\":[\"mcp\",\"add\"],\"sleepMs\":60000}]}");
        sandbox["FAKEHARNESS_SCRIPT"] = script;

        var clock = Stopwatch.StartNew();
        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "claude-code", "--timeout", "3", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        clock.Stop();

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("failed");
        await Assert.That(result.GetProperty("ran")[0].GetProperty("timedOut").GetBoolean()).IsTrue();
        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(50));
    }

    /// <summary>
    /// Programs that register their servers at the same moment, as at the start of Windows, each
    /// find theirs in every harness afterwards, and none is left when they take them out at the
    /// same moment.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task CallsAtTheSameMomentDoNotUndoEachOther()
    {
        using var scratch = Scratch.Create("together");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        string[] names = ["demo", "demo2", "demo3", "demo4"];

        async Task<string> together(string verb, params string[] tail)
        {
            var running = names.Select(name => Tool.Start(sandbox, [verb, "--name", name, "--timeout", "120", .. fakes.Arguments, .. tail])).ToList();
            var ends = new List<string>();

            foreach (var call in running)
            {
                using (call)
                {
                    var run = await call.EndAsync(TimeSpan.FromSeconds(120));
                    using var document = Tool.Document(run);

                    ends.Add(run.ExitCode + ":" + string.Join(',', document.RootElement.GetProperty("results").EnumerateArray().Select(result => result.GetProperty(verb is "status" ? "state" : "action").GetString())));
                }
            }

            return string.Join(' ', ends.Distinct());
        }

        await Assert.That(await together("register", "--", @"C:\Apps\Demo\demo-mcp.exe")).IsEqualTo("0:added,added,added");
        await Assert.That(await together("status", "--", @"C:\Apps\Demo\demo-mcp.exe")).IsEqualTo("0:ours-stale,ours-stale,ours-stale");
        await Assert.That(await together("unregister", "--owned-root", @"C:\Apps\Demo")).IsEqualTo("0:removed,removed,removed");
        await Assert.That(await together("status")).IsEqualTo("0:absent,absent,absent");
    }

    /// <summary>
    /// A server path with a non-ASCII letter is written and read back unchanged by both
    /// harnesses: through the argument vector, Claude Code's file, Codex's list output and
    /// the document.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANonAsciiPathSurvivesEveryHop()
    {
        using var scratch = Scratch.Create("utf8");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "D" + "\u00EB" + "mo")).FullName;
        var server = Path.Combine(root, "d" + "\u00EB" + "mo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. fakes.Arguments, "--", server]);

        using var document = Tool.Document(run);

        await Assert.That(run.ExitCode).IsEqualTo(0);

        foreach (var result in document.RootElement.GetProperty("results").EnumerateArray())
        {
            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
            await Assert.That(result.GetProperty("after").GetProperty("state").GetString()).IsEqualTo("ours");
            await Assert.That(result.GetProperty("after").GetProperty("command").GetString()).IsEqualTo(server);
        }
    }

    /// <summary>
    /// One call that names no harness is enough for a program that knows none of them: each
    /// is registered, has the time limits it knows, says which it does not, and carries the
    /// name a person knows it by.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ACallThatNamesNoHarnessGivesEachWhatItHas()
    {
        using var scratch = Scratch.Create("nonamed");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = scratch.In("demo-mcp.exe");

        await File.WriteAllTextAsync(server, "a server");

        async Task<string> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);

            using var document = Tool.Document(done);

            return ResultText.PerHarness(document);
        }

        await Assert.That(await run(["register", "--name", "demo", "--startup-timeout", "60", "--tool-timeout", "600", .. fakes.Arguments, "--", server])).IsEqualTo(
            "Claude Code: added ours approve, settings-not-set\nCodex: added ours approve 60 600\nDeepSeek Harness: added ours approve 60 600");
        await Assert.That(await run(["status", "--name", "demo", .. fakes.Arguments, "--", server])).IsEqualTo(
            "Claude Code: ours approve\nCodex: ours approve 60 600\nDeepSeek Harness: ours approve 60 600");
        await Assert.That(await run(["unregister", "--name", "demo", .. fakes.Arguments, "--", server])).IsEqualTo(
            "Claude Code: removed absent -\nCodex: removed absent -\nDeepSeek Harness: removed absent -");
    }

    /// <summary>
    /// What the page for installers tells a program with a switch for each harness to do: the call at
    /// a start leaves out what is switched off, its answer shows an entry that is still there, one
    /// more call takes that away, and the next start without the option puts it back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProgramLeavesOutTheHarnessAPersonSwitchedOff()
    {
        using var scratch = Scratch.Create("switchedoff");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = scratch.In("demo-mcp.exe");

        await File.WriteAllTextAsync(server, "a server");

        async Task<string> run(string verb, params string[] options)
        {
            var done = await Tool.RunAsync(sandbox, [verb, "--name", "demo", .. options, .. fakes.Arguments, "--", server]);

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);

            using var document = Tool.Document(done);

            return ResultText.PerHarness(document);
        }

        await Assert.That(await run("register")).IsEqualTo("Claude Code: added ours approve\nCodex: added ours approve - -\nDeepSeek Harness: added ours approve - -");
        await Assert.That(await run("register", "--except-harness", "codex")).IsEqualTo("Claude Code: none ours approve\nCodex: excepted ours approve - -\nDeepSeek Harness: none ours approve - -");
        await Assert.That(await run("unregister", "--harness", "codex")).IsEqualTo("Codex: removed absent -");
        await Assert.That(await run("register", "--except-harness", "codex")).IsEqualTo("Claude Code: none ours approve\nCodex: excepted absent -\nDeepSeek Harness: none ours approve - -");
        await Assert.That(await run("register")).IsEqualTo("Claude Code: none ours approve\nCodex: added ours approve - -\nDeepSeek Harness: none ours approve - -");
    }

    /// <summary>
    /// The documents hold the shape describe publishes: the keys each object must have
    /// and may have, and every published word from its list.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheDocumentsHoldTheShapeDescribePublishes()
    {
        using var scratch = Scratch.Create("shape");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var described = await Tool.RunAsync(sandbox, "describe");

        using var describe = Tool.Document(described);
        var schema = describe.RootElement.GetProperty("output");
        var definitions = schema.GetProperty("$defs");
        var names = describe.RootElement.GetProperty("harnesses").EnumerateArray().ToDictionary(harness => harness.GetProperty("id").GetString()!, harness => harness.GetProperty("name").GetString());

        string[][] runs =
        [
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"],
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--dry-run", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ["register", "--name", "demo", "--except-harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"],
            ["status", "--name", "demo", .. fakes.Arguments],
            ["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ["status", "--name", "bad name"],
        ];

        foreach (var arguments in runs)
        {
            using var document = Tool.Document(await Tool.RunAsync(sandbox, arguments));
            var root = document.RootElement;

            await Assert.That(Keys(root)).IsEqualTo(Required(schema));

            foreach (var result in root.GetProperty("results").EnumerateArray())
            {
                var kind = arguments[0] is "status" ? "statusResult" : "changeResult";
                var expected = Required(definitions.GetProperty("place")) + " " + Required(definitions.GetProperty(kind));

                await Assert.That(Keys(result)).IsEqualTo(string.Join(' ', expected.Split(' ').Order(StringComparer.Ordinal)));
                await Assert.That(Words(definitions.GetProperty("place").GetProperty("properties").GetProperty("harness"))).Contains(result.GetProperty("harness").GetString()!);
                await Assert.That(result.GetProperty("harnessName").GetString()).IsEqualTo(names[result.GetProperty("harness").GetString()!]);

                foreach (var advice in result.GetProperty("advice").EnumerateArray())
                {
                    await Assert.That(Keys(advice)).IsEqualTo(Required(definitions.GetProperty("advice")));
                    await Assert.That(Words(definitions.GetProperty("advice").GetProperty("properties").GetProperty("code"))).Contains(advice.GetProperty("code").GetString()!);
                }

                if (kind is "changeResult")
                {
                    foreach (var entry in new[] { result.GetProperty("before"), result.GetProperty("after") })
                    {
                        await Assert.That(Keys(entry)).IsEqualTo(Required(definitions.GetProperty("entry")));
                        await Assert.That(Words(definitions.GetProperty("entry").GetProperty("properties").GetProperty("state"))).Contains(entry.GetProperty("state").GetString()!);
                    }

                    await Assert.That(Words(definitions.GetProperty("changeResult").GetProperty("properties").GetProperty("action"))).Contains(result.GetProperty("action").GetString()!);

                    foreach (var ran in result.GetProperty("ran").EnumerateArray())
                    {
                        await Assert.That(Keys(ran)).IsEqualTo(Required(definitions.GetProperty("ran")));
                    }
                }
                else
                {
                    await Assert.That(Words(definitions.GetProperty("entry").GetProperty("properties").GetProperty("state"))).Contains(result.GetProperty("state").GetString()!);
                }
            }
        }
    }

    /// <summary>The document with the scratch folder and the version replaced by placeholders.</summary>
    private static string Normalize(string output, string scratch)
    {
        var escaped = JsonSerializer.Serialize(scratch)[1..^1];
        var node = JsonNode.Parse(output)!;

        node["version"] = "<version>";

        return node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Replace(escaped, "<scratch>", StringComparison.OrdinalIgnoreCase)
            .ReplaceLineEndings("\n") + "\n";
    }

    private static string Keys(JsonElement element) =>
        string.Join(' ', element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

    private static string Required(JsonElement schema) =>
        string.Join(' ', schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()!).Order(StringComparer.Ordinal));

    private static List<string> Words(JsonElement property) =>
        [.. property.GetProperty("enum").EnumerateArray().Select(word => word.GetString()!)];
}
