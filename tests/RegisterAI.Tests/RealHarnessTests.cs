// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The published executable with this PC's real harnesses, in scratch folders. It shows that they still store, answer and read as the fake does.</summary>
internal sealed class RealHarnessTests
{
    [Test]
    public async Task TheRealHarnessesAnswerAsTheFakesDo()
    {
        var real = await RealHarnesses.RequireAsync();

        using var entries = Scratch.Create("dialect");
        using var settings = Scratch.Create("settings-real");

        await Assert.That(await EntryDialect.HeardAsync(real, entries)).IsEqualTo(EntryDialect.Expected);
        await Assert.That(await CodexDialect.SettingsHeardAsync(real.Codex, settings)).IsEqualTo(CodexDialect.Expected);
    }

    [Test]
    public async Task ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex()
    {
        var real = await RealHarnesses.RequireAsync(Bench.Codex);

        using var scratch = Scratch.Create("settings-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));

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
        // Codex's plugin sync makes this folder, and RegisterAI starts the app-server without it.
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task ThePublishedRegisterRewritesTheRealCodexEntryInPlace()
    {
        var real = await RealHarnesses.RequireAsync(Bench.Codex);

        using var scratch = Scratch.Create("inplace-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));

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
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>For Claude Code the approval is a rule in settings.json, which is still there after Claude Code writes that file itself.</summary>
    [Test]
    public async Task TheDefaultApprovalHoldsInCodexAndClaudeCodeKeepsItsRule()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("approve-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));

        string[] codex(params string[] options) =>
            ["register", "--name", "demo", "--harness", "codex", "--owned-root", root, "--harness-exe", "codex=" + real.Codex, .. options, "--", server];

        // The action, the settings, the approval and what ran.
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

        // Claude Code writes the file as well while it adds the entry, so only the rule is compared.
        var settings = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, "settings.json");
        var written = await File.ReadAllTextAsync(settings);

        using (var document = JsonDocument.Parse(written))
        {
            await Assert.That(string.Join(' ', document.RootElement.GetProperty("permissions").GetProperty("allow").EnumerateArray().Select(rule => rule.GetString()))).IsEqualTo("mcp__" + name + "__*").Because(written);
        }

        // Adding a local plugin marketplace makes Claude Code write the file itself, without the network.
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

    [Test]
    public async Task TheRealHarnessesRegisterReadBackAndRemove()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("real-user");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));

        RealHarnesses.SeedClaude(sandbox);

        var name = RealHarnesses.ServerName(scratch);
        string[] register = ["register", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, "--env", "DEMO_HOME=secret-value", .. real.Arguments, "--", server, "--stdio"];

        var added = await Tool.RunAsync(sandbox, register);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "state")).IsEqualTo("ours ours");
        await Assert.That(added.Output).DoesNotContain("secret-value");

        var status = await Tool.RunAsync(sandbox, ["status", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments, "--", server, "--stdio"]);

        await Assert.That(Words(status, "state")).IsEqualTo("ours ours");

        var again = await Tool.RunAsync(sandbox, register);

        await Assert.That(Words(again, "action")).IsEqualTo("none none");
        await Assert.That(again.Output).DoesNotContain("entry-differs");

        var other = await Tool.RunAsync(sandbox, [.. register.Select(argument => argument is "DEMO_HOME=secret-value" ? "DEMO_HOME=another-secret" : argument)]);

        // Both harnesses show a variable's value, so each of the two results names the variable that differs.
        await Assert.That(other.Output.Split("variables with another value: DEMO_HOME.").Length).IsEqualTo(3);
        await Assert.That(other.Output).DoesNotContain("another-secret").And.DoesNotContain("secret-value");

        var removed = await Tool.RunAsync(sandbox, ["unregister", "--name", name, "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments]);

        await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");
        await Assert.That(Words(removed, "after", "state")).IsEqualTo("absent absent");
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task OneCallThatNamesNoHarnessDoesTheThreeRealOnes()
    {
        var real = await RealHarnesses.RequireAsync();
        var deepSeek = RealHarnesses.Installed(Bench.DeepSeek);

        using var scratch = Scratch.Create("real-all");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "Demo");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));
        var name = RealHarnesses.ServerName(scratch);

        RealHarnesses.SeedClaude(sandbox);

        async Task<string> run(string verb, params string[] options)
        {
            var done = await Tool.RunAsync(sandbox, [verb, "--name", name, "--owned-root", root, .. real.Arguments, "--harness-exe", "deepseek-harness=" + deepSeek, .. options, "--", server]);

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

    [Test]
    public async Task AVariableIsStoredVerbatim()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("verbatim");
        var sandbox = Tool.Sandbox(scratch);
        const string Spelled = "${LOCALAPPDATA}/RegisterAI-Tests/demo-mcp.exe";
        var name = RealHarnesses.ServerName(scratch);

        RealHarnesses.SeedClaude(sandbox);

        var added = await Tool.RunAsync(sandbox, ["register", "--name", name, "--harness", "claude-code", "--harness", "codex", .. real.Arguments, "--", Spelled]);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "command")).IsEqualTo(Spelled + " " + Spelled);

        var removed = await Tool.RunAsync(sandbox, ["unregister", "--name", name, "--harness", "claude-code", "--harness", "codex", .. real.Arguments, "--", Spelled]);

        await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");

        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>JSON doubles the backslashes of a path and config.toml does not, so the check looks for the name of the test's folder.</summary>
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

    /// <summary>The files are copies in scratch: those of the profile, and those in the folders that the harnesses' own variables name. One that is both counts once.</summary>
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
        await Assert.That(RealHarnesses.RealFiles(profile, Path.Combine(profile, ".claude"), Path.Combine(profile, ".codex"), Path.Combine(profile, ".dsh")).Length).IsEqualTo(6);
    }

    [Test]
    public async Task ANonAsciiPathSurvivesTheRealHarnesses()
    {
        var real = await RealHarnesses.RequireAsync();

        using var scratch = Scratch.Create("real-utf8");
        var sandbox = Tool.Sandbox(scratch);
        var root = scratch.In("apps", "D" + "\u00EB" + "mo");
        var server = Scratch.Write(Path.Combine(root, "d" + "\u00EB" + "mo-mcp.exe"));

        RealHarnesses.SeedClaude(sandbox);

        var added = await Tool.RunAsync(sandbox, ["register", "--name", RealHarnesses.ServerName(scratch), "--harness", "claude-code", "--harness", "codex", "--owned-root", root, .. real.Arguments, "--", server]);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "command")).IsEqualTo(server + " " + server);
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task ClaudeCodeKeepsItsUserEntriesInConfigJsonWhenThatFileExists()
    {
        var real = await RealHarnesses.RequireAsync(Bench.Claude);

        using var scratch = Scratch.Create("configjson");
        var sandbox = Tool.Sandbox(scratch);
        var preferred = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".config.json");

        RealHarnesses.SeedClaude(sandbox);
        await File.WriteAllTextAsync(preferred, "{\"hasCompletedOnboarding\":true,\"autoUpdates\":false}");

        var added = await Tool.RunAsync(sandbox, ["register", "--name", RealHarnesses.ServerName(scratch), "--harness", "claude-code", .. real.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        using var document = Tool.Document(added);

        await Assert.That(Words(added, "action")).IsEqualTo("added");
        await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("config").GetString()).IsEqualTo(preferred);
        await Assert.That(await File.ReadAllTextAsync(preferred)).Contains("demo-mcp.exe");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"))).DoesNotContain("demo-mcp.exe");
        await Assert.That(await RealHarnesses.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task TheRealDeepSeekHarnessTakesOneLineBesideAPersonsOwn()
    {
        const string Theirs = "# mine\n- insert:\n    - id: by-hand\n      name: '@deepseek-ai/dsh-mcp-client' # why\n      config:\n        serverName: other\n        transport: stdio\n        command: D:\\Other\\other.exe\n        env:\n          TOKEN: secret-value\n";
        var program = RealHarnesses.Installed(Bench.DeepSeek);

        using var scratch = Scratch.Create("deepseek-real");
        var sandbox = Tool.Sandbox(scratch);
        var file = Path.Combine(sandbox["DSH_HOME"]!, "cordis.patch.yml");
        var root = scratch.In("apps", "Demo caf\u00e9");
        var server = Scratch.Write(Path.Combine(root, "demo-mcp.exe"));
        string[] awkward = ["--stdio", "a b", "100% \"x\"", "it's: \\\\srv\\", "", "- x", "true", new('l', 200)];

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

    /// <summary>Neither takes the last of the texts, and both name the same place in it.</summary>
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

    /// <summary>One property of every result, as in "added added".</summary>
    private static string Words(ChildResult run, params string[] path)
    {
        using var document = Tool.Document(run);

        return string.Join(' ', document.RootElement.GetProperty("results").EnumerateArray().Select(result =>
        {
            var value = path.Aggregate(result, (current, step) => current.GetProperty(step));

            return value.GetString();
        }));
    }
}
