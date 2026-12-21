// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// The published executable against this machine's real Claude Code and Codex, each
/// copied into scratch and pointed at scratch configuration. What these tests hold is
/// what the fake cannot: that the real clients still store what they are handed, still
/// answer the way the fake answers, and still read and write where this tool looks.
/// </summary>
internal sealed class RealClientTests
{
    /// <summary>
    /// The real clients answer the commands the fake models with the same exit codes and
    /// the same key words.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealClientsSpeakTheDialectTheFakeModels()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("dialect");
        var fake = FakeClients.Install(scratch);

        var spokenByReal = await HeardAsync("real", real);
        var spokenByFake = await HeardAsync("fake", fake);

        await Assert.That(spokenByReal).IsEqualTo("0 | 1 already-exists | 0 | 1 none-user | 1 none-project | 0 | 0 | 0 demo stdio C:\\Apps\\Demo\\demo-mcp.exe --stdio DEMO_HOME | 0 | 0");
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
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("settings-real");
        using var fakeScratch = Scratch.Create("settings-fake");
        var fake = FakeClients.Install(fakeScratch);

        var spokenByReal = await CodexDialect.SettingsHeardAsync(real.Codex, scratch);
        var spokenByFake = await CodexDialect.SettingsHeardAsync(fake.Codex, fakeScratch);

        await Assert.That(spokenByReal).IsEqualTo(CodexDialect.Expected);
        await Assert.That(spokenByFake).IsEqualTo(spokenByReal);
    }

    /// <summary>
    /// The published executable sets, changes, keeps across a rewrite and clears the three
    /// settings on the real Codex in scratch homes, and starts no app-server when they
    /// already read as asked. No app-server it starts begins the plugin sync, whose git would run on
    /// after the app-server with the app-server's output in hand. At project scope it
    /// approves the tools and writes a setting through an app-server in a scratch home, a
    /// person's comment and key in the project's file stay, nothing but the configuration
    /// file is left in the project's .codex folder, and no scratch home is left in the
    /// temporary folder.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("settings-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        var project = Directory.CreateDirectory(scratch.In("repo")).FullName;
        await File.WriteAllTextAsync(server, "a server");

        string[] register(params string[] options) =>
            ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", root, "--client-exe", "codex=" + real.Codex, .. options, "--", server];

        async Task<(string Action, string Codex, string Ran)> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            using var document = Tool.Document(done);
            var result = document.RootElement.GetProperty("results")[0];

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);
            await Assert.That(ResultText.Advice(result, "codex-settings-not-set")).IsNull().Because(done.Output);

            // A status result has no action and no record of what ran.
            return (
                result.TryGetProperty("action", out var action) ? action.GetString()! : "status",
                ResultText.Codex(result.TryGetProperty("after", out var after) ? after : result),
                result.TryGetProperty("ran", out _) ? ResultText.Ran(result) : "-");
        }

        await Assert.That(await run(register("--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700")))
            .IsEqualTo(("added", "approve 60 700", "list add list get app-server get"));
        await Assert.That(await run(register("--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700")))
            .IsEqualTo(("none", "approve 60 700", "list get"));
        await Assert.That(await run(register("--codex-tool-approval", "prompt")))
            .IsEqualTo(("updated", "prompt 60 700", "list get app-server get"));
        await Assert.That(await run(register("--replace")))
            .IsEqualTo(("replaced", "prompt 60 700", "list get app-server list get"));
        await Assert.That(await run(register("--codex-startup-timeout", "unset", "--codex-tool-timeout", "unset")))
            .IsEqualTo(("updated", "prompt - -", "list get app-server get"));
        await Assert.That(await run(["status", "--name", "demo", "--client", "codex", "--owned-root", root, "--client-exe", "codex=" + real.Codex, "--", server]))
            .IsEqualTo(("status", "prompt - -", "-"));
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();

        string[] inProject(params string[] options) =>
            ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", project, "--owned-root", root, "--client-exe", "codex=" + real.Codex, .. options, "--", server];

        await Assert.That(await run(inProject()))
            .IsEqualTo(("added", "approve - -", "add list get app-server get"));

        var config = Path.Combine(project, ".codex", "config.toml");
        const string Own = "# the team's own note\nmodel_reasoning_effort = \"high\"\n";

        await File.WriteAllTextAsync(config, Own + await File.ReadAllTextAsync(config));

        await Assert.That(await run(inProject("--codex-tool-timeout", "600")))
            .IsEqualTo(("updated", "approve - 600", "list get app-server get"));
        await Assert.That((await File.ReadAllTextAsync(config)).StartsWith(Own, StringComparison.Ordinal)).IsTrue();
        await Assert.That(await run(inProject("--codex-tool-approval", "prompt")))
            .IsEqualTo(("updated", "prompt - 600", "list get app-server get"));
        await Assert.That(string.Join(' ', Directory.EnumerateFileSystemEntries(Path.Combine(project, ".codex"), "*", SearchOption.AllDirectories).Select(Path.GetFileName)))
            .IsEqualTo("config.toml");
        await Assert.That(Directory.EnumerateFileSystemEntries(sandbox["TEMP"]!, "registerai-codex-*")).IsEmpty();
    }

    /// <summary>
    /// A rewrite of the caller's own entry on the real Codex, through the published
    /// executable in scratch homes, at both scopes: the app-server writes the command, the
    /// arguments and the variables in place, so a person's comment, <c>enabled = false</c>,
    /// the disabled tools and a rule for one tool stay in the file, the arguments and the
    /// variables are as asked, and a variable of the old entry is gone.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("user")]
    [Arguments("project")]
    public async Task ThePublishedRegisterRewritesTheRealCodexEntryInPlace(string scope)
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("inplace-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        var project = Directory.CreateDirectory(scratch.In("repo")).FullName;
        await File.WriteAllTextAsync(server, "a server");

        string[] register(params string[] options) =>
            ["register", "--name", "demo", "--client", "codex", "--scope", scope, .. scope is "project" ? ["--project", project] : Array.Empty<string>(), "--owned-root", root, "--client-exe", "codex=" + real.Codex, .. options];

        var added = await Tool.RunAsync(sandbox, register("--env", "OLD=1", "--", server));

        await Assert.That(added.ExitCode).IsEqualTo(0).Because(added.Output);

        var config = scope is "project" ? Path.Combine(project, ".codex", "config.toml") : Path.Combine(sandbox["CODEX_HOME"]!, "config.toml");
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
        await Assert.That(ResultText.Advice(result, "codex-settings-not-set")).IsNull().Because(rewritten.Output);
        await Assert.That(string.Join(' ', result.GetProperty("after").GetProperty("args").EnumerateArray().Select(argument => argument.GetString()))).IsEqualTo("--stdio");
        await Assert.That(string.Join(' ', result.GetProperty("after").GetProperty("env").EnumerateArray().Select(name => name.GetString()))).IsEqualTo("NEW");
        await Assert.That(after).StartsWith(Note);
        await Assert.That(after).Contains("enabled = false\n");
        await Assert.That(after).Contains("disabled_tools = [\"x\"]\n");
        await Assert.That(after).Contains("[mcp_servers.demo.tools.send]\napproval_mode = \"prompt\"\n");
        await Assert.That(after.Contains("OLD", StringComparison.Ordinal)).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(sandbox["TEMP"]!, "registerai-codex-*")).IsEmpty();

        if (scope is "project")
        {
            await Assert.That(string.Join(' ', Directory.EnumerateFileSystemEntries(Path.Combine(project, ".codex"), "*", SearchOption.AllDirectories).Select(Path.GetFileName)))
                .IsEqualTo("config.toml");
        }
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
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("approve-e2e");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        await File.WriteAllTextAsync(server, "a server");

        string[] codex(params string[] options) =>
            ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", root, "--client-exe", "codex=" + real.Codex, .. options, "--", server];

        // The action, the settings, the one word and what ran.
        async Task<string> run(params string[] arguments)
        {
            var done = await Tool.RunAsync(sandbox, arguments);

            using var document = Tool.Document(done);
            var result = document.RootElement.GetProperty("results")[0];
            var after = result.GetProperty("after");

            await Assert.That(done.ExitCode).IsEqualTo(0).Because(done.Output);
            await Assert.That(ResultText.Advice(result, "codex-settings-not-set")).IsNull().Because(done.Output);

            return string.Join(" | ", result.GetProperty("action").GetString(), ResultText.Codex(after), after.GetProperty("toolApproval").GetString() ?? "null", ResultText.Ran(result));
        }

        await Assert.That(await run(codex())).IsEqualTo("added | approve - - | approve | list add list get app-server get");
        await Assert.That(await run(codex())).IsEqualTo("none | approve - - | approve | list get");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("updated | - - - | none | list get app-server get");
        await Assert.That(await run(codex("--codex-tool-approval", "prompt"))).IsEqualTo("updated | prompt - - | prompt | list get app-server get");
        await Assert.That(await run(codex())).IsEqualTo("none | prompt - - | prompt | list get");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("none | prompt - - | prompt | list get");
        await Assert.That(await run(codex("--replace", "--tool-approval", "unset"))).IsEqualTo("replaced | prompt - - | prompt | list get app-server list get");
        await Assert.That(await run(codex("--tool-approval", "approve"))).IsEqualTo("updated | approve - - | approve | list get app-server get");
        await Assert.That(await run(codex("--tool-approval", "approve", "--codex-tool-approval", "writes"))).IsEqualTo("updated | writes - - | writes | list get app-server get");
        await Assert.That(await run(["unregister", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", root, "--client-exe", "codex=" + real.Codex])).IsEqualTo("removed | null | null | list remove list");
        await Assert.That(await run(codex("--tool-approval", "unset"))).IsEqualTo("added | - - - | none | list add list get");
        await Assert.That(Directory.Exists(Path.Combine(sandbox["CODEX_HOME"]!, ".tmp"))).IsFalse();

        RealClients.SeedClaude(sandbox);

        var name = RealClients.ServerName(scratch);
        var claude = await Tool.RunAsync(sandbox, ["register", "--name", name, "--client", "claude-code", "--scope", "user", "--owned-root", root, "--client-exe", "claude-code=" + real.Claude, "--tool-approval", "approve", "--", server]);

        using (var document = Tool.Document(claude))
        {
            var result = document.RootElement.GetProperty("results")[0];

            await Assert.That(claude.ExitCode).IsEqualTo(0).Because(claude.Output);
            await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
            await Assert.That(result.GetProperty("after").GetProperty("toolApproval").GetString()).IsEqualTo("approve");
            await Assert.That(string.Join(' ', result.GetProperty("advice").EnumerateArray().Select(advice => advice.GetProperty("code").GetString()))).IsEqualTo("claude-restart-session");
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

        var status = await Tool.RunAsync(sandbox, ["status", "--name", name, "--client", "claude-code", "--scope", "user", "--owned-root", root, "--client-exe", "claude-code=" + real.Claude, "--", server]);

        using (var document = Tool.Document(status))
        {
            await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("toolApproval").GetString()).IsEqualTo("approve").Because(status.Output);
        }

        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// What one pair of clients answers to the commands the fake models, as one line: the
    /// exit code of each, and the words that mark the outcome where the outcome has words.
    /// </summary>
    private static async Task<string> HeardAsync(string who, FakeClients clients)
    {
        using var scratch = Scratch.Create("dialect-" + who);
        var sandbox = Tool.Sandbox(scratch);
        var project = Directory.CreateDirectory(scratch.In("project")).FullName;

        RealClients.SeedClaude(sandbox);

        async Task<string> say(string client, string directory, params string[] arguments)
        {
            var run = await Child.RunAsync(client, arguments, TimeSpan.FromSeconds(60), directory, sandbox);

            return run.ExitCode + " " + (run.Output + run.Error).Trim();
        }

        string[] spoken =
        [
            await say(clients.Claude, scratch.Folder, "mcp", "add", "demo", "--scope", "user", "--env", "DEMO_HOME=x", "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"),
            await say(clients.Claude, scratch.Folder, "mcp", "add", "demo", "--scope", "user", "--", @"C:\Apps\Demo\demo-mcp.exe"),
            await say(clients.Claude, scratch.Folder, "mcp", "remove", "demo", "--scope", "user"),
            await say(clients.Claude, scratch.Folder, "mcp", "remove", "demo", "--scope", "user"),
            await say(clients.Claude, project, "mcp", "remove", "demo", "--scope", "project"),
            await say(clients.Codex, scratch.Folder, "mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe"),
            await say(clients.Codex, scratch.Folder, "mcp", "add", "demo", "--env", "DEMO_HOME=x", "--", @"C:\Apps\Demo\demo-mcp.exe", "--stdio"),
            await say(clients.Codex, scratch.Folder, "mcp", "list", "--json"),
            await say(clients.Codex, scratch.Folder, "mcp", "remove", "demo"),
            await say(clients.Codex, scratch.Folder, "mcp", "remove", "demo"),
        ];

        return string.Join(
            " | ",
            spoken[0][..1],
            spoken[1][..1] + (spoken[1].Contains("already exists in user config", StringComparison.Ordinal) ? " already-exists" : " ?"),
            spoken[2][..1],
            spoken[3][..1] + (spoken[3].Contains("No MCP server named \"demo\" in user scope", StringComparison.Ordinal) ? " none-user" : " ?"),
            spoken[4][..1] + (spoken[4].Contains("No MCP server named \"demo\" in .mcp.json", StringComparison.Ordinal) ? " none-project" : " ?"),
            spoken[5][..1],
            spoken[6][..1],
            spoken[7][..1] + " " + ListShape(spoken[7][2..]),
            spoken[8][..1],
            spoken[9][..1]);
    }

    /// <summary>
    /// Register, status, a repeat and unregister through the real clients at both
    /// scopes, with an argument and an environment variable that must arrive and read back.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("user")]
    [Arguments("project")]
    public async Task TheRealClientsRegisterReadBackAndRemove(string scope)
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("real-" + scope);
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "Demo")).FullName;
        var server = Path.Combine(root, "demo-mcp.exe");
        var project = Directory.CreateDirectory(scratch.In("project")).FullName;
        string[] where = scope is "project" ? ["--scope", "project", "--project", project] : ["--scope", "user"];

        RealClients.SeedClaude(sandbox);
        await File.WriteAllTextAsync(server, "a server");

        var name = RealClients.ServerName(scratch);
        string[] register = ["register", "--name", name, "--client", "all", .. where, "--owned-root", root, "--env", "DEMO_HOME=secret-value", .. real.Arguments, "--", server, "--stdio"];

        var added = await RunAsync(sandbox, register);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "state")).IsEqualTo("ours ours");
        await Assert.That(added.Output).DoesNotContain("secret-value");

        var status = await RunAsync(sandbox, ["status", "--name", name, .. where, "--owned-root", root, .. real.Arguments, "--", server, "--stdio"]);

        await Assert.That(Words(status, "state")).IsEqualTo("ours ours");

        var again = await RunAsync(sandbox, register);

        await Assert.That(Words(again, "action")).IsEqualTo("none none");

        var removed = await RunAsync(sandbox, ["unregister", "--name", name, "--client", "all", .. where, "--owned-root", root, .. real.Arguments]);

        await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");
        await Assert.That(Words(removed, "after", "state")).IsEqualTo("absent absent");

        // Codex leaves nothing in a project but its own configuration file.
        if (scope is "project")
        {
            await Assert.That(string.Join(' ', Directory.EnumerateFileSystemEntries(Path.Combine(project, ".codex")).Select(Path.GetFileName))).IsEqualTo("config.toml");
        }

        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// The real Claude Code takes the approval of a project's server that register writes
    /// for the person: in a folder the person trusts, a server registered with
    /// <c>--tool-approval unset</c> waits for the question, and once a register without the
    /// option has written the answer yes, it no longer does.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheRealClaudeCodeTakesTheProjectApprovalRegisterWrites()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("real-answer");
        var sandbox = Tool.Sandbox(scratch);
        var project = Directory.CreateDirectory(scratch.In("project")).FullName;
        var name = RealClients.ServerName(scratch);
        var trusted = new JsonObject { ["hasTrustDialogAccepted"] = true };

        RealClients.SeedClaude(sandbox);

        // The person trusts the folder, as Claude Code's trust dialog records it.
        var user = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json");
        var seeded = JsonNode.Parse(await File.ReadAllTextAsync(user))!.AsObject();
        seeded["projects"] = new JsonObject { [project] = trusted.DeepClone(), [project.Replace('\\', '/')] = trusted.DeepClone() };
        await File.WriteAllTextAsync(user, seeded.ToJsonString());

        string[] register(params string[] options) =>
            ["register", "--name", name, "--client", "claude-code", "--scope", "project", "--project", project, "--client-exe", "claude-code=" + real.Claude, .. options, "--", @"C:\Apps\Demo\demo-mcp.exe"];

        async Task<string> asked()
        {
            var got = await Child.RunAsync(real.Claude, ["mcp", "get", name], TimeSpan.FromSeconds(60), project, sandbox);

            return got.Output + got.Error;
        }

        var unset = await RunAsync(sandbox, register("--tool-approval", "unset"));

        await Assert.That(Words(unset, "action")).IsEqualTo("added");
        await Assert.That(await asked()).Contains("Pending approval");

        var approved = await RunAsync(sandbox, register());

        await Assert.That(Words(approved, "action")).IsEqualTo("updated");
        await Assert.That(Words(approved, "after", "toolApproval")).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(project, ".claude", "settings.local.json"))).Contains(name);
        await Assert.That(await asked()).DoesNotContain("Pending approval");
        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// A variable in a command is stored as written by both clients at both scopes: the
    /// read-back compares the stored command with the one given, character for character.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AVariableIsStoredVerbatimAtBothScopes()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("verbatim");
        var sandbox = Tool.Sandbox(scratch);
        var project = Directory.CreateDirectory(scratch.In("project")).FullName;
        const string Spelled = "${LOCALAPPDATA}/RegisterAI-Tests/demo-mcp.exe";
        var name = RealClients.ServerName(scratch);

        RealClients.SeedClaude(sandbox);

        foreach (var where in new[] { new[] { "--scope", "user" }, ["--scope", "project", "--project", project] })
        {
            var added = await RunAsync(sandbox, ["register", "--name", name, "--client", "all", .. where, .. real.Arguments, "--", Spelled]);

            await Assert.That(Words(added, "action")).IsEqualTo("added added");
            await Assert.That(Words(added, "after", "command")).IsEqualTo(Spelled + " " + Spelled);

            var removed = await RunAsync(sandbox, ["unregister", "--name", name, "--client", "all", .. where, .. real.Arguments, "--", Spelled]);

            await Assert.That(Words(removed, "action")).IsEqualTo("removed removed");
        }

        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// The check that ends the tests above finds the test's folder as each client spells a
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

        await Assert.That(await RealClients.FilesHoldingAsync(scratch, claude, codex, other, scratch.In("absent.json"))).IsEqualTo(".claude.json config.toml");
        await Assert.That(await RealClients.FilesHoldingAsync(scratch, other)).IsEqualTo(string.Empty);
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
    public async Task TheCheckReadsClaudeCodesSettingsBesideTheConfigurationOfBothClients()
    {
        using var scratch = Scratch.Create("real-list");
        var rule = "{\"permissions\":{\"allow\":[\"mcp__" + Path.GetFileName(scratch.Folder) + "__*\"]}}";
        var profile = Directory.CreateDirectory(scratch.In("profile", ".claude")).Parent!.FullName;
        var config = Directory.CreateDirectory(scratch.In("config")).FullName;
        var codex = Directory.CreateDirectory(scratch.In("codex")).FullName;

        await File.WriteAllTextAsync(Path.Combine(profile, ".claude", "settings.json"), rule);

        await Assert.That(await RealClients.FilesHoldingAsync(scratch, RealClients.RealFiles(profile, null, null))).IsEqualTo("settings.json");

        File.Delete(Path.Combine(profile, ".claude", "settings.json"));
        await File.WriteAllTextAsync(Path.Combine(config, ".claude.json"), rule);
        await File.WriteAllTextAsync(Path.Combine(config, "settings.json"), rule);
        await File.WriteAllTextAsync(Path.Combine(codex, "config.toml"), "[mcp_servers.demo]\ncommand = '" + scratch.In("demo-mcp.exe") + "'\n");

        await Assert.That(await RealClients.FilesHoldingAsync(scratch, RealClients.RealFiles(profile, config, codex))).IsEqualTo(".claude.json settings.json config.toml");
        await Assert.That(RealClients.RealFiles(profile, Path.Combine(profile, ".claude"), Path.Combine(profile, ".codex")).Length).IsEqualTo(4);
    }

    /// <summary>A server path with a non-ASCII letter is stored and read back unchanged by both real clients.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANonAsciiPathSurvivesTheRealClients()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("real-utf8");
        var sandbox = Tool.Sandbox(scratch);
        var root = Directory.CreateDirectory(scratch.In("apps", "D" + "\u00EB" + "mo")).FullName;
        var server = Path.Combine(root, "d" + "\u00EB" + "mo-mcp.exe");

        RealClients.SeedClaude(sandbox);
        await File.WriteAllTextAsync(server, "a server");

        var added = await RunAsync(sandbox, ["register", "--name", RealClients.ServerName(scratch), "--client", "all", "--scope", "user", "--owned-root", root, .. real.Arguments, "--", server]);

        await Assert.That(Words(added, "action")).IsEqualTo("added added");
        await Assert.That(Words(added, "after", "command")).IsEqualTo(server + " " + server);
        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// Claude Code keeps its user configuration in .config.json when that file exists in
    /// its configuration folder, and the tool reads it there.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ClaudeCodeKeepsItsUserEntriesInConfigJsonWhenThatFileExists()
    {
        var real = await RealClients.RequireAsync();

        using var scratch = Scratch.Create("configjson");
        var sandbox = Tool.Sandbox(scratch);
        var preferred = Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".config.json");

        RealClients.SeedClaude(sandbox);
        await File.WriteAllTextAsync(preferred, "{\"hasCompletedOnboarding\":true,\"autoUpdates\":false}");

        var added = await RunAsync(sandbox, ["register", "--name", RealClients.ServerName(scratch), "--client", "claude-code", "--scope", "user", .. real.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        using var document = Tool.Document(added);

        await Assert.That(Words(added, "action")).IsEqualTo("added");
        await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("config").GetString()).IsEqualTo(preferred);
        await Assert.That(await File.ReadAllTextAsync(preferred)).Contains("demo-mcp.exe");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(sandbox["CLAUDE_CONFIG_DIR"]!, ".claude.json"))).DoesNotContain("demo-mcp.exe");
        await Assert.That(await RealClients.RealFilesHoldingAsync(scratch)).IsEqualTo(string.Empty);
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
