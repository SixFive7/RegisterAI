// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The published executable with the fake harnesses, each as a process of its own.</summary>
internal sealed class EndToEndTests
{
    [Test]
    public async Task RegisterRepeatStatusAndUnregisterMatchTheContract()
    {
        using var scratch = Scratch.Create("golden");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));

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

            await Assert.That(normal).IsEqualTo(await File.ReadAllTextAsync(golden));

            if (arguments[0] == "register")
            {
                var again = await Tool.RunAsync(sandbox, arguments);
                using var second = Tool.Document(again);
                var results = second.RootElement.GetProperty("results");

                await Assert.That(again.ExitCode).IsEqualTo(0);
                await Assert.That(results[0].GetProperty("action").GetString()).IsEqualTo("none");
                await Assert.That(results[1].GetProperty("action").GetString()).IsEqualTo("none");
                await Assert.That(results[0].GetProperty("ran").GetArrayLength()).IsEqualTo(0);
                await Assert.That(ResultText.Ran(results[1])).IsEqualTo("list get");
                await Assert.That(again.Output).DoesNotContain("secret-value");
            }
        }
    }

    [Test]
    public async Task TheCodexSettingsAreWrittenOverAppServersPipesAndReadBack()
    {
        using var scratch = Scratch.Create("settings");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Scratch.Write(scratch.In("apps", "demo-mcp.exe"));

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

        // A --timeout of 3 was too short on a loaded PC on 2026-12-21: the list and the get left 1.2 s, and the app-server
        // is started only while 1.5 s are left. The silent one takes the whole time, and the absent one ends at once.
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

        // Codex's plugin sync makes this folder, and RegisterAI starts the app-server without it.
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();
    }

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

    /// <summary>Programs that start with Windows register their servers at the same moment.</summary>
    [Test]
    public async Task CallsAtTheSameMomentDoNotUndoEachOther()
    {
        using var scratch = Scratch.Create("together");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        string[] names = ["demo", "demo2", "demo3", "demo4"];

        async Task<string> together(string verb, params string[] tail)
        {
            var runs = await Task.WhenAll(names.Select(name => Child.RunAsync(
                Published.Require(),
                [verb, "--name", name, "--timeout", "120", .. fakes.Arguments, .. tail],
                TimeSpan.FromSeconds(120),
                environment: sandbox)));

            var ends = new List<string>();
            foreach (var run in runs)
            {
                using var document = Tool.Document(run);
                var property = verb is "status" ? "state" : "action";
                var values = document.RootElement.GetProperty("results").EnumerateArray().Select(result => result.GetProperty(property).GetString());

                ends.Add(run.ExitCode + ":" + string.Join(',', values));
            }

            return string.Join(' ', ends.Distinct());
        }

        await Assert.That(await together("register", "--", @"C:\Apps\Demo\demo-mcp.exe")).IsEqualTo("0:added,added,added");
        await Assert.That(await together("status", "--", @"C:\Apps\Demo\demo-mcp.exe")).IsEqualTo("0:ours-stale,ours-stale,ours-stale");
        await Assert.That(await together("unregister", "--owned-root", @"C:\Apps\Demo")).IsEqualTo("0:removed,removed,removed");
        await Assert.That(await together("status")).IsEqualTo("0:absent,absent,absent");
    }

    [Test]
    public async Task ANonAsciiPathSurvivesEveryHop()
    {
        using var scratch = Scratch.Create("utf8");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "D" + "\u00EB" + "mo");
        var server = Scratch.Write(Path.Combine(root, "d" + "\u00EB" + "mo-mcp.exe"));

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

    [Test]
    public async Task ACallThatNamesNoHarnessGivesEachWhatItHas()
    {
        using var scratch = Scratch.Create("nonamed");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Scratch.Write(scratch.In("demo-mcp.exe"));

        async Task<string> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);

            using var document = Tool.Document(done);

            return ResultText.PerHarness(document);
        }

        await Assert.That(await run(["register", "--name", "demo", "--startup-timeout", "60", "--tool-timeout", "600", .. fakes.Arguments, "--", server])).IsEqualTo(
            "Claude Code: added ours approve, settings-not-set\nCodex: added ours approve 60 600\nDeepSeek Harness: added ours approve 60 600");

        const string Removed = "Claude Code: removed absent -\nCodex: removed absent -\nDeepSeek Harness: removed absent -";

        await Assert.That(await run(["unregister", "--name", "demo", "--dry-run", .. fakes.Arguments, "--", server])).IsEqualTo(Removed);
        await Assert.That(await run(["status", "--name", "demo", .. fakes.Arguments, "--", server])).IsEqualTo(
            "Claude Code: ours approve\nCodex: ours approve 60 600\nDeepSeek Harness: ours approve 60 600");
        await Assert.That(await run(["unregister", "--name", "demo", .. fakes.Arguments, "--", server])).IsEqualTo(Removed);
    }

    /// <summary>The calls that docs/installers.md gives a program with a switch for each harness.</summary>
    [Test]
    public async Task AProgramLeavesOutTheHarnessAPersonSwitchedOff()
    {
        using var scratch = Scratch.Create("switchedoff");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var server = Scratch.Write(scratch.In("demo-mcp.exe"));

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

        foreach (var limit in new[] { "startupTimeout", "toolTimeout" })
        {
            await Assert.That(definitions.GetProperty("settings").GetProperty("oneOf")[1].GetProperty("properties").GetProperty(limit).GetProperty("type").EnumerateArray().Select(type => type.GetString()!)).IsEquivalentTo(["number", "null"]);
        }

        string[][] runs =
        [
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"],
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--dry-run", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ["register", "--name", "demo", "--except-harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"],
            ["status", "--name", "demo", .. fakes.Arguments],
            ["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ["status", "--name", "bad name", .. fakes.Arguments],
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

    /// <summary>The document with placeholders for the scratch folder and the version, as in the files in Golden.</summary>
    private static string Normalize(string output, string scratch)
    {
        var options = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var node = JsonNode.Parse(output)!;

        node["version"] = "<version>";

        return node.ToJsonString(options)
            .Replace(JsonSerializer.Serialize(scratch, options)[1..^1], "<scratch>", StringComparison.OrdinalIgnoreCase)
            .ReplaceLineEndings("\n") + "\n";
    }

    private static string Keys(JsonElement element) =>
        string.Join(' ', element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

    private static string Required(JsonElement schema) =>
        string.Join(' ', schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()!).Order(StringComparer.Ordinal));

    private static List<string> Words(JsonElement property) =>
        [.. property.GetProperty("enum").EnumerateArray().Select(word => word.GetString()!)];
}
