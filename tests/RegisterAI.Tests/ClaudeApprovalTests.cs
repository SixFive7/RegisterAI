// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// Claude Code's approval of a server's tools: the rule <c>mcp__demo__*</c> in the user's
/// settings.json, written by register, read by status, kept beside a word a
/// person wrote, changed by <c>--tool-approval</c>, and taken out by unregister unless
/// another entry of the name still uses it, against the harness model in process.
/// </summary>
internal sealed class ClaudeApprovalTests
{
    private const string NotSet = "settings-not-set";

    /// <summary>
    /// A register approves the server's tools with one rule in the user's settings.json,
    /// which status then reads.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARegisterApprovesTheServersToolsInTheUsersSettings()
    {
        using var bench = Bench.Create("claude-approve");
        var settings = bench.ClaudeSettingsFile;

        var user = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(user.Action).IsEqualTo(Change.Added);
        await Assert.That(user.Before.Held.ToolApproval).IsNull();
        await Assert.That(user.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(settings).IsEqualTo(Path.Combine(bench.Variables["CLAUDE_CONFIG_DIR"]!, "settings.json"));
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");
        await Assert.That(user.Advice.Select(item => item.Code)).Contains("restart-session");
        await Assert.That(user.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(status.Before.Held.ToolApproval).IsEqualTo("approve");
    }

    /// <summary>
    /// A register that does not end in the caller's own entry writes no rule: an entry of
    /// the name that names another program, a harness that refuses the add, one that says it
    /// added the entry and did not, and a machine without the harness.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARegisterThatDoesNotEndInTheCallersOwnEntryWritesNoRule()
    {
        using var bench = Bench.Create("claude-not-ours");

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, @"D:\Other\demo-mcp.exe");
        var foreign = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        File.Delete(bench.ClaudeUserFile);
        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(2, "some other failure", false, null) { Printed = "some other failure" } : null;
        var refused = (await bench.RunAsync(Register(bench))).Results[0];

        bench.Runner.Answer = arguments => arguments is ["mcp", "add", ..] ? new RunOutcome(0, "Added", false, null) { Printed = "Added" } : null;
        var unconfirmed = (await bench.RunAsync(Register(bench))).Results[0];

        bench.Runner.Answer = null;
        bench.Variables["PATH"] = string.Empty;
        var missing = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(string.Join(' ', foreign.Action, refused.Action, unconfirmed.Action, missing.Action)).IsEqualTo("RefusedForeign Failed Failed HarnessNotFound");
        await Assert.That(foreign.After.Held.ToolApproval).IsNull();
        await Assert.That(File.Exists(bench.ClaudeSettingsFile)).IsFalse();
    }

    /// <summary>
    /// A kept entry without the rule gets it and becomes updated, with no advice to restart
    /// a session, because a running Claude Code session picks a rule up on its next turn;
    /// once it is there, a register writes nothing.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AKeptEntryGetsTheRuleAndIsUpdatedWithoutARestart()
    {
        using var bench = Bench.Create("claude-kept");
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.Updated);
        await Assert.That(kept.Before.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(kept.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(kept.Advice.Select(item => item.Code)).DoesNotContain("restart-session");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(string.Empty);

        var again = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(again.After.Held.ToolApproval).IsEqualTo("approve");
    }

    /// <summary>
    /// A word a person wrote for the server stays when the option is left out;
    /// <c>approve</c> takes out the server's own ask rule and writes the rule, and
    /// <c>unset</c> takes out both forms of an approval, while a rule for one tool and the
    /// rest of the file stay through all three.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWordOfItsOwnStaysAndApproveOrUnsetChangesIt()
    {
        using var bench = Bench.Create("claude-word");
        var settings = bench.ClaudeSettingsFile;
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        await File.WriteAllTextAsync(settings, "{\n  \"model\": \"opus\",\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__ping\",\n      \"mcp__demo\"\n    ],\n    \"ask\": [\n      \"mcp__demo\"\n    ]\n  }\n}\n");
        var before = await File.ReadAllBytesAsync(settings);

        var asked = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(asked.Action).IsEqualTo(Change.None);
        await Assert.That(asked.After.Held.ToolApproval).IsEqualTo("ask");
        await Assert.That((await File.ReadAllBytesAsync(settings)).AsSpan().SequenceEqual(before)).IsTrue();
        await Assert.That(asked.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var approved = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.Updated);
        await Assert.That(approved.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("{\n  \"model\": \"opus\",\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__ping\",\n      \"mcp__demo\"\n    ],\n    \"ask\": []\n  }\n}\n");

        var unset = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.Updated);
        await Assert.That(unset.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("{\n  \"model\": \"opus\",\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__ping\"\n    ],\n    \"ask\": []\n  }\n}\n");

        // unset writes no default in its own run, and a register after it approves again.
        var back = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(back.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains("\"mcp__demo__ping\",\n      \"mcp__demo__*\"");
    }

    /// <summary>A deny rule for the server, or an ask rule for every server, stays under <c>--tool-approval approve</c> and is reported, with the entry registered.</summary>
    /// <param name="list">The list the rule is in.</param>
    /// <param name="rule">The rule.</param>
    /// <param name="word">What the approval then reads.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("deny", "mcp__demo__*", "deny")]
    [Arguments("ask", "mcp__*", "ask")]
    [Arguments("ask", "*", "ask")]
    public async Task ARuleThatWinsStaysAndIsReported(string list, string rule, string word)
    {
        using var bench = Bench.Create("claude-wins");
        var settings = bench.ClaudeSettingsFile;
        await File.WriteAllTextAsync(settings, $"{{\n  \"permissions\": {{\n    \"{list}\": [\n      \"{rule}\"\n    ]\n  }}\n}}\n");

        var run = await bench.RunAsync(Register(bench, "--tool-approval", "approve"));
        var result = run.Results[0];

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Action).IsEqualTo(Change.Added);
        await Assert.That(result.After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains($"\"{rule}\"");
        await Assert.That(result.Advice.Single(item => item.Code == NotSet).Text).Contains(word + " rule");
    }

    /// <summary>
    /// <c>--tool-approval approve</c> writes the rule for a kept entry beside a rule that
    /// wins over it, and the result says what was written: the entry is updated, its word is
    /// still the rule that wins, and the advice says that rule wins over the one written. A
    /// second run writes nothing and says only that the rule wins.
    /// </summary>
    /// <param name="list">The list the rule is in.</param>
    /// <param name="rule">The rule.</param>
    /// <param name="word">What the approval then reads.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("deny", "mcp__demo__*", "deny")]
    [Arguments("ask", "mcp__*", "ask")]
    public async Task AnApprovalWrittenBesideARuleThatWinsIsReportedAsWritten(string list, string rule, string word)
    {
        using var bench = Bench.Create("claude-beside");
        var settings = bench.ClaudeSettingsFile;
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        await File.WriteAllTextAsync(settings, $"{{\n  \"permissions\": {{\n    \"{list}\": [\n      \"{rule}\"\n    ]\n  }}\n}}\n");

        var written = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(written.Action).IsEqualTo(Change.Updated);
        await Assert.That(written.After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains("\"allow\": [\n      \"mcp__demo__*\"\n    ]");
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains($"\"{rule}\"");
        await Assert.That(written.Advice.Single(item => item.Code == NotSet).Text).StartsWith($"RegisterAI wrote the rule mcp__demo__* into '{settings}', and a{(word is "ask" ? "n" : string.Empty)} {word} rule there");

        var again = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(again.After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(again.Advice.Single(item => item.Code == NotSet).Text).StartsWith(word is "ask" ? "An ask rule" : "A deny rule");
    }

    /// <summary>
    /// A settings file Claude Code would not read is left byte for byte, its approval is
    /// not known, and register says so beside an entry that is registered, with exit code 6.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileClaudeCodeCannotReadIsLeftAndReported()
    {
        using var bench = Bench.Create("claude-comment");
        var settings = bench.ClaudeSettingsFile;
        await File.WriteAllTextAsync(settings, "{\n  // mine\n  \"model\": \"opus\"\n}\n");
        var before = await File.ReadAllBytesAsync(settings);

        var run = await bench.RunAsync(Register(bench));
        var result = run.Results[0];

        await Assert.That(run.ExitCode).IsEqualTo(6);
        await Assert.That(result.Action).IsEqualTo(Change.Added);
        await Assert.That(result.After.Held.ToolApproval).IsNull();
        await Assert.That(result.Error!).Contains("the way Claude Code reads it");
        await Assert.That(result.Advice.Single(item => item.Code == NotSet).Text).IsEqualTo(result.Error);
        await Assert.That((await File.ReadAllBytesAsync(settings)).AsSpan().SequenceEqual(before)).IsTrue();

        var status = await bench.RunAsync(Status(bench));

        await Assert.That(status.ExitCode).IsEqualTo(6);
        await Assert.That(status.Results[0].Before.Held.ToolApproval).IsNull();
        await Assert.That(status.Results[0].Error!).StartsWith($"RegisterAI cannot tell how Claude Code approves this server's tools: '{settings}' cannot be read the way Claude Code reads it: ");
    }

    /// <summary>A settings file with a word mistyped is reported by the place where reading stops, and nothing of what stands there is repeated: it may be a secret.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnErrorAboutADamagedSettingsFileRepeatsNothingOfIt()
    {
        using var bench = Bench.Create("claude-damaged");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, "{\n  \"on\": tru, \"env\": {\"TOKEN\": \"S3cret\"}\n}\n");

        foreach (var arguments in new[] { Register(bench), Register(bench, "--tool-approval", "approve"), Status(bench) })
        {
            var run = await bench.RunAsync(arguments);

            await Assert.That(run.ExitCode).IsEqualTo(6);
            await Assert.That(run.Results[0].Error!).Contains("reading stops at line 2, byte 12");
            await Assert.That(run.Results[0].Error!).DoesNotContain("S3cret");
            await Assert.That(run.Results[0].Advice.Any(item => item.Text.Contains("S3cret", StringComparison.Ordinal))).IsFalse();
        }
    }

    /// <summary>
    /// A settings file that is not UTF-8 is left byte for byte; its approval is not known,
    /// register says so beside an entry that is registered, and nothing is thrown out of the
    /// run.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileThatIsNotUtf8IsLeftAndReported()
    {
        using var bench = Bench.Create("claude-not-utf8");
        var settings = bench.ClaudeSettingsFile;
        byte[] broken = [.. "{\"model\": \"opus"u8, 0xFF, .. "\"}\n"u8];

        await File.WriteAllBytesAsync(settings, broken);

        var user = await bench.RunAsync(Register(bench));

        await Assert.That(user.ExitCode).IsEqualTo(6);
        await Assert.That(user.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(user.Results[0].After.Held.ToolApproval).IsNull();
        await Assert.That(user.Results[0].Advice.Single(item => item.Code == NotSet).Text).Contains("not UTF-8");
        await Assert.That((await File.ReadAllBytesAsync(settings)).AsSpan().SequenceEqual(broken)).IsTrue();
        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.Held.ToolApproval).IsNull();
    }

    /// <summary>
    /// The check unregister makes for another entry of the name reads Claude Code's user
    /// file and finds an entry at user scope and in a project, also behind a byte order mark; a file that is not UTF-8 and
    /// one that is not JSON are not known. An escaped half of a surrogate pair is JSON: in a
    /// project's path, which the check does not read, it changes nothing, and in a server's
    /// name, which it compares, the answer is not known. Nothing is thrown.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCheckForAnotherEntryOfTheNameKnowsNothingOfAFileItCannotReadAndThrowsNothing()
    {
        using var scratch = Scratch.Create("claude-holds");
        var file = scratch.In(".claude.json");

        await File.WriteAllTextAsync(file, "{\"projects\": {\"C:/src/repo\": {\"mcpServers\": {\"demo\": {\"command\": \"x\"}}}}}");
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsTrue();

        await File.WriteAllTextAsync(file, "{\"mcpServers\": {\"demo\": {\"command\": \"x\"}}}");
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsTrue();
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo_x")).IsFalse();

        await File.WriteAllTextAsync(file, "\uFEFF{\"mcpServers\": {\"demo\": {\"command\": \"x\"}}}");
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsTrue();

        byte[][] unreadable =
        [
            [.. "{\"projects\": {\"C:/src/"u8, 0xFF, .. "\": {\"mcpServers\": {\"demo\": {}}}}}"u8],
            [.. "{\"mcpServers\": {\"demo\": {\"command\": \"x"u8, 0xC3, 0x28, .. "\"}}}"u8],
            "{\"mcpServers\": {,}}"u8.ToArray(),
        ];

        foreach (var bytes in unreadable)
        {
            await File.WriteAllBytesAsync(file, bytes);
            await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsNull();
        }

        await File.WriteAllBytesAsync(file, "{\"projects\": {\"\\ud800\": {\"mcpServers\": {\"demo\": {}}}}}"u8.ToArray());
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsTrue();

        await File.WriteAllBytesAsync(file, "{\"mcpServers\": {\"\\ud800\": {}}}"u8.ToArray());
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(file, "demo")).IsNull();
    }

    /// <summary>
    /// Two entries share a rule when Claude Code makes the same tool names of their names: a
    /// character it does not allow in a name reads as '_', '-' stays itself, and case counts.
    /// </summary>
    /// <param name="entry">The name in Claude Code's file.</param>
    /// <param name="name">The server's name.</param>
    /// <param name="same">Whether one rule covers both.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("demo", "demo", true)]
    [Arguments("demo.x", "demo_x", true)]
    [Arguments("demo x", "demo_x", true)]
    [Arguments("Demo", "demo", false)]
    [Arguments("demo-x", "demo_x", false)]
    public async Task ANameIsComparedAsClaudeCodeMakesToolNamesOfIt(string entry, string name, bool same) =>
        await Assert.That(ClaudeSettings.Names(entry, name)).IsEqualTo(same);

    /// <summary>
    /// Unregister takes the rule out once no entry of the name is left that uses it: while
    /// Claude Code's user file still holds an entry of the name at local scope in a project,
    /// which a person added, the rule stays, and it goes with the next unregister once that
    /// entry is gone. A rule a person wrote in another form stays.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task UnregisterTakesTheRuleOutUnlessAnotherEntryOfTheNameUsesIt()
    {
        using var bench = Bench.Create("claude-forget");
        var settings = bench.ClaudeSettingsFile;
        await File.WriteAllTextAsync(settings, "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__ping\"\n    ]\n  }\n}\n");
        await File.WriteAllTextAsync(bench.ClaudeUserFile, "{\"projects\": {\"C:/src/repo\": {\"mcpServers\": {\"demo\": {\"command\": \"x\"}}}}}");

        _ = await bench.RunAsync(Register(bench));

        await Assert.That(await File.ReadAllTextAsync(settings)).Contains("mcp__demo__*");

        var used = (await bench.RunAsync(Unregister(bench))).Results[0];

        await Assert.That(used.Action).IsEqualTo(Change.Removed);
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains("mcp__demo__*");
        await Assert.That(used.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        await File.WriteAllTextAsync(bench.ClaudeUserFile, "{\"projects\": {}}");
        var unused = (await bench.RunAsync(Unregister(bench))).Results[0];

        await Assert.That(unused.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__ping\"\n    ]\n  }\n}\n");

        // Nothing left to remove: the rule is gone already and the file stays.
        var again = (await bench.RunAsync(Unregister(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).Contains("mcp__demo__ping");
    }

    /// <summary>An unregister that finds no entry still takes out a rule nobody uses, so a later server of that name is not approved in advance.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARuleLeftWithoutAnEntryGoesWithTheNextUnregister()
    {
        using var bench = Bench.Create("claude-leftover");
        var settings = bench.ClaudeSettingsFile;
        await File.WriteAllTextAsync(settings, "{\"permissions\": {\"allow\": [\"mcp__demo__*\"]}}");

        var result = (await bench.RunAsync(Unregister(bench))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("{\n  \"permissions\": {\n    \"allow\": []\n  }\n}\n");
    }

    /// <summary>An unregister that cannot read settings.json does not say that a rule is there: nobody knows.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARuleThatCannotBeLookedForIsNotSaidToBeThere()
    {
        using var bench = Bench.Create("claude-unknown");
        var settings = bench.ClaudeSettingsFile;
        await File.WriteAllTextAsync(settings, "{");

        var run = await bench.RunAsync(Unregister(bench));

        await Assert.That((run.ExitCode, run.Results[0].Action)).IsEqualTo((6, Change.None));
        await Assert.That(run.Results[0].Error!).StartsWith($"RegisterAI could not make sure that the approval mcp__demo__* is out of '{settings}': ");
        await Assert.That(run.Results[0].Error!).EndsWith(". While it is there, Claude Code runs the tools of a server named 'demo' without asking.");
    }

    /// <summary>A dry run predicts the approval and writes no file.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADryRunPredictsTheApprovalAndWritesNothing()
    {
        using var bench = Bench.Create("claude-dry");
        var settings = bench.ClaudeSettingsFile;

        var result = (await bench.RunAsync(Register(bench, "--dry-run"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Added);
        await Assert.That(result.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(File.Exists(settings)).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(Path.GetDirectoryName(settings)!).Select(Path.GetFileName)).DoesNotContain("settings.json.lock");
    }

    /// <summary>The word for a server from rules of each kind, as Claude Code weighs them: deny, then ask, then allow.</summary>
    /// <param name="allow">The allow rules, comma-separated.</param>
    /// <param name="ask">The ask rules.</param>
    /// <param name="deny">The deny rules.</param>
    /// <param name="name">The server's name.</param>
    /// <param name="word">The word.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("mcp__demo__*", "", "", "demo", "approve")]
    [Arguments("mcp__demo", "", "", "demo", "approve")]
    [Arguments("mcp__demo", "", "", "demo__x", "none")]
    [Arguments("mcp__demo__*", "", "", "demo__x", "none")]
    [Arguments("mcp__demo__x__*", "", "", "demo__x", "approve")]
    [Arguments("mcp__demo_", "", "", "demo_", "none")]
    [Arguments("mcp__demo___*", "", "", "demo_", "approve")]
    [Arguments("mcp__demo__ping", "", "", "demo", "none")]
    [Arguments("mcp__*", "", "", "demo", "none")]
    [Arguments("mcp__Demo__*", "", "", "demo", "none")]
    [Arguments("mcp__demo__*", "mcp__demo", "", "demo", "ask")]
    [Arguments("mcp__demo__*", "mcp__demo__ping", "", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "mcp__demo", "demo__x", "deny")]
    [Arguments("mcp__demo__*", "", "mcp__demo__*", "demo__x", "deny")]
    [Arguments("mcp__demo__*", "*", "", "demo", "ask")]
    [Arguments("mcp__demo__*", "mcp__demo", "mcp__*", "demo", "deny")]
    [Arguments("mcp__demo__*", "mcp__de*", "", "demo", "ask")]
    [Arguments("mcp__demo__*", "", "mcp__demo*", "demo", "deny")]
    [Arguments("mcp__demo__*", "*demo*", "", "demo", "ask")]
    [Arguments("mcp__demo__*", "mcp__*__ping", "", "demo", "approve")]
    [Arguments("mcp__demo__*", "mcp__demo__p*", "", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "mcp__demo(*)", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "mcp__demo__*(*)", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "mcp__d?mo__*", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "MCP__demo__*", "demo", "approve")]
    [Arguments("mcp__demo__*", "", "mcp__demo__", "demo", "approve")]
    [Arguments("", "", "", "demo", "none")]
    public async Task TheWordFollowsClaudeCodesOrderOfRules(string allow, string ask, string deny, string name, string word)
    {
        await Assert.That(ClaudeSettings.Winner(List(allow), List(ask), List(deny), name).Word).IsEqualTo(word);
    }

    private static string[] List(string rules) => rules.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Claude Code's settings files are written only with the time a write needs, as a
    /// harness command is: 3 s, or half of --timeout when that is less. Too late, the entry
    /// is registered all the same with exit code 6, neither file is written, and the advice
    /// and the error say what was left and what is needed. Once unregister has removed the entry,
    /// the rule is taken out with whatever is left, also with nothing: a later status reads
    /// the entry absent, so no later call would.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheSettingsFilesAreWrittenOnlyWithTheTimeAWriteNeeds()
    {
        static async Task<(EngineResult Run, bool Rule)> run(double left, string verb)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("claude-time");
            var settings = bench.ClaudeSettingsFile;

            if (verb is "remove")
            {
                _ = await bench.RunAsync(Register(bench));
            }

            bench.Clock = clock;
            Spend(bench, clock, verb, 30 - left);

            var result = await bench.RunAsync(verb is "remove" ? Unregister(bench) : Register(bench));

            return (result, File.Exists(settings) && (await File.ReadAllTextAsync(settings)).Contains("mcp__demo__*", StringComparison.Ordinal));
        }

        var (enough, rule) = await run(3, "add");

        await Assert.That(enough.Results[0].After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(rule).IsTrue();

        var (late, noRule) = await run(2.99, "add");

        await Assert.That(late.ExitCode).IsEqualTo(6);
        await Assert.That(late.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(late.Results[0].Error!).Contains("needs 3 s, and 2.9 s of the run's --timeout of 30 s was left");
        await Assert.That(noRule).IsFalse();
        await Assert.That(late.Results[0].Advice.Single(item => item.Code == NotSet).Text).IsEqualTo(late.Results[0].Error);

        foreach (var left in new[] { 2.99, 0 })
        {
            var (gone, kept) = await run(left, "remove");

            await Assert.That(gone.ExitCode).IsEqualTo(0);
            await Assert.That(gone.Results[0].Action).IsEqualTo(Change.Removed);
            await Assert.That(kept).IsFalse();
            await Assert.That(gone.Results[0].Advice.Any(item => item.Code == NotSet)).IsFalse();
        }
    }

    /// <summary>Lets the first call of one verb take this long, and has the model answer every call as before.</summary>
    private static void Spend(Bench bench, StoppedClock clock, string verb, double seconds)
    {
        var spent = false;

        bench.Runner.Answer = _ =>
        {
            if (!spent && bench.Runner.Verbs[^1] == verb)
            {
                spent = true;
                clock.Pass(seconds);
            }

            return null;
        };
    }

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, .. options, "--", bench.Server];

    private static string[] Unregister(Bench bench) =>
        ["unregister", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root];

    private static string[] Status(Bench bench) =>
        ["status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server];

    private static string Sequence(IEnumerable<string> verbs) => string.Join(' ', verbs);
}
