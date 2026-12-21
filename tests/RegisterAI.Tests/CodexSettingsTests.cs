// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// The three Codex settings register writes through <c>codex app-server</c> and reads
/// back with <c>codex mcp get</c>, against the client model in process: each one set,
/// changed, cleared and left alone, the approval written by default where an entry has
/// none, a write only where a value differs, a rewrite that carries them over, and a
/// Codex that cannot take one, which keeps its entry and gets the codex-settings-not-set
/// advice. The converser's budget is held against the fake client's own process.
/// </summary>
internal sealed class CodexSettingsTests
{
    private const string NotSet = "codex-settings-not-set";

    /// <summary>
    /// Each setting is set, changed, cleared and left alone, and only the settings that
    /// differ are written, in one conversation that initializes first.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EachSettingIsSetChangedClearedAndLeftAlone()
    {
        using var bench = Bench.Create("settings");

        var added = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700"))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(added.After.Codex)).IsEqualTo("approve 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list add list get app-server get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" startup_timeout_sec=60 tool_timeout_sec=700");
        await Assert.That(added.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        // initialize and the notification that follows it come first, then one write per
        // key, the older startup key removed beside the newer one, each merged by replace.
        var sent = bench.Runner.Conversations[0].Select(line => JsonNode.Parse(line)!).ToList();

        await Assert.That(sent[0]["method"]!.GetValue<string>()).IsEqualTo("initialize");
        await Assert.That(sent[1].ToJsonString()).IsEqualTo("{\"method\":\"initialized\"}");
        await Assert.That(sent.Skip(2).All(message => message["params"]!["mergeStrategy"]!.GetValue<string>() is "replace")).IsTrue();
        await Assert.That(string.Join(' ', sent.Select(message => message["id"]?.ToJsonString() ?? "-"))).IsEqualTo("0 - 1 2 3 4");
        await Assert.That(Writes(bench.Runner.Conversations[0])).IsEqualTo(
            "mcp_servers.demo.default_tools_approval_mode=\"approve\" mcp_servers.demo.startup_timeout_sec=60 mcp_servers.demo.startup_timeout_ms=null mcp_servers.demo.tool_timeout_sec=700");

        // Changed: only the setting that differs is written.
        bench.Runner.Calls.Clear();
        var changed = await bench.RunAsync(Register(bench, "--codex-tool-approval", "prompt"));

        await Assert.That(changed.ExitCode).IsEqualTo(0);
        await Assert.That(changed.Results[0].Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(changed.Results[0].After.Codex)).IsEqualTo("prompt 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server get");
        await Assert.That(Writes(bench.Runner.Conversations[^1])).IsEqualTo("mcp_servers.demo.default_tools_approval_mode=\"prompt\"");
        await Assert.That(changed.Results[0].Advice.Select(item => item.Code)).IsEquivalentTo(["codex-new-thread"]);
        await Assert.That(changed.Results[0].Said!).Contains("config/value/write mcp_servers.demo.default_tools_approval_mode = prompt: ok");

        // Cleared.
        bench.Runner.Calls.Clear();
        var cleared = (await bench.RunAsync(Register(bench, "--codex-startup-timeout", "unset"))).Results[0];

        await Assert.That(cleared.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(cleared.After.Codex)).IsEqualTo("prompt - 700");
        await Assert.That(Writes(bench.Runner.Conversations[^1])).IsEqualTo("mcp_servers.demo.startup_timeout_sec=null mcp_servers.demo.startup_timeout_ms=null");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\" tool_timeout_sec=700");

        // Left alone: a register that names none of them reads them and writes nothing.
        bench.Runner.Calls.Clear();
        var alone = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(alone.Action).IsEqualTo(Change.None);
        await Assert.That(Values(alone.After.Codex)).IsEqualTo("prompt - 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
    }

    /// <summary>
    /// A register that leaves the approval option out approves every tool of the server
    /// where the entry has no approval mode: a new entry, and one kept from before. An
    /// entry that has one keeps it, whichever word it is, also across a rewrite.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryToolIsApprovedByDefaultWhereTheEntryHasNoApprovalMode()
    {
        using var bench = Bench.Create("bydefault");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(added.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(Writes(bench.Runner.Conversations[0])).IsEqualTo("mcp_servers.demo.default_tools_approval_mode=\"approve\"");
        await Assert.That(added.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        // Again: it reads as it should, so nothing is written.
        bench.Runner.Calls.Clear();
        var again = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");

        // An entry an older version wrote, or one a person took the line out of.
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", null), ("tool_timeout_sec", 700));

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(kept.After.Codex)).IsEqualTo("approve - 700");
        await Assert.That(kept.Advice.Select(item => item.Code)).IsEquivalentTo(["codex-new-thread"]);

        foreach (var mode in new[] { "auto", "prompt", "writes" })
        {
            Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", mode));

            var chosen = (await bench.RunAsync(Register(bench))).Results[0];
            var rewritten = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

            await Assert.That(chosen.Action).IsEqualTo(Change.None);
            await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
            await Assert.That(Values(rewritten.After.Codex)).IsEqualTo(mode + " - 700");
        }
    }

    /// <summary>
    /// <c>unset</c> takes the approval mode away and writes no default in its place. It
    /// says so for its own run alone: an entry without the line looks the same as one that
    /// never had it, so the next register that leaves the option out approves again.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task UnsetWritesNoDefaultInItsOwnRun()
    {
        using var bench = Bench.Create("unset");

        var fresh = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "unset"))).Results[0];

        await Assert.That(fresh.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(fresh.After.Codex)).IsEqualTo("- - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");

        var approved = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(approved.After.Codex)).IsEqualTo("approve - -");

        var removed = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "unset"))).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(removed.After.Codex)).IsEqualTo("- - -");

        var rewritten = (await bench.RunAsync(Register(bench, "--replace", "--codex-tool-approval", "unset"))).Results[0];

        await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(rewritten.After.Codex)).IsEqualTo("- - -");
    }

    /// <summary>
    /// When a kept entry's settings cannot be read, whether it has an approval mode is not
    /// known, so the default is not written over what may be a person's own choice, and
    /// the advice says so. A setting the call names is still written.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheDefaultIsNotWrittenOverAKeptEntryWhoseSettingsCannotBeRead()
    {
        using var bench = Bench.Create("unreaddefault");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-approval", "prompt"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" }
            : null;

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\"");
        await Assert.That(kept.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("The entry's Codex settings could not be read, so RegisterAI cannot tell whether default_tools_approval_mode is set, and it did not write its default, approve. 'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Calls.Clear();

        var named = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"))).Results[0];

        await Assert.That(named.Action).IsEqualTo(Change.Updated);
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\" tool_timeout_sec=700");
        await Assert.That(named.Advice.Single(item => item.Code == NotSet).Text).Contains("did not write its default, approve.");
    }

    /// <summary>
    /// An approval mode a layer above the user configuration gives the entry is one it
    /// has: the default is not written under it, and there is nothing to report.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheDefaultIsNotWrittenUnderAModeAManagedLayerGives()
    {
        using var bench = Bench.Create("manageddefault");

        bench.Variables[ClientModel.ManagedVariable] = "default_tools_approval_mode=prompt";

        var codex = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Codex)).IsEqualTo("prompt - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(codex.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// At project scope the approval is written as at user scope: by default where the
    /// entry says nothing, over another word with <c>approve</c>, and taken out with
    /// <c>unset</c>. A word a person wrote into the project's file stays, across a rewrite
    /// as well, unless the caller asked for the approval to go.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AtProjectScopeTheDefaultIsWrittenAsAtUserScope()
    {
        using var bench = Bench.Create("projectdefault");
        string[] register = ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];

        var added = (await bench.RunAsync(register)).Results[0];
        var again = (await bench.RunAsync(register)).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(added.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(Values(again.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(bench.Runner.Verbs.Count(verb => verb is "app-server")).IsEqualTo(1);
        await Assert.That(added.Advice.Concat(again.Advice).Select(item => item.Code)).DoesNotContain(NotSet);

        var unset = (await bench.RunAsync(With(register, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(unset.After.Codex)).IsEqualTo("- - -");

        // A word a person wrote into the project's file.
        var home = Path.Combine(bench.Project, ".codex");
        Bench.SetCodexKeys(home, ("default_tools_approval_mode", "prompt"));

        var kept = (await bench.RunAsync(register)).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(Values(kept.After.Codex)).IsEqualTo("prompt - -");

        var carried = (await bench.RunAsync(With(register, "--replace"))).Results[0];

        await Assert.That(carried.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(carried.After.Codex)).IsEqualTo("prompt - -");
        await Assert.That(carried.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var approved = (await bench.RunAsync(With(register, "--tool-approval", "approve"))).Results[0];

        await Assert.That(Values(approved.After.Codex)).IsEqualTo("approve - -");

        var wanted = (await bench.RunAsync(With(register, "--replace", "--tool-approval", "unset"))).Results[0];

        await Assert.That(Values(wanted.After.Codex)).IsEqualTo("- - -");
        await Assert.That(wanted.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// <c>--tool-approval</c> is the option for every client. <c>approve</c> writes the
    /// approval, also over another word; <c>unset</c> takes an approval away, writes no
    /// default in its own run, and leaves every other word, which is somebody's choice to
    /// be asked, across a rewrite as well.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheGeneralOptionApprovesAndTakesOnlyAnApprovalAway()
    {
        using var bench = Bench.Create("general");

        var fresh = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(fresh.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(fresh.After.Codex)).IsEqualTo("- - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(fresh.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var approved = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(approved.After.Codex)).IsEqualTo("approve - -");

        var removed = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(removed.After.Codex)).IsEqualTo("- - -");
        await Assert.That(Keys(bench)).IsEqualTo(string.Empty);

        foreach (var mode in new[] { "auto", "prompt", "writes" })
        {
            Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", mode));

            var chosen = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];
            var rewritten = (await bench.RunAsync(Register(bench, "--replace", "--tool-approval", "unset"))).Results[0];

            await Assert.That(chosen.Action).IsEqualTo(Change.None);
            await Assert.That(Values(chosen.After.Codex)).IsEqualTo(mode + " - -");
            await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
            await Assert.That(Values(rewritten.After.Codex)).IsEqualTo(mode + " - -");
        }

        // Asked for in so many words, the approval goes over somebody's prompt.
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "prompt"));

        var over = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(over.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(over.After.Codex)).IsEqualTo("approve - -");

        var gone = (await bench.RunAsync(Register(bench, "--replace", "--tool-approval", "unset"))).Results[0];

        await Assert.That(gone.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(gone.After.Codex)).IsEqualTo("- - -");
        await Assert.That(gone.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// With both options in one call, the one for Codex alone says exactly what its entry
    /// holds: its word, or no word at all, whatever the entry had.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCodexOptionDecidesWhenBothAreGiven()
    {
        using var bench = Bench.Create("bothoptions");

        foreach (var (general, codex, reads) in new[] { ("approve", "prompt", "prompt - -"), ("unset", "approve", "approve - -"), ("approve", "unset", "- - -"), ("unset", "writes", "writes - -"), ("unset", "unset", "- - -") })
        {
            var result = (await bench.RunAsync(Register(bench, "--tool-approval", general, "--codex-tool-approval", codex))).Results[0];

            await Assert.That(Values(result.After.Codex)).IsEqualTo(reads);
            await Assert.That(result.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        }
    }

    /// <summary>
    /// A register for Claude Code takes the option at both scopes and sets Claude Code's
    /// approval with it, in the user's settings.json: approve writes the rule and unset takes
    /// it out, with no error, no app-server, and no advice beyond the usual.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ForClaudeCodeTheGeneralOptionSetsTheApprovalAtBothScopes()
    {
        using var bench = Bench.Create("generalclaude");

        foreach (var where in new[] { new[] { "--scope", "user" }, ["--scope", "project", "--project", bench.Project] })
        {
            string[] usual = where[1] is "user" ? ["claude-restart-session"] : ["claude-restart-session", "claude-approve-project"];

            foreach (var mode in new[] { "approve", "unset" })
            {
                bench.Runner.Calls.Clear();

                var run = await bench.RunAsync(["register", "--name", "demo", "--client", "claude-code", .. where, "--owned-root", bench.Root, "--replace", "--tool-approval", mode, "--", bench.Server]);
                var result = run.Results[0];

                await Assert.That(run.ExitCode).IsEqualTo(0);
                await Assert.That(result.Action).IsEqualTo(mode is "approve" ? Change.Added : Change.Replaced);
                await Assert.That(result.After.ToolApproval).IsEqualTo(mode is "approve" ? "approve" : "none");
                await Assert.That((await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("mcp__demo__*", StringComparison.Ordinal)).IsEqualTo(mode is "approve");
                await Assert.That(result.Error).IsNull();
                await Assert.That(result.Advice.Select(item => item.Code)).IsEquivalentTo(usual);
                await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
            }
        }
    }

    /// <summary>
    /// The general <c>unset</c> takes away an approval and nothing else, so when a kept
    /// entry's settings cannot be read it writes nothing and says so. <c>approve</c> says
    /// what the entry has to hold, and is written.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhereTheSettingsCannotBeReadTheGeneralUnsetWritesNothingAndApproveIsWritten()
    {
        using var bench = Bench.Create("generalunread");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-approval", "prompt"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" }
            : null;

        var unset = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\"");
        await Assert.That(unset.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("The entry's Codex settings could not be read, so RegisterAI cannot tell whether default_tools_approval_mode is approve, and it took nothing away. 'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Calls.Clear();

        var approve = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approve.Action).IsEqualTo(Change.Updated);
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(approve.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// Every entry says in one word how its tools are approved: <c>approve</c>, another
    /// word as it stands, or <c>none</c> where the entry has none; and nothing where there
    /// is no entry, it is somebody else's, its settings could not be read, or this version
    /// does not set the approval of that client or scope.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EachEntrySaysInOneWordHowItsToolsAreApproved()
    {
        using var bench = Bench.Create("oneword");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Before.ToolApproval).IsNull();
        await Assert.That(added.After.ToolApproval).IsEqualTo("approve");

        var asked = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "prompt"))).Results[0];

        await Assert.That(asked.Before.ToolApproval).IsEqualTo("approve");
        await Assert.That(asked.After.ToolApproval).IsEqualTo("prompt");

        var none = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "unset"))).Results[0];

        await Assert.That(none.After.ToolApproval).IsEqualTo("none");
        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.ToolApproval).IsEqualTo("none");

        // A dry run predicts it, and leaves it unknown where the settings cannot be read.
        await Assert.That((await bench.RunAsync(Register(bench, "--dry-run"))).Results[0].After.ToolApproval).IsEqualTo("approve");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" } : null;

        var unread = (await bench.RunAsync(Status(bench))).Results[0];
        var predicted = (await bench.RunAsync(Register(bench, "--dry-run", "--codex-tool-timeout", "700"))).Results[0];

        await Assert.That(unread.Before.ToolApproval).IsNull();
        await Assert.That(predicted.Action).IsEqualTo(Change.Updated);
        await Assert.That(predicted.After.ToolApproval).IsNull();

        bench.Runner.Answer = null;

        var removed = (await bench.RunAsync("unregister", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root)).Results[0];

        await Assert.That(removed.Before.ToolApproval).IsNull();
        await Assert.That(removed.After.ToolApproval).IsNull();

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"));

        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.ToolApproval).IsNull();

        // At project scope the approval is written and read as at user scope.
        string[] project = ["--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];

        await Assert.That((await bench.RunAsync(["register", "--name", "demo", .. project])).Results[0].After.ToolApproval).IsEqualTo("approve");
        await Assert.That((await bench.RunAsync(["status", "--name", "demo", .. project])).Results[0].Before.ToolApproval).IsEqualTo("approve");
    }

    /// <summary>
    /// The app-server is started with plugins switched off for it, so the plugin sync it
    /// would start, and the git that sync would leave holding RegisterAI's output, never
    /// start: the sync's folder never appears in the home.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheAppServerIsStartedWithPluginsSwitchedOffSoItsPluginSyncNeverStarts()
    {
        using var bench = Bench.Create("settings-plugins");

        var added = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"))).Results[0];
        var appServer = bench.Runner.Calls.Single(call => ClientModel.Overrides(call.Arguments).Command is ["app-server", ..]);

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(string.Join(' ', appServer.Arguments)).IsEqualTo("-c features.plugins=false app-server");
        await Assert.That(Directory.Exists(Path.Combine(bench.CodexHome, ".tmp"))).IsFalse();
    }

    /// <summary>A register whose settings already read as asked starts no app-server.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NothingIsWrittenWhenEverySettingAlreadyReadsAsAsked()
    {
        using var bench = Bench.Create("nowrite");
        var asked = Register(bench, "--codex-tool-approval", "writes", "--codex-startup-timeout", "20", "--codex-tool-timeout", "3600");

        _ = await bench.RunAsync(asked);
        bench.Runner.Calls.Clear();

        var again = (await bench.RunAsync(asked)).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(bench.Runner.Conversations.Count).IsEqualTo(1);
        await Assert.That(again.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(again.Said).IsNull();
    }

    /// <summary>
    /// Codex reads <c>startup_timeout_ms</c> when <c>startup_timeout_sec</c> is not set, so
    /// the older key is read as the setting, and every write of the setting removes it.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheOlderStartupKeyIsReadAndRemovedWithTheNewerOne()
    {
        using var bench = Bench.Create("legacy");

        _ = await bench.RunAsync(Register(bench));
        Bench.SetCodexKeys(bench.CodexHome, ("startup_timeout_ms", 20000));

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("approve 20 -");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--codex-startup-timeout", "20"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");

        var cleared = (await bench.RunAsync(Register(bench, "--codex-startup-timeout", "unset"))).Results[0];

        await Assert.That(cleared.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(cleared.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");
    }

    /// <summary>
    /// A Codex that does not know a key, as 0.103 and older do not know
    /// <c>default_tools_approval_mode</c>, takes the write and never shows it: the entry
    /// is registered, the run succeeds, and the advice says which setting did not take.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ACodexThatDoesNotKnowAKeyKeepsItsEntryAndGetsTheAdvice()
    {
        using var bench = Bench.Create("oldcodex");
        var asked = Register(bench, "--codex-tool-approval", "approve", "--codex-tool-timeout", "700");

        bench.Variables[ClientModel.LacksVariable] = "default_tools_approval_mode";

        var result = await bench.RunAsync(asked);
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.Error).IsNull();
        await Assert.That(codex.After.State).IsEqualTo(State.Ours);
        await Assert.That(Values(codex.After.Codex)).IsEqualTo("- - 700");

        var advice = codex.Advice.Single(item => item.Code == NotSet);

        await Assert.That(advice.Text).Contains("default_tools_approval_mode asked approve, reads not set: Codex took the write, and 'codex mcp get' does not show it back");
        await Assert.That(advice.Text).DoesNotContain("tool_timeout_sec");

        // Asked again, it is tried again and reported again, and the entry is kept.
        var again = (await bench.RunAsync(asked)).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(again.Advice.Select(item => item.Code)).Contains(NotSet);
    }

    /// <summary>
    /// An app-server that is not there, has no <c>config/value/write</c>, dies at the
    /// first write or never answers leaves the entry registered and the run successful,
    /// and the advice says what happened.
    /// </summary>
    /// <param name="mode">How the model's app-server misbehaves.</param>
    /// <param name="why">What the advice says about it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("absent", "tool_timeout_sec asked 700, reads not set: 'codex app-server' exited 1, saying: Error: stdin is not a terminal")]
    [Arguments("no-value-write", "tool_timeout_sec asked 700, reads not set: Codex refused the write: Invalid request: unknown variant `config/value/write`")]
    [Arguments("crash", "tool_timeout_sec asked 700, reads not set: 'codex app-server' exited 101, and it ended its output after answering 0 of 2 writes, saying: thread 'main' panicked")]
    [Arguments("silent", "tool_timeout_sec asked 700, reads not known: 'codex app-server' did not answer in time and was stopped")]
    public async Task AnAppServerThatCannotWriteKeepsTheEntryAndSaysWhy(string mode, string why)
    {
        using var bench = Bench.Create("appserver");

        bench.Variables[AppServerModel.ModeVariable] = mode;

        // A talk starts only while what a write needs is left: 3 s of a --timeout of 10, so
        // the calls before it may take 7 s, where of a --timeout of 3 they may take 1.5 s.
        // The silent app-server is stopped when the budget is spent, so its arm takes the
        // whole 10 s; the others end at once.
        var result = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700", "--timeout", "10"));
        var codex = result.Results[0];
        var appServer = codex.Ran.Single(ran => ran.Argv[^1] is "app-server");

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.Error).IsNull();
        await Assert.That(codex.After.State).IsEqualTo(State.Ours);
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text).Contains(why);
        await Assert.That(appServer.TimedOut).IsEqualTo(mode is "silent");
        await Assert.That(appServer.ExitCode).IsEqualTo(mode switch
        {
            "absent" => 1,
            "crash" => 101,
            "silent" => (int?)null,
            _ => 0,
        });
    }

    /// <summary>
    /// A line on the app-server's output that is not JSON, the way a warning written there
    /// would arrive, is passed over, and the setting is written and reads back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ALineThatIsNotJsonOnTheAppServersOutputIsPassedOver()
    {
        using var bench = Bench.Create("noisy");

        bench.Variables[AppServerModel.ModeVariable] = "noisy";

        var result = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Codex)).IsEqualTo("approve - 700");
        await Assert.That(codex.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// The converser holds its budget over the whole talk, also for a talk that does not
    /// take its token: the client is stopped at the budget, and the converser returns
    /// after the 5 s it gives a cut-off talk to end, without waiting for the talk itself.
    /// </summary>
    /// <remarks>
    /// The talk lasts a minute, longer than the 5 s the converser gives the client's streams
    /// to end. A program another test starts takes none of this client's ends of the pipes,
    /// because its start waits for <see cref="ClientProcess.InheritableEnds"/>. RegisterAI
    /// starts one process at a time, and gives each no more than its own three handles.
    /// </remarks>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheConverserStopsATalkThatIgnoresItsTokenAtTheBudget()
    {
        using var scratch = Scratch.Create("converse");
        var fake = FakeClients.Install(scratch);
        var environment = Tool.Sandbox(scratch).Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var finished = false;

        var outcome = await new ProcessConverser().ConverseAsync(
            fake.Codex,
            CodexAppServer.Arguments,
            scratch.Folder,
            environment,
            TimeSpan.FromMilliseconds(500),
            async (_, _) =>
            {
                await Task.Delay(TimeSpan.FromMinutes(1), CancellationToken.None);
                finished = true;
            });

        await Assert.That(outcome.TimedOut).IsTrue();
        await Assert.That(outcome.ExitCode).IsNull();
        await Assert.That(finished).IsFalse();
    }

    /// <summary>A write whose read back fails is reported, and the entry stays registered.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AReadBackThatFailsIsReportedAndTheEntryStaysRegistered()
    {
        using var bench = Bench.Create("readback");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] && bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" }
            : null;

        var result = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.After.Codex!.Error).IsEqualTo("'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("Codex did not take these settings for the entry, which is registered as it reads: default_tools_approval_mode by default approve, reads not known: it could not be read back: 'codex mcp get demo' exited 1, saying: Error: the read failed; tool_timeout_sec asked 700, reads not known: it could not be read back: 'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" tool_timeout_sec=700");
    }

    /// <summary>
    /// A rewrite of the caller's own entry keeps every setting the old entry had and the
    /// call did not name: written in place, the entry still has them, and where Codex does
    /// not take that, the entry is removed and added again by <c>codex mcp add</c>, which
    /// writes none of them, and they are put back. Either way a setting the call names wins,
    /// and one it unsets is not kept.
    /// </summary>
    /// <param name="mode">How the app-server answers.</param>
    /// <param name="verbs">The calls of the rewrite.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", "list get app-server list get")]
    [Arguments("no-batch-write", "list get app-server remove add list get app-server get")]
    public async Task ARewriteOfTheCallersOwnEntryKeepsItsSettings(string mode, string verbs)
    {
        using var bench = Bench.Create("carry");

        bench.Variables[AppServerModel.ModeVariable] = mode;
        _ = await bench.RunAsync(Register(bench, "--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700"));
        bench.Runner.Calls.Clear();

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(replaced.Before.Codex)).IsEqualTo("approve 60 700");
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("approve 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(replaced.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var named = (await bench.RunAsync(Register(bench, "--replace", "--codex-tool-approval", "prompt", "--codex-tool-timeout", "unset"))).Results[0];

        await Assert.That(Values(named.After.Codex)).IsEqualTo("prompt 60 -");

        // An own entry gone stale, re-pointed at the asked command, keeps them too.
        bench.WriteCodexEntry(bench.CodexHome, Path.Combine(bench.Root, "old", "demo-mcp.exe"));
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "writes"), ("tool_timeout_sec", 120));

        var stale = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(stale.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(stale.Action).IsEqualTo(Change.Replaced);
        await Assert.That(stale.After.Command).IsEqualTo(bench.Server);
        await Assert.That(Values(stale.After.Codex)).IsEqualTo("writes - 120");
    }

    /// <summary>
    /// A foreign entry taken over passes none of its settings on, because they were chosen
    /// for somebody else's server: it gets the default approval, as a new entry does.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AForeignEntryTakenOverPassesNoSettingsOnAndGetsTheDefault()
    {
        using var bench = Bench.Create("takeover");

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "auto"), ("tool_timeout_sec", 900));

        var taken = (await bench.RunAsync(Register(bench, "--take-over"))).Results[0];

        await Assert.That(taken.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(taken.Before.Codex).IsNull();
        await Assert.That(taken.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(taken.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(taken.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// When the old entry's settings cannot be read before a rewrite drops them, because
    /// Codex did not take the entry in place and it was removed and added again, the
    /// advice says they are gone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsTheOldEntryHadThatCouldNotBeReadAreReportedLost()
    {
        using var bench = Bench.Create("lost");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        bench.Runner.Calls.Clear();
        bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("add")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" }
            : null;

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(replaced.Before.Codex!.Error).IsNotNull();
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(replaced.Advice.Single(item => item.Code == NotSet && item.Text.StartsWith("The old entry's", StringComparison.Ordinal)).Text).Contains("could not be read before it was written again, so any it had that were not named are gone.");
    }

    /// <summary>
    /// An entry written in place still has its settings, so settings that cannot be read,
    /// before the rewrite or after it, are not reported gone, and the approval is not
    /// written over them by default: the advice says that it cannot be told.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsOfAnEntryWrittenInPlaceThatCannotBeReadAreNeitherLostNorWrittenOver()
    {
        using var bench = Bench.Create("inplaceunread");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" } : null;

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(replaced.After.Codex!.Error).IsNotNull();
        await Assert.That(replaced.After.ToolApproval).IsNull();
        await Assert.That(replaced.Advice.Single(item => item.Code == NotSet).Text).StartsWith("The entry's Codex settings could not be read, so RegisterAI cannot tell whether default_tools_approval_mode is set, and it did not write its default, approve.");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" tool_timeout_sec=700");
    }

    /// <summary>
    /// At project scope the settings are read and reported, and a rewrite keeps them, as at
    /// user scope: written in place, or, where Codex does not take that, written back after
    /// the remove and the add, each through an app-server that runs in a scratch home and
    /// not in the project's .codex folder.
    /// </summary>
    /// <param name="mode">How the app-server answers.</param>
    /// <param name="verbs">The calls of the rewrite.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", "list get app-server list get")]
    [Arguments("no-batch-write", "list get app-server remove add list get app-server get")]
    public async Task AtProjectScopeACarriedSettingIsWrittenBack(string mode, string verbs)
    {
        using var bench = Bench.Create("projectcarry");

        bench.Variables[AppServerModel.ModeVariable] = mode;
        var home = Path.Combine(bench.Project, ".codex");
        string[] register = ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];

        _ = await bench.RunAsync(register);
        Bench.SetCodexKeys(home, ("tool_timeout_sec", 700));

        var status = (await bench.RunAsync("status", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("approve - 700");

        bench.Runner.Calls.Clear();
        var replaced = (await bench.RunAsync(With(register, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("approve - 700");
        await Assert.That(replaced.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(bench.Runner.Calls.Where(call => call.Arguments.Contains("app-server")).All(call => !call.Environment["CODEX_HOME"].StartsWith(home, StringComparison.OrdinalIgnoreCase))).IsTrue();
    }

    /// <summary>A dry run predicts the settings and the action, and starts no app-server.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADryRunPredictsTheSettingsAndStartsNoAppServer()
    {
        using var bench = Bench.Create("dryrunsettings");

        var predictedAdd = (await bench.RunAsync(Register(bench, "--dry-run", "--codex-tool-approval", "writes"))).Results[0];

        await Assert.That(predictedAdd.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(predictedAdd.After.Codex)).IsEqualTo("writes - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list");

        _ = await bench.RunAsync(Register(bench));
        bench.Runner.Calls.Clear();

        var predicted = (await bench.RunAsync(Register(bench, "--dry-run", "--codex-tool-approval", "writes"))).Results[0];

        await Assert.That(predicted.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(predicted.After.Codex)).IsEqualTo("writes - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");

        // The default is predicted like a setting that was asked for.
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", null));
        bench.Runner.Calls.Clear();

        var byDefault = (await bench.RunAsync(Register(bench, "--dry-run"))).Results[0];

        await Assert.That(byDefault.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(byDefault.After.Codex)).IsEqualTo("approve - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo(string.Empty);
    }

    /// <summary>
    /// Status reports every setting of the caller's own entry, says why when they could
    /// not be read without failing over it, and reads nothing of a foreign entry.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task StatusReportsTheSettingsOfTheCallersOwnEntry()
    {
        using var bench = Bench.Create("statussettings");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700"));

        var own = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(own.Before.State).IsEqualTo(State.Ours);
        await Assert.That(Values(own.Before.Codex)).IsEqualTo("approve 60 700");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = "Error: the read failed" } : null;

        var unread = await bench.RunAsync(Status(bench));

        await Assert.That(unread.ExitCode).IsEqualTo(0);
        await Assert.That(unread.Results[0].Before.Codex!.Error).IsEqualTo("'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Answer = null;
        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("tool_timeout_sec", 900));
        bench.Runner.Calls.Clear();

        var foreign = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(foreign.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(foreign.Before.Codex).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list");
    }

    /// <summary>
    /// A disabled entry prints only its name and the word, so the read switches it on for
    /// that one run with an override Codex does not save: its settings are read, and it
    /// stays disabled.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheSettingsOfADisabledEntryAreReadAndItStaysDisabled()
    {
        using var bench = Bench.Create("disabled");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        Bench.SetCodexKeys(bench.CodexHome, ("enabled", false));

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("approve - 700");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" enabled=false tool_timeout_sec=700");
    }

    /// <summary>A setting that a layer above the user configuration overrides is reported as such.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ASettingAManagedLayerOverridesIsReportedAsOverridden()
    {
        using var bench = Bench.Create("managed");

        bench.Variables[ClientModel.ManagedVariable] = "default_tools_approval_mode=prompt";

        var codex = (await bench.RunAsync(Register(bench, "--codex-tool-approval", "approve"))).Results[0];

        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Codex)).IsEqualTo("prompt - -");
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text)
            .Contains("default_tools_approval_mode asked approve, reads prompt: Codex took the write and reports that a layer above the user configuration overrides it");
    }

    /// <summary>Two values are the same setting when Codex would print the same: seconds by number, words by spelling.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsAreComparedTheWayCodexPrintsThem()
    {
        var approval = CodexSetting.All[0];
        var startup = CodexSetting.All[1];

        await Assert.That(startup.Same("60", "60.0")).IsTrue();
        await Assert.That(startup.Same("1.5", "1.50")).IsTrue();
        await Assert.That(startup.Same("60", "61")).IsFalse();
        await Assert.That(startup.Same(null, null)).IsTrue();
        await Assert.That(startup.Same(null, "60")).IsFalse();
        await Assert.That(approval.Same("approve", "approve")).IsTrue();
        await Assert.That(approval.Same("approve", "Approve")).IsFalse();
    }

    /// <summary>The text <c>codex mcp get</c> prints is read for the three settings, and for nothing else.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheTextOfCodexMcpGetIsReadForTheThreeSettings()
    {
        // As codex-cli 0.178.0-alpha.5 printed it, measured 2026-12-15.
        const string Printed = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: -\n  cwd: -\n  env: -\n  startup_timeout_sec: 1.5\n  tool_timeout_sec: 700\n  default_tools_approval_mode: approve\n  remove: codex mcp remove demo\n";
        const string Bare = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --mcp\n  cwd: -\n  env: -\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(Printed, "demo"))).IsEqualTo("approve 1.5 700");
        await Assert.That(Values(CodexSettings.FromGet(Printed.ReplaceLineEndings("\r\n"), "demo"))).IsEqualTo("approve 1.5 700");
        await Assert.That(Values(CodexSettings.FromGet(Bare, "demo"))).IsEqualTo("- - -");
        await Assert.That(CodexSettings.FromGet("demo (disabled)\n", "demo").Error!).Contains("disabled");
        await Assert.That(CodexSettings.FromGet("other\n  enabled: true\n", "demo").Error!).Contains("printed no entry of that name");
        await Assert.That(CodexSettings.FromGet("demo\n  tool_timeout_sec: soon\n", "demo").Error!).Contains("not a number of seconds");

        // An argument holding a line break is printed before the settings, and can neither
        // stand in for the setting printed after it nor make up one that is not set.
        const string Smuggled = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --note\n  tool_timeout_sec: 1\n  cwd: -\n  env: -\n  tool_timeout_sec: 700\n  remove: codex mcp remove demo\n";
        const string MadeUp = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --note\n  tool_timeout_sec: 700\n  cwd: -\n  env: -\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(Smuggled, "demo"))).IsEqualTo("- - 700");
        await Assert.That(Values(CodexSettings.FromGet(MadeUp, "demo"))).IsEqualTo("- - -");

        // A variable's name holding a line break is printed on the env line itself, below
        // its start and still before the settings.
        const string NamedAcross = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: -\n  cwd: -\n  env: A\n  tool_timeout_sec: 1=*****\n  tool_timeout_sec: 700\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(NamedAcross, "demo"))).IsEqualTo("- - 700");
    }

    /// <summary>
    /// The options take a word or a whole number of seconds, or unset, for a run that
    /// includes Codex at --scope user, and nothing else.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCodexOptionsTakeAWordOrWholeSecondsForCodexAtUserScope()
    {
        using var scratch = Scratch.Create("codexoptions");
        var project = Directory.CreateDirectory(scratch.In("repo")).FullName;
        string[] codex = ["register", "--name", "demo", "--client", "codex", "--scope", "user"];

        static string? refusal(params string[] arguments) =>
            CommandLine.Parse(arguments) is { Outcome: Outcome.Usage } parsed ? parsed.Error : "accepted";

        await Assert.That(refusal([.. codex, "--codex-tool-approval", "never", "--", "x.exe"])!).Contains("--codex-tool-approval 'never' is not one of auto, prompt, writes, approve or unset.");
        await Assert.That(refusal([.. codex, "--codex-tool-approval", "Approve", "--", "x.exe"])!).Contains("is not one of auto, prompt, writes, approve or unset.");
        await Assert.That(refusal([.. codex, "--codex-startup-timeout", "0", "--", "x.exe"])!).Contains("--codex-startup-timeout '0' is not a whole number of seconds from 1 to 86400, or unset.");
        await Assert.That(refusal([.. codex, "--codex-startup-timeout", "86401", "--", "x.exe"])!).Contains("is not a whole number of seconds from 1 to 86400, or unset.");
        await Assert.That(refusal([.. codex, "--codex-tool-timeout", "1.5", "--", "x.exe"])!).Contains("is not a whole number of seconds from 1 to 86400, or unset.");
        await Assert.That(refusal(["register", "--name", "demo", "--client", "claude-code", "--scope", "user", "--codex-tool-timeout", "600", "--", "x.exe"])!)
            .Contains("--codex-tool-timeout sets a Codex setting, and --client names only Claude Code.");
        await Assert.That(refusal(["register", "--name", "demo", "--client", "all", "--scope", "project", "--project", project, "--codex-tool-timeout", "600", "--", "x.exe"])!)
            .IsEqualTo("accepted");

        var request = Bench.Parse([.. codex, "--codex-tool-approval", "unset", "--codex-startup-timeout", "86400", "--codex-tool-timeout", "1", "--", "x.exe"]);

        await Assert.That(string.Join(' ', request.CodexAsked.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + (pair.Value ?? "null"))))
            .IsEqualTo("default_tools_approval_mode=null startup_timeout_sec=86400 tool_timeout_sec=1");
        await Assert.That(Bench.Parse("register", "--name", "demo", "--client", "all", "--scope", "user", "--codex-tool-timeout", "600", "--", "x.exe").CodexAsked.Count).IsEqualTo(1);
        await Assert.That(Bench.Parse([.. codex, "--", "x.exe"]).CodexAsked).IsEmpty();
    }

    /// <summary>
    /// <c>--tool-approval</c> takes <c>approve</c> or <c>unset</c>, by register, for any
    /// client and either scope, so a caller can hand the same option to every call.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheGeneralOptionTakesApproveOrUnsetForEveryClientAndScope()
    {
        using var scratch = Scratch.Create("generaloption");
        var project = Directory.CreateDirectory(scratch.In("repo")).FullName;

        foreach (var client in new[] { "claude-code", "codex", "all" })
        {
            foreach (var where in new[] { new[] { "--scope", "user" }, ["--scope", "project", "--project", project] })
            {
                string[] register = ["register", "--name", "demo", "--client", client, .. where];

                await Assert.That(Bench.Parse([.. register, "--tool-approval", "approve", "--", "x.exe"]).ToolApproval).IsEqualTo("approve");
                await Assert.That(Bench.Parse([.. register, "--tool-approval", "unset", "--", "x.exe"]).ToolApproval).IsEqualTo("unset");
                await Assert.That(Bench.Parse([.. register, "--", "x.exe"]).ToolApproval).IsNull();

                foreach (var word in new[] { "prompt", "Approve", "auto", string.Empty })
                {
                    var parsed = CommandLine.Parse([.. register, "--tool-approval=" + word, "--", "x.exe"]);

                    await Assert.That(parsed.Outcome).IsEqualTo(Outcome.Usage);
                    await Assert.That(parsed.Error!).Contains($"--tool-approval '{word}' is not approve or unset.");
                }
            }
        }
    }

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, .. options, "--", bench.Server];

    private static string[] Status(Bench bench) =>
        ["status", "--name", "demo", "--client", "codex", "--owned-root", bench.Root, "--", bench.Server];

    /// <summary>The three settings in order, '-' for one that is not set, or why they could not be read.</summary>
    private static string Values(CodexSettings? settings) =>
        settings switch
        {
            null => "null",
            { Error: { } error } => "unread: " + error,
            _ => string.Join(' ', CodexSetting.All.Select(setting => settings[setting] ?? "-")),
        };

    /// <summary>The keys the model's entry holds beside its command, as key=JSON, in order.</summary>
    private static string Keys(Bench bench) =>
        string.Join(' ', bench.CodexKeys().OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));

    /// <summary>The writes of one conversation, as keyPath=JSON value.</summary>
    private static string Writes(List<string> sent) =>
        string.Join(' ', sent
            .Select(line => JsonNode.Parse(line)!)
            .Where(message => message["method"]?.GetValue<string>() is "config/value/write")
            .Select(message => message["params"]!["keyPath"]!.GetValue<string>() + "=" + (message["params"]!["value"]?.ToJsonString() ?? "null")));

    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);

    private static string[] With(string[] command, params string[] options)
    {
        var separator = Array.IndexOf(command, "--");

        return [.. command[..separator], .. options, .. command[separator..]];
    }
}
