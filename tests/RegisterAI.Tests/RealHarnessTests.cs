// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The published executable against this machine's real harnesses, each pointed at scratch
/// configuration, and Claude Code and Codex copied into scratch. What these tests hold is
/// what the fake cannot: that the real harnesses still store what they are handed, still
/// answer the way the fake answers, and still read and write where this tool looks.
/// </summary>
internal sealed class RealHarnessTests
{
    /// <summary>
    /// The real harnesses answer the commands the fake models with the same exit codes and
    /// the same key words.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealHarnessesSpeakTheDialectTheFakeModels()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("dialect");
        var fake = FakeHarnesses.Install(scratch);

        var spokenByReal = await HeardAsync("real", real);
        var spokenByFake = await HeardAsync("fake", fake);

        await Assert.That(spokenByReal).IsEqualTo("0 | 1 already-exists | 0 | 1 none-user | 0 | 0 | 0 demo stdio C:\\Apps\\Demo\\demo-mcp.exe --stdio DEMO_HOME | 0 | 0");
        await Assert.That(spokenByFake).IsEqualTo(spokenByReal);
    }

    /// <summary>
    /// The real Codex takes the three settings through app-server and prints them in get
    /// the way the fake models it, and an add of the same name drops them.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("settings-real");
        using var fakeScratch = Scratch.Create("settings-fake");
        var fake = FakeHarnesses.Install(fakeScratch);

        var spokenByReal = await CodexDialect.SettingsHeardAsync(real.Codex, scratch);
        var spokenByFake = await CodexDialect.SettingsHeardAsync(fake.Codex, fakeScratch);

        await Assert.That(spokenByReal).IsEqualTo(CodexDialect.Expected);
        await Assert.That(spokenByFake).IsEqualTo(spokenByReal);
    }

    /// <summary>
    /// The published executable sets, changes, keeps across a rewrite and clears the three
    /// settings on the real Codex in scratch homes, and starts no app-server when they
    /// already read as asked. No app-server it starts begins the plugin sync, whose git would run on
    /// after the app-server with the app-server's output in hand.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("settings-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] register(params string[] options) =>
            ["register", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex, .. options, "--", server];

        async Task<(string Action, string Codex, string Ran)> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            using var document = Tool.Document(done);
            var result = document.RootElement.GetProperty("results")[0];

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);
            await Assert.That(ResultText.Advice(result, "settings-not-set")).IsNull().Because(done.Output);

            // A status result has no action and no record of what ran.
            return (
                result.TryGetProperty("action", out var action) ? action.GetString()! : "status",
                ResultText.Settings(result.TryGetProperty("after", out var after) ? after : result),
                result.TryGetProperty("ran", out _) ? ResultText.Ran(result) : "-");
        }

        await Assert.That(await run(register("--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700")))
            .IsEqualTo(("added", "approve 60 700", "list add list get app-server get"));
        await Assert.That(await run(register("--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700")))
            .IsEqualTo(("none", "approve 60 700", "list get"));
        await Assert.That(await run(register("--tool-approval", "prompt")))
            .IsEqualTo(("updated", "prompt 60 700", "list get app-server get"));
        await Assert.That(await run(register("--replace")))
            .IsEqualTo(("replaced", "prompt 60 700", "list get app-server list get"));
        await Assert.That(await run(register("--startup-timeout", "unset", "--tool-timeout", "unset")))
            .IsEqualTo(("updated", "prompt - -", "list get app-server get"));
        await Assert.That(await run(["status", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex, "--", server]))
            .IsEqualTo(("status", "prompt - -", "-"));
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();
    }

    /// <summary>
    /// A rewrite of the caller's own entry on the real Codex, through the published
    /// executable in a scratch home: the app-server writes the command, the
    /// arguments and the variables in place, so a person's comment, <c>enabled = false</c>,
    /// the disabled tools and a rule for one tool stay in the file, the arguments and the
    /// variables are as asked, and a variable of the old entry is gone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ThePublishedRegisterRewritesTheRealCodexEntryInPlace()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("inplace-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] register(params string[] options) =>
            ["register", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex, .. options];

        var added = await Tool.RunAsync(sandbox, register("--env", "OLD=1", "--", server));

        await Assert.That(added.ExitCode).IsEqualTo(0).Because(added.Output);

        var config = Path.Combine(sandbox["CODEX_HOME"]!, "config.toml");
        var text = (await File.ReadAllTextAsync(config)).ReplaceLineEndings("\n");
        const string Header = "[mcp_servers.demo]\n";
        const string Note = "# the person's own note about demo\n";

        await Assert.That(text).Contains(Header);

        text = Note + text.Replace(Header, Header + "enabled = false\ndisabled_tools = [\"x\"]\n", StringComparison.Ordinal) + "\n[mcp_servers.demo.tools.send]\napproval_mode = \"prompt\"\n";
        await File.WriteAllTextAsync(config, text);

        var rewritten = await Tool.RunAsync(sandbox, register("--replace", "--env", "NEW=2", "--", server, "--stdio"));

        using var document = Tool.Document(rewritten);
        var result = document.RootElement.GetProperty("results")[0];
        var after = (await File.ReadAllTextAsync(config)).ReplaceLineEndings("\n");

        await Assert.That(rewritten.ExitCode).IsEqualTo(0).Because(rewritten.Output);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("replaced");
        await Assert.That(ResultText.Ran(result)).IsEqualTo("list get app-server list get");
        await Assert.That(ResultText.Advice(result, "settings-not-set")).IsNull().Because(rewritten.Output);
        await Assert.That(string.Join(' ', result.GetProperty("after").GetProperty("args").EnumerateArray().Select(argument => argument.GetString()))).IsEqualTo("--stdio");
        await Assert.That(string.Join(' ', result.GetProperty("after").GetProperty("env").EnumerateArray().Select(name => name.GetString()))).IsEqualTo("NEW");
        await Assert.That(after).StartsWith(Note);
        await Assert.That(after).Contains("enabled = false\n");
        await Assert.That(after).Contains("disabled_tools = [\"x\"]\n");
        await Assert.That(after).Contains("[mcp_servers.demo.tools.send]\napproval_mode = \"prompt\"\n");
        await Assert.That(after.Contains("OLD", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>
    /// The approval on the real Codex, through the published executable in scratch homes:
    /// written by default where the entry has none, left where it has a word, written over
    /// one when asked, taken away by the general unset only where it is approve and kept
    /// across a rewrite where it is not, the option for Codex alone deciding when both are
    /// given, and a call for Claude Code writing the rule into the user's settings.json,
    /// which the real Claude Code keeps when it next writes that file itself.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ThePublishedRegisterApprovesByDefaultOnTheRealCodex()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("approve-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] codex(params string[] options) =>
            ["register", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex, .. options, "--", server];

        // The action, the settings, the one word and what ran.
        async Task<string> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            using var document = Tool.Document(done);
            var result = document.RootElement.GetProperty("results")[0];
            var after = result.GetProperty("after");

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);
            await Assert.That(ResultText.Advice(result, "settings-not-set")).IsNull().Because(done.Output);

            return string.Join(" | ", result.GetProperty("action").GetString(), ResultText.Settings(after), after.GetProperty("toolApproval").GetString() ?? "null", ResultText.Ran(result));
        }

        await Assert.That(await run(codex())).IsEqualTo("added | approve - - | approve | list add list get app-server get");
        await Assert.That(await run(codex())).IsEqualTo("none | approve - - | approve | list get");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("updated | - - - | none | list get app-server get");
        await Assert.That(await run(codex("--tool-approval", "prompt"))).IsEqualTo("updated | prompt - - | prompt | list get app-server get");
        await Assert.That(await run(codex())).IsEqualTo("none | prompt - - | prompt | list get");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("none | prompt - - | prompt | list get");
        await Assert.That(await run(codex("--replace", "--tool-approval", "unset"))).IsEqualTo("replaced | prompt - - | prompt | list get app-server list get");
        await Assert.That(await run(codex("--tool-approval", "approve"))).IsEqualTo("updated | approve - - | approve | list get app-server get");
        await Assert.That(await run(codex("--tool-approval", "writes"))).IsEqualTo("updated | writes - - | writes | list get app-server get");
        await Assert.That(await run(["unregister", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex])).IsEqualTo("removed | null | null | list remove list");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("added | - - - | none | list add list get");
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();

        RealHarnesses.SeedClaude(sandbox);

        var name = RealHarnesses.ServerName(scratch);
        var claude = await Tool.RunAsync(sandbox, ["register", "--name", name, "--harness", "claude-code", "--owned-root", root, "--harness-exe", "claude-code=" + real.Claude, "--tool-approval", "approve", "--", server]);

        using (var document = Tool.Document(claude))
        {
            var result = document.RootElement.GetProperty("results")[0];

            await Assert.That(claude.ExitCode).IsEqualTo(0).Because(claude.Output);
            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
            await Assert.That(result.GetProperty("after").GetProperty("toolApproval").GetString()).IsEqualTo("approve");
            await Assert.That(string.Join(' ', result.GetProperty("advice").EnumerateArray().Select(advice => advice.GetProperty("code").GetString()))).IsEqualTo("restart-session");
        }

        // The real Claude Code writes the file as well while it adds the entry, moving its own
        // settings into it, so what is held is the rule beside whatever that put there.
        var settings = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, "settings.json");
        var written = await File.ReadAllTextAsync(settings);

        using (var document = JsonDocument.Parse(written))
        {
            await Assert.That(string.Join(' ', document.RootElement.GetProperty("permissions").GetProperty("allow").EnumerateArray().Select(rule => rule.GetString()))).IsEqualTo("mcp__" + name + "__*").Because(written);
        }

        // Claude Code writes the file itself next, with a local plugin marketplace, which
        // asks nothing of the network, and keeps the rule.
        var market = Directory.CreateDirectory(scratch.In("market", ".claude-plugin")).Parent!.FullName;
        await File.WriteAllTextAsync(Path.Combine(market, ".claude-plugin", "marketplace.json"), "{\"name\":\"localmarket\",\"owner\":{\"name\":\"Demo\"},\"plugins\":[]}");
        var marketplace = await Child.RunAsync(real.Claude, ["plugin", "marketplace", "add", market], TimeSpan.FromSeconds(60), scratch.Folder, sandbox);
        var rewritten = await File.ReadAllTextAsync(settings);

        await Assert.That(marketplace.ExitCode).IsEqualTo(0).Because(marketplace.Output + marketplace.Error);
        await Assert.That(rewritten).Contains("extraKnownMarketplaces");
        await Assert.That(rewritten).Contains("\"mcp__" + name + "__*\"");

        var status = await Tool.RunAsync(sandbox, ["status", "--name", name, "--harness", "claude-code", "--owned-root", root, "--harness-exe", "claude-code=" + real.Claude, "--", server]);

        using (var document = Tool.Document(status))
        {
            await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("toolApproval").GetString()).IsEqualTo("approve").Because(status.Output);
        }

        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// What one pair of harnesses answers to the commands the fake models, as one line: the
    /// exit code of each, and the words that mark the outcome where the outcome has words.
    /// </summary>
    private static async Task<string> HeardAsync(string who, FakeHarnesses harnesses)
    {
        using var scratch = Scratch.Create("dialect-" + who);
        var sandbox = Tool.Sandbox(scratch);

        RealHarnesses.SeedClaude(sandbox);

        async Task<string> say(string harness, string directory, params string[] arguments)
        {
            var run = await Child.RunAsync(harness, arguments, TimeSpan.FromSeconds(60), directory, sandbox);

            return run.ExitCode + " " + (run.Output + run.Error).Trim();
        }

        string[] spoken =
        [
            await say(harnesses.Claude, scratch.Folder, "mcp", "add", "demo", "--scope", "user", "--env", "DEMO_HOME=x", "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"),
            await say(harnesses.Claude, scratch.Folder, "mcp", "add", "demo", "--scope", "user", "--", @"C:\Apps\Demo\demo-mcp.exe"),
            await say(harnesses.Claude, scratch.Folder, "mcp", "remove", "demo", "--scope", "user"),
            await say(harnesses.Claude, scratch.Folder, "mcp", "remove", "demo", "--scope", "user"),
            await say(harnesses.Codex, scratch.Folder, "mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe"),
            await say(harnesses.Codex, scratch.Folder, "mcp", "add", "demo", "--env", "DEMO_HOME=x", "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"),
            await say(harnesses.Codex, scratch.Folder, "mcp", "list", "--json"),
            await say(harnesses.Codex, scratch.Folder, "mcp", "remove", "demo"),
            await say(harnesses.Codex, scratch.Folder, "mcp", "remove", "demo"),
        ];

        return string.Join(
            " | ",
            spoken[0][..1],
            spoken[1][..1] + (spoken[1].Contains("already exists in user config", StringComparison.Ordinal) ? " already-exists" : " ?"),
            spoken[2][..1],
            spoken[3][..1] + (spoken[3].Contains("No MCP server named \"demo\" in user scope", StringComparison.Ordinal) ? " none-user" : " ?"),
            spoken[4][..1],
            spoken[5][..1],
            spoken[6][..1] + " " + ListShape(spoken[6][2..]),
            spoken[7][..1],
            spoken[8][..1]);
    }

    /// <summary>
    /// Register, status, a repeat and unregister through the real harnesses, with an
    /// argument and an environment variable that must arrive and read back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealHarnessesRegisterReadBackAndRemove()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("real-user");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");

        RealHarnesses.SeedClaude(sandbox);
        await File.WriteAllTextAsync(server, "a server");

        var name = RealHarnesses.ServerName(scratch);
        string[] register = ["register", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, "--env", "DEMO_HOME=secret-value", .. real.Arguments, "--", server, "--stdio"];

        var added = await RunAsync(sandbox, register);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "state")).IsEqualTo("ours ours");
        await Assert.That(added.Output).DoesNotContain("secret-value");

        var status = await RunAsync(sandbox, ["status", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments, "--", server, "--stdio"]);

        await Assert.That(Words(status, "state")).IsEqualTo("ours ours");

        var again = await RunAsync(sandbox, register);

        await Assert.That(Words(again, "action")).IsEqualTo("none none");
        await Assert.That(again.Output).DoesNotContain("entry-differs");

        var other = await RunAsync(sandbox, [.. register.Select(argument => argument is "DEMO_HOME=secret-value" ? "DEMO_HOME=another-secret" : argument)]);

        // Both harnesses show a variable's value, so another one is told apart, by name.
        await Assert.That(other.Output.Split("variables with another value: DEMO_HOME.").Length).IsEqualTo(3);
        await Assert.That(other.Output).DoesNotContain("another-secret").And.DoesNotContain("secret-value");

        var removed = await RunAsync(sandbox, ["unregister", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments]);

        await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");
        await Assert.That(Words(removed, "after", "state")).IsEqualTo("absent absent");
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// The call every program should make, which names no harness: one register, one repeat, one
    /// status and one unregister, each through the three real harnesses, with the time limits
    /// set where the harness has them.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task OneCallThatNamesNoHarnessDoesTheThreeRealOnes()
    {
        var real = await RealHarnesses.RequireAsync();
        var deepSeek = RealHarnesses.Installed(Bench.DeepSeek);

        using var scratch = Scratch.Create("real-all");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        var name = RealHarnesses.ServerName(scratch);

        RealHarnesses.SeedClaude(sandbox);
        await File.WriteAllTextAsync(server, "a server");

        async Task<string> run(string verb, params string[] options)
        {
            var done = await RunAsync(sandbox, [verb, "--name", name, "--owned-root", root, .. real.Arguments, "--harness-exe", "deepseek-harness=" + deepSeek, .. options, "--", server]);

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);

            using var document = Tool.Document(done);

            return ResultText.PerHarness(document);
        }

        string[] limits = ["--startup-timeout", "60", "--tool-timeout", "600"];

        await Assert.That(await run("register", limits)).IsEqualTo("Claude Code: added ours approve, settings-not-set\nCodex: added ours approve 60 600\nDeepSeek Harness: added ours approve 60 600");
        await Assert.That(await run("register", limits)).IsEqualTo("Claude Code: none ours approve, settings-not-set\nCodex: none ours approve 60 600\nDeepSeek Harness: none ours approve 60 600");
        await Assert.That(await run("status")).IsEqualTo("Claude Code: ours approve\nCodex: ours approve 60 600\nDeepSeek Harness: ours approve 60 600");
        await Assert.That(await run("register", "--except-harness", "codex", "--replace")).IsEqualTo("Claude Code: replaced ours approve\nCodex: excepted ours approve 60 600\nDeepSeek Harness: replaced ours approve 60 600");
        await Assert.That(await run("unregister")).IsEqualTo("Claude Code: removed absent -\nCodex: removed absent -\nDeepSeek Harness: removed absent -");
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// A variable in a command is stored as written by both harnesses: the read-back
    /// compares the stored command with the one given, character for character.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AVariableIsStoredVerbatim()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("verbatim");
        var sandbox = Tool.Sandbox(scratch);
        const string Spelled = "${LOCALAPPDATA}/RegisterAI-Tests/demo-mcp.exe";
        var name = RealHarnesses.ServerName(scratch);

        RealHarnesses.SeedClaude(sandbox);

        var added = await RunAsync(sandbox, ["register", "--name", name, "--harness", "claude-code", "--harness", "codex", .. real.Arguments, "--", Spelled]);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "command")).IsEqualTo(Spelled + " " + Spelled);

        var removed = await RunAsync(sandbox, ["unregister", "--name", name, "--harness", "claude-code", "--harness", "codex", .. real.Arguments, "--", Spelled]);

        await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");

        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// The check that ends the tests above finds the test's folder as each harness spells a
    /// path in its file, and names the file without showing what else is in it.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCheckOnTheRealFilesFindsTheFolderInBothSpellingsAndNamesOnlyTheFile()
    {
        using var scratch = Scratch.Create("real-files");
        var server = scratch.In("apps", "demo-mcp.exe");
        var claude = scratch.In(".claude.json");
        var codex = scratch.In("config.toml");
        var other = scratch.In("other.json");

        await File.WriteAllTextAsync(claude, "{\"mcpServers\":{\"demo\":{\"command\":\"" + server.Replace("\\", "\\\\", StringComparison.Ordinal) + "\",\"env\":{\"DEMO_KEY\":\"secret-value\"}}}}");
        await File.WriteAllTextAsync(codex, "[mcp_servers.demo]\ncommand = '" + server + "'\n");
        await File.WriteAllTextAsync(other, "{\"mcpServers\":{\"demo\":{\"env\":{\"DEMO_KEY\":\"secret-value\"}}}}");

        await Assert.That(await RealHarnesses.FilesHoldingAsync(scratch, claude, codex, other, scratch.In("absent.json"))).IsEqualTo(".claude.json config.toml");
        await Assert.That(await RealHarnesses.FilesHoldingAsync(scratch, other)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// The check reads every file of the person's that a test could leave a mark in: Claude
    /// Code's user file and its settings.json, in the profile and in the folder
    /// CLAUDE_CONFIG_DIR names, and Codex's configuration, in the profile and in the folder
    /// CODEX_HOME names. Here they are copies in scratch, each holding a planted mark: the
    /// rule register writes for a server named after the test's folder, or a path into it.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCheckReadsClaudeCodesSettingsBesideTheConfigurationOfEveryHarness()
    {
        using var scratch = Scratch.Create("real-list");
        var rule = "{\"permissions\":{\"allow\":[\"mcp__" + Path.GetFileName(scratch.Folder) + "__*\"]}}";
        var profile = Directory.CreateDirectory(scratch.In("profile", ".claude")).Parent!.FullName;
        var config = Directory.CreateDirectory(scratch.In("config")).FullName;
        var codex = Directory.CreateDirectory(scratch.In("codex")).FullName;
        var deepSeek = Directory.CreateDirectory(scratch.In("dsh")).FullName;

        await File.WriteAllTextAsync(Path.Combine(profile, ".claude", "settings.json"), rule);

        await Assert.That(await RealHarnesses.FilesHoldingAsync(scratch, RealHarnesses.RealFiles(profile, null, null, null))).IsEqualTo("settings.json");

        File.Delete(Path.Combine(profile, ".claude", "settings.json"));
        await File.WriteAllTextAsync(Path.Combine(config, ".claude.json"), rule);
        await File.WriteAllTextAsync(Path.Combine(config, "settings.json"), rule);
        await File.WriteAllTextAsync(Path.Combine(codex, "config.toml"), "[mcp_servers.demo]\ncommand = '" + scratch.In("demo-mcp.exe") + "'\n");
        await File.WriteAllTextAsync(Path.Combine(deepSeek, "cordis.patch.yml"), "- insert:\n    - config:\n        command: '" + scratch.In("demo-mcp.exe") + "'\n");

        await Assert.That(await RealHarnesses.FilesHoldingAsync(scratch, RealHarnesses.RealFiles(profile, config, codex, deepSeek))).IsEqualTo(".claude.json settings.json config.toml cordis.patch.yml");
        await Assert.That(RealHarnesses.RealFiles(profile, Path.Combine(profile, ".claude"), Path.Combine(profile, ".codex"), Path.Combine(profile, ".dsh")).Length).IsEqualTo(5);
    }

    /// <summary>A server path with a non-ASCII letter is stored and read back unchanged by both real harnesses.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANonAsciiPathSurvivesTheRealHarnesses()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("real-utf8");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "D" + "\u00EB" + "mo")).FullName;
        var server = Path.Combine(root, "d" + "\u00EB" + "mo-mcp.exe");

        RealHarnesses.SeedClaude(sandbox);
        await File.WriteAllTextAsync(server, "a server");

        var added = await RunAsync(sandbox, ["register", "--name", RealHarnesses.ServerName(scratch), "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments, "--", server]);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "command")).IsEqualTo(server + " " + server);
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// Claude Code keeps its user configuration in .config.json when that file exists in
    /// its configuration folder, and the tool reads it there.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ClaudeCodeKeepsItsUserEntriesInConfigJsonWhenThatFileExists()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("configjson");
        var sandbox = Tool.Sandbox(scratch);
        var preferred = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".config.json");

        RealHarnesses.SeedClaude(sandbox);
        await File.WriteAllTextAsync(preferred, "{\"hasCompletedOnboarding\":true,\"autoUpdates\":false}");

        var added = await RunAsync(sandbox, ["register", "--name", RealHarnesses.ServerName(scratch), "--harness", "claude-code", .. real.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        using var document = Tool.Document(added);

        await Assert.That(Words(added, "action")).IsEqualTo("added");
        await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("config").GetString()).IsEqualTo(preferred);
        await Assert.That(await File.ReadAllTextAsync(preferred)).Contains("demo-mcp.exe");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"))).DoesNotContain("demo-mcp.exe");
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// Register, status, a repeat, another time limit and unregister through the real DeepSeek
    /// Harness, in scratch homes: a server a person registered by hand is read as somebody
    /// else's, its rows and comment stay, and no folder of a call is left behind.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealDeepSeekHarnessTakesOneLineBesideAPersonsOwn()
    {
        const string Theirs = "# mine\n- insert:\n    - id: by-hand\n      name: '@deepseek-ai/dsh-mcp-client' # why\n      config:\n        serverName: other\n        transport: stdio\n        command: D:\\Other\\other.exe\n        env:\n          TOKEN: secret-value\n";
        var program = RealHarnesses.Installed(Bench.DeepSeek);

        using var scratch = Scratch.Create("deepseek-real");
        var sandbox = Tool.Sandbox(scratch);
        var file = Path.Combine(sandbox["DSH_HOME"]!, "cordis.patch.yml");
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo caf\u00e9")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        string[] awkward = ["--stdio", "a b", "100% \"x\"", "it's: \\\\srv\\", "", "- x", "true", new('l', 200)];

        await File.WriteAllTextAsync(server, "a server");
        await File.WriteAllTextAsync(file, Theirs);

        async Task<string> run(string verb, string name, params string[] options)
        {
            var done = await Tool.RunAsync(sandbox, [verb, "--name", name, "--harness", "deepseek-harness", "--owned-root", root, "--harness-exe", "deepseek-harness=" + program, .. options, .. verb is "register" ? ["--", server, .. awkward] : Array.Empty<string>()]);

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);
            await Assert.That(done.Output).DoesNotContain("secret-value");

            using var document = Tool.Document(done);
            var result = document.RootElement.GetProperty("results")[0];
            var entry = result.TryGetProperty("after", out var after) ? after : result;
            var isAsked = entry.GetProperty("command").GetString() == server && entry.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()).SequenceEqual(awkward);

            return string.Join(' ', result.TryGetProperty("action", out var action) ? action.GetString() : verb, entry.GetProperty("state").GetString(), ResultText.Settings(entry), isAsked ? "as asked" : entry.GetProperty("command").GetString() ?? "-");
        }

        await Assert.That(await run("status", "demo")).IsEqualTo("status absent null -");
        await Assert.That(await run("register", "demo", "--env", "TOKEN=secret-value", "--startup-timeout", "60", "--tool-timeout", "600")).IsEqualTo("added ours approve 60 600 as asked");
        await Assert.That(await run("status", "demo")).IsEqualTo("status ours approve 60 600 as asked");
        await Assert.That(await run("register", "demo", "--env", "TOKEN=secret-value")).IsEqualTo("none ours approve 60 600 as asked");
        await Assert.That(await run("register", "demo", "--env", "TOKEN=secret-value", "--startup-timeout", "unset", "--tool-timeout", "700")).IsEqualTo("updated ours approve - 700 as asked");
        await Assert.That(await run("status", "other")).IsEqualTo(@"status foreign null D:\Other\other.exe");
        await Assert.That(await File.ReadAllTextAsync(file)).StartsWith(Theirs + "- {\"insert\":");
        await Assert.That(await run("unregister", "demo")).IsEqualTo("removed absent null -");
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(Theirs);
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
        await Assert.That(string.Join(' ', Directory.EnumerateFileSystemEntries(sandbox["DSH_HOME"]!).Select(Path.GetFileName))).IsEqualTo("cordis.patch.yml");
        await Assert.That(Directory.EnumerateFileSystemEntries(sandbox["TEMP"]!, "registerai-*")).IsEmpty();
    }

    /// <summary>The real DeepSeek Harness prints the rows of a person's files as the fake does, and refuses a file with a line of the same form.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealDeepSeekHarnessPrintsWhatTheFakePrints()
    {
        var program = RealHarnesses.Installed(Bench.DeepSeek);

        using var scratch = Scratch.Create("deepseek-dialect");
        var fake = FakeHarnesses.Install(scratch).Programs[Bench.DeepSeek];
        var file = scratch.In("cordis.patch.yml");

        async Task<string> heard(string harness, string text)
        {
            var start = Bench.DeepSeek.Launch(harness, Machine.Real());
            var environment = Tool.Sandbox(scratch);

            foreach (var (name, value) in start.Variables)
            {
                environment[name] = value;
            }

            await File.WriteAllTextAsync(file, text);

            var run = await Child.RunAsync(start.Executable, [.. start.Leading, "--profile", "web", "--patch", file, "--dump-config"], Tool.Budget, scratch.Folder, environment);
            var said = run.Output + run.Error.ReplaceLineEndings("\n");
            var from = said.IndexOf(run.ExitCode is 0 ? "# == " + file : "at line ", StringComparison.Ordinal);

            await Assert.That(from).IsGreaterThan(-1).Because(said);

            return $"{run.ExitCode} {(run.ExitCode is 0 ? said[from..] : said[from..].Split(':')[0])}";
        }

        const string Row = """
            - {"insert":[{"id":"mcp-server-demo","name":"@deepseek-ai/dsh-mcp-client","config":{"serverName":"demo","transport":"stdio","command":"C:\\Apps\\Demo\\demo.exe","args":["--stdio","","- x","true","it's","a: b"],"env":{"DEMO_HOME":"1"},"toolCallTimeoutMs":600000}}]}

            """;

        foreach (var text in new[] { Row, "- insert:\n    - id: by-hand\n      config:\n        serverName: demo\n        env: {}\n" + Row, Row + "next: 1\n" })
        {
            await Assert.That(await heard(program, text)).IsEqualTo(await heard(fake, text));
        }
    }

    private static Task<ChildResult> RunAsync(IReadOnlyDictionary<string, string?> sandbox, string[] arguments) =>
        Tool.RunAsync(sandbox, arguments);

    /// <summary>One property of every result, joined: "added added".</summary>
    private static string Words(ChildResult run, params string[] path)
    {
        using var document = Tool.Document(run);

        return string.Join(' ', document.RootElement.GetProperty("results").EnumerateArray().Select(result =>
        {
            var value = path.Aggregate(result, (current, step) => current.GetProperty(step));

            return value.GetString();
        }));
    }

    /// <summary>The parts of a Codex list answer the tool reads: name, transport type, command, args, env names.</summary>
    private static string ListShape(string json)
    {
        using var document = JsonDocument.Parse(json);
        var server = document.RootElement.EnumerateArray().Single();
        var transport = server.GetProperty("transport");

        return string.Join(
            ' ',
            [
                server.GetProperty("name").GetString()!,
                transport.GetProperty("type").GetString()!,
                transport.GetProperty("command").GetString()!,
                .. transport.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()!),
                .. transport.GetProperty("env").EnumerateObject().Select(variable => variable.Name),
            ]);
    }
}
