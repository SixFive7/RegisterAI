// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The approval and the two time limits that register writes through codex app-server and reads back with codex mcp get.</summary>
internal sealed class CodexSettingsTests
{
    private const string NotSet = "settings-not-set";

    [Test]
    public async Task EachSettingIsSetChangedClearedAndLeftAlone()
    {
        using var bench = Bench.Create("settings");

        var added = (await bench.RunAsync(Register(bench, "--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700"))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(added.After.Held)).IsEqualTo("approve 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list add list get app-server get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" startup_timeout_sec=60 tool_timeout_sec=700");
        await Assert.That(added.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        // The older startup key is taken out with every write of the newer one.
        var sent = bench.Runner.Conversations[0].Select(line => JsonNode.Parse(line)!).ToList();

        await Assert.That(sent[0]["method"]!.GetValue<string>()).IsEqualTo("initialize");
        await Assert.That(sent[1].ToJsonString()).IsEqualTo("{\"method\":\"initialized\"}");
        await Assert.That(sent.Skip(2).All(message => message["params"]!["mergeStrategy"]!.GetValue<string>() is "replace")).IsTrue();
        await Assert.That(string.Join(' ', sent.Select(message => message["id"]?.ToJsonString() ?? "-"))).IsEqualTo("0 - 1 2 3 4");
        await Assert.That(Writes(bench.Runner.Conversations[0])).IsEqualTo(
            "mcp_servers.demo.default_tools_approval_mode=\"approve\" mcp_servers.demo.startup_timeout_sec=60 mcp_servers.demo.startup_timeout_ms=null mcp_servers.demo.tool_timeout_sec=700");

        bench.Runner.Calls.Clear();
        var changed = await bench.RunAsync(Register(bench, "--tool-approval", "prompt"));

        await Assert.That(changed.ExitCode).IsEqualTo(0);
        await Assert.That(changed.Results[0].Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(changed.Results[0].After.Held)).IsEqualTo("prompt 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server get");
        await Assert.That(Writes(bench.Runner.Conversations[^1])).IsEqualTo("mcp_servers.demo.default_tools_approval_mode=\"prompt\"");
        await Assert.That(changed.Results[0].Advice.Select(item => item.Code)).IsEquivalentTo(["restart-session"]);
        await Assert.That(changed.Results[0].Said!).Contains("config/value/write mcp_servers.demo.default_tools_approval_mode = prompt: ok");

        bench.Runner.Calls.Clear();
        var cleared = (await bench.RunAsync(Register(bench, "--startup-timeout", "unset"))).Results[0];

        await Assert.That(cleared.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(cleared.After.Held)).IsEqualTo("prompt - 700");
        await Assert.That(Writes(bench.Runner.Conversations[^1])).IsEqualTo("mcp_servers.demo.startup_timeout_sec=null mcp_servers.demo.startup_timeout_ms=null");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\" tool_timeout_sec=700");

        bench.Runner.Calls.Clear();
        var alone = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(alone.Action).IsEqualTo(Change.None);
        await Assert.That(Values(alone.After.Held)).IsEqualTo("prompt - 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
    }

    /// <summary>An approval mode that the entry has stays, also across a rewrite.</summary>
    [Test]
    public async Task EveryToolIsApprovedByDefaultWhereTheEntryHasNoApprovalMode()
    {
        using var bench = Bench.Create("bydefault");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(added.After.Held)).IsEqualTo("approve - -");
        await Assert.That(Writes(bench.Runner.Conversations[0])).IsEqualTo("mcp_servers.demo.default_tools_approval_mode=\"approve\"");
        await Assert.That(added.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        bench.Runner.Calls.Clear();
        var again = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");

        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", null), ("tool_timeout_sec", 700));

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(kept.After.Held)).IsEqualTo("approve - 700");
        await Assert.That(kept.Advice.Select(item => item.Code)).IsEquivalentTo(["restart-session"]);

        foreach (var mode in new[] { "auto", "prompt", "writes" })
        {
            Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", mode));

            var chosen = (await bench.RunAsync(Register(bench))).Results[0];
            var rewritten = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

            await Assert.That(chosen.Action).IsEqualTo(Change.None);
            await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
            await Assert.That(Values(rewritten.After.Held)).IsEqualTo(mode + " - 700");
        }
    }

    /// <summary>The default could replace a mode that a person chose. A setting that the call names is written all the same.</summary>
    [Test]
    public async Task TheDefaultIsNotWrittenOverAKeptEntryWhoseSettingsCannotBeRead()
    {
        using var bench = Bench.Create("unreaddefault");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "prompt"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = string.Empty }
            : null;

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\"");
        await Assert.That(kept.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("RegisterAI could not read in Codex how the server's tools are approved, so it left that as it was. 'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Calls.Clear();

        var named = (await bench.RunAsync(Register(bench, "--tool-timeout", "700"))).Results[0];

        await Assert.That(named.Action).IsEqualTo(Change.Updated);
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\" tool_timeout_sec=700");
        await Assert.That(named.Advice.Single(item => item.Code == NotSet).Text).Contains("so it left that as it was.");
    }

    /// <summary>A managed layer, such as an organisation's configuration, goes before the user's own.</summary>
    [Test]
    public async Task TheDefaultIsNotWrittenUnderAModeAManagedLayerGives()
    {
        using var bench = Bench.Create("manageddefault");

        bench.Variables[CodexModel.ManagedVariable] = "default_tools_approval_mode=prompt";

        var codex = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Held)).IsEqualTo("prompt - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(codex.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>Any other mode is a person's choice, so unset leaves it, also across a rewrite.</summary>
    [Test]
    public async Task TheGeneralOptionApprovesAndTakesOnlyAnApprovalAway()
    {
        using var bench = Bench.Create("general");

        var fresh = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(fresh.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(fresh.After.Held)).IsEqualTo("- - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(fresh.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var approved = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(approved.After.Held)).IsEqualTo("approve - -");

        var removed = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(removed.After.Held)).IsEqualTo("- - -");
        await Assert.That(Keys(bench)).IsEqualTo(string.Empty);

        foreach (var mode in new[] { "auto", "prompt", "writes" })
        {
            Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", mode));

            var chosen = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];
            var rewritten = (await bench.RunAsync(Register(bench, "--replace", "--tool-approval", "unset"))).Results[0];

            await Assert.That(chosen.Action).IsEqualTo(Change.None);
            await Assert.That(Values(chosen.After.Held)).IsEqualTo(mode + " - -");
            await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
            await Assert.That(Values(rewritten.After.Held)).IsEqualTo(mode + " - -");
        }

        // An approve that is asked for does replace a person's mode.
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "prompt"));

        var over = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(over.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(over.After.Held)).IsEqualTo("approve - -");

        var gone = (await bench.RunAsync(Register(bench, "--replace", "--tool-approval", "unset"))).Results[0];

        await Assert.That(gone.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(gone.After.Held)).IsEqualTo("- - -");
        await Assert.That(gone.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>An unset leaves such a word, so only an approve and then an unset leave the entry without one.</summary>
    [Test]
    public async Task AWordOfCodexsOwnIsWrittenOverWhateverTheEntryHas()
    {
        using var bench = Bench.Create("ownword");

        foreach (var (word, reads) in new[] { ("prompt", "prompt"), ("writes", "writes"), ("auto", "auto"), ("unset", "auto"), ("approve", "approve"), ("writes", "writes"), ("approve", "approve"), ("unset", "-") })
        {
            var run = await bench.RunAsync(Register(bench, "--tool-approval", word));

            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(Values(run.Results[0].After.Held)).IsEqualTo(reads + " - -");
            await Assert.That(run.Results[0].Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        }
    }

    [Test]
    public async Task ForClaudeCodeTheGeneralOptionSetsTheApproval()
    {
        using var bench = Bench.Create("generalclaude");

        foreach (var mode in new[] { "approve", "unset" })
        {
            bench.Runner.Calls.Clear();

            var run = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--replace", "--tool-approval", mode, "--", bench.Server);
            var result = run.Results[0];

            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(result.Action).IsEqualTo(mode is "approve" ? Change.Added : Change.Replaced);
            await Assert.That(result.After.Held.ToolApproval).IsEqualTo(mode is "approve" ? "approve" : "none");
            await Assert.That((await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("mcp__demo__*", StringComparison.Ordinal)).IsEqualTo(mode is "approve");
            await Assert.That(result.Error).IsNull();
            await Assert.That(result.Advice.Select(item => item.Code)).IsEquivalentTo(["restart-session"]);
            await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        }
    }

    /// <summary>An unset takes out an approval and nothing else, so it writes nothing while the present mode is not known.</summary>
    [Test]
    public async Task WhereTheSettingsCannotBeReadTheGeneralUnsetWritesNothingAndApproveIsWritten()
    {
        using var bench = Bench.Create("generalunread");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "prompt"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = string.Empty }
            : null;

        var unset = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.None);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"prompt\"");
        await Assert.That(unset.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("RegisterAI could not read in Codex how the server's tools are approved, so it left that as it was. 'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Calls.Clear();

        var approve = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approve.Action).IsEqualTo(Change.Updated);
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(approve.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// An entry without an approval says none. The word is null where there is no entry, where it is somebody
    /// else's and where its settings could not be read.
    /// </summary>
    [Test]
    public async Task EachEntrySaysInOneWordHowItsToolsAreApproved()
    {
        using var bench = Bench.Create("oneword");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Before.Held.ToolApproval).IsNull();
        await Assert.That(added.After.Held.ToolApproval).IsEqualTo("approve");

        var asked = (await bench.RunAsync(Register(bench, "--tool-approval", "prompt"))).Results[0];

        await Assert.That(asked.Before.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(asked.After.Held.ToolApproval).IsEqualTo("prompt");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "approve"));
        var none = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(none.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.Held.ToolApproval).IsEqualTo("none");

        await Assert.That((await bench.RunAsync(Register(bench, "--dry-run"))).Results[0].After.Held.ToolApproval).IsEqualTo("approve");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = string.Empty } : null;

        var unread = (await bench.RunAsync(Status(bench))).Results[0];
        var predicted = (await bench.RunAsync(Register(bench, "--dry-run", "--tool-timeout", "700"))).Results[0];

        await Assert.That(unread.Before.Held.ToolApproval).IsNull();
        await Assert.That(predicted.Action).IsEqualTo(Change.Updated);
        await Assert.That(predicted.After.Held.ToolApproval).IsNull();

        bench.Runner.Answer = null;

        var removed = (await bench.RunAsync("unregister", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root)).Results[0];

        await Assert.That(removed.Before.Held.ToolApproval).IsNull();
        await Assert.That(removed.After.Held.ToolApproval).IsNull();

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "approve"));

        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.Held.ToolApproval).IsNull();
    }

    /// <summary>
    /// The git that Codex starts to fetch its plugins can keep the app-server's output open. The folder .tmp in the
    /// home would show that the fetch had begun.
    /// </summary>
    [Test]
    public async Task TheAppServerIsStartedWithPluginsSwitchedOffSoItsPluginSyncNeverStarts()
    {
        using var bench = Bench.Create("settings-plugins");

        var added = (await bench.RunAsync(Register(bench, "--tool-timeout", "700"))).Results[0];
        var appServer = bench.Runner.Calls.Single(call => CodexModel.Overrides(call.Arguments).Command is ["app-server", ..]);

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(string.Join(' ', appServer.Arguments)).IsEqualTo("-c features.plugins=false app-server");
        await Assert.That(Directory.Exists(Path.Combine(bench.CodexHome, ".tmp"))).IsFalse();
    }

    [Test]
    public async Task NothingIsWrittenWhenEverySettingAlreadyReadsAsAsked()
    {
        using var bench = Bench.Create("nowrite");
        var asked = Register(bench, "--tool-approval", "writes", "--startup-timeout", "20", "--tool-timeout", "3600");

        _ = await bench.RunAsync(asked);
        bench.Runner.Calls.Clear();

        var again = (await bench.RunAsync(asked)).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(bench.Runner.Conversations.Count).IsEqualTo(1);
        await Assert.That(again.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(again.Said).IsNull();
    }

    /// <summary>Codex reads startup_timeout_ms when startup_timeout_sec is not set, so a write that left it there would bring the old value back.</summary>
    [Test]
    public async Task TheOlderStartupKeyIsReadAndRemovedWithTheNewerOne()
    {
        using var bench = Bench.Create("legacy");

        _ = await bench.RunAsync(Register(bench));
        Bench.SetCodexKeys(bench.CodexHome, ("startup_timeout_ms", 20000));

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(Values(status.Before.Held)).IsEqualTo("approve 20 -");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--startup-timeout", "20"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");

        var cleared = (await bench.RunAsync(Register(bench, "--startup-timeout", "unset"))).Results[0];

        await Assert.That(cleared.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(cleared.After.Held)).IsEqualTo("approve - -");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");
    }

    /// <summary>Codex 0.103 and older do not know default_tools_approval_mode: they take the write and never show the key.</summary>
    [Test]
    public async Task ACodexThatDoesNotKnowAKeyKeepsItsEntryAndGetsTheAdvice()
    {
        using var bench = Bench.Create("oldcodex");
        var asked = Register(bench, "--tool-approval", "approve", "--tool-timeout", "700");

        bench.Variables[CodexModel.LacksVariable] = "default_tools_approval_mode";

        var result = await bench.RunAsync(asked);
        var codex = result.Results[0];

        var advice = codex.Advice.Single(item => item.Code == NotSet);

        await Assert.That(result.ExitCode).IsEqualTo(6);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.Error).IsEqualTo(advice.Text);
        await Assert.That(codex.After.State).IsEqualTo(State.Ours);
        await Assert.That(Values(codex.After.Held)).IsEqualTo("- - 700");

        await Assert.That(advice.Text).Contains("default_tools_approval_mode should be approve and is not set: Codex took the write and does not show it afterwards");
        await Assert.That(advice.Text).DoesNotContain("tool_timeout_sec");

        var again = (await bench.RunAsync(asked)).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.None);
        await Assert.That(again.Advice.Select(item => item.Code)).Contains(NotSet);
    }

    [Test]
    [Arguments("absent", "tool_timeout_sec should be 700 and is not set: 'codex app-server' exited 1, saying: Error: stdin is not a terminal")]
    [Arguments("no-value-write", "tool_timeout_sec should be 700 and is not set: Codex refused the write: Invalid request: unknown variant `config/value/write`")]
    [Arguments("crash", "tool_timeout_sec should be 700 and is not set: 'codex app-server' exited 101, and it ended its output after answering 0 of 2 writes, saying: thread 'main' panicked")]
    [Arguments("refuse-initialize", "tool_timeout_sec should be 700 and is not set: 'codex app-server' exited 0, and it refused initialize: This client is not supported, saying: The client was refused.")]
    [Arguments("silent", "tool_timeout_sec should be 700 and is not known: 'codex app-server' did not answer in time and was stopped")]
    public async Task AnAppServerThatCannotWriteKeepsTheEntryAndSaysWhy(string mode, string why)
    {
        using var bench = Bench.Create("appserver");

        bench.Variables[AppServerModel.ModeVariable] = mode;

        // A write starts only while 3 s are left, or half of --timeout when that is less. So 10 s leaves 7 s for
        // the calls before it. The silent app-server uses up the whole 10 s.
        var result = await bench.RunAsync(Register(bench, "--tool-timeout", "700", "--timeout", "10"));
        var codex = result.Results[0];
        var appServer = codex.Ran.Single(ran => ran.Argv[^1] is "app-server");

        await Assert.That(result.ExitCode).IsEqualTo(6);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.Error!).Contains(why);
        await Assert.That(codex.After.State).IsEqualTo(State.Ours);
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text).IsEqualTo(codex.Error);
        await Assert.That(appServer.TimedOut).IsEqualTo(mode is "silent");
        await Assert.That(appServer.ExitCode).IsEqualTo(mode switch
        {
            "absent" => 1,
            "crash" => 101,
            "silent" => (int?)null,
            _ => 0,
        });
    }

    [Test]
    public async Task ALineThatIsNotJsonOnTheAppServersOutputIsPassedOver()
    {
        using var bench = Bench.Create("noisy");

        bench.Variables[AppServerModel.ModeVariable] = "noisy";

        var result = await bench.RunAsync(Register(bench, "--tool-timeout", "700"));
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Held)).IsEqualTo("approve - 700");
        await Assert.That(codex.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// The talk goes on for a minute and takes no notice of its token. The converser waits 5 s for it after the
    /// budget, and then returns without it.
    /// </summary>
    [Test]
    public async Task TheConverserStopsATalkThatIgnoresItsTokenAtTheBudget()
    {
        using var scratch = Scratch.Create("converse");
        var fake = FakeHarnesses.Install(scratch);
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

    /// <summary>What Codex left behind holds both its pipes. The 5 s that the converser waits for that are for the two together.</summary>
    [Test]
    public async Task TheConverserWaitsOnceForWhatIsHeld()
    {
        using var scratch = Scratch.Create("converse-held");
        var fake = FakeHarnesses.Install(scratch);
        var environment = Tool.Sandbox(scratch).Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var left = scratch.In("left-behind.json");
        environment[StandIn.Variable] = $"app-server|{left}|holding";
        var watch = Stopwatch.StartNew();

        var talking = new ProcessConverser().ConverseAsync(fake.Codex, CodexAppServer.Arguments, scratch.Folder, environment, Tool.Budget, (_, _) => Task.CompletedTask);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fake.Codex);
        var outcome = await talking;

        await Assert.That(outcome.ExitCode).IsEqualTo(0);
        await Assert.That(watch.Elapsed).IsLessThan(2 * HarnessProcess.AfterTheEnd);
    }

    /// <summary>Codex's message ends in a full stop, and the error has that only once.</summary>
    [Test]
    public async Task AReadBackThatFailsIsReportedAndTheEntryStaysRegistered()
    {
        using var bench = Bench.Create("readback");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] && bench.Runner.Verbs.Contains("app-server")
            ? new RunOutcome(1, "Error: the read failed.", false, null) { Printed = string.Empty }
            : null;

        var result = await bench.RunAsync(Register(bench, "--tool-timeout", "700"));
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(6);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.After.Held.Settings!.Error).IsEqualTo("'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text).IsEqualTo(codex.Error);
        await Assert.That(codex.Error)
            .IsEqualTo("RegisterAI could not confirm these settings for the entry: default_tools_approval_mode should be approve and is not known: it could not be read afterwards: 'codex mcp get demo' exited 1, saying: Error: the read failed; tool_timeout_sec should be 700 and is not known: it could not be read afterwards: 'codex mcp get demo' exited 1, saying: Error: the read failed. The server itself is registered.");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" tool_timeout_sec=700");
    }

    [Test]
    public async Task ARewriteOfTheCallersOwnEntryKeepsItsSettings()
    {
        using var bench = Bench.Create("carry");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700"));

        var predicted = (await bench.RunAsync(Register(bench, "--replace", "--dry-run", "--tool-timeout", "unset"))).Results[0];

        await Assert.That(predicted.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(predicted.After.Held)).IsEqualTo("approve 60 -");

        bench.Runner.Calls.Clear();

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(replaced.Before.Held)).IsEqualTo("approve 60 700");
        await Assert.That(Values(replaced.After.Held)).IsEqualTo("approve 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(replaced.Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var named = (await bench.RunAsync(Register(bench, "--replace", "--tool-approval", "prompt", "--tool-timeout", "unset"))).Results[0];

        await Assert.That(Values(named.After.Held)).IsEqualTo("prompt 60 -");

        // An entry whose program is gone keeps them too when it gets the new command.
        bench.WriteCodexEntry(bench.CodexHome, Path.Combine(bench.Root, "old", "demo-mcp.exe"));
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "writes"), ("tool_timeout_sec", 120));

        var stale = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(stale.Before.State).IsEqualTo(State.OursStale);
        await Assert.That(stale.Action).IsEqualTo(Change.Replaced);
        await Assert.That(stale.After.Entry!.Command).IsEqualTo(bench.Server);
        await Assert.That(Values(stale.After.Held)).IsEqualTo("writes - 120");
    }

    /// <summary>A write in place keeps the settings, so the error says that they could not be read, and not that they are gone.</summary>
    [Test]
    public async Task SettingsOfAnEntryWrittenInPlaceThatCannotBeReadAreNeitherLostNorWrittenOver()
    {
        using var bench = Bench.Create("inplaceunread");

        _ = await bench.RunAsync(Register(bench, "--tool-timeout", "700"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = string.Empty } : null;

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(replaced.After.Held.Settings!.Error).IsNotNull();
        await Assert.That(replaced.After.Held.ToolApproval).IsNull();
        await Assert.That(replaced.Advice.Single(item => item.Code == NotSet).Text).StartsWith("RegisterAI could not read in Codex how the server's tools are approved, so it left that as it was.");
        await Assert.That(replaced.Error).IsEqualTo(replaced.Advice.Single(item => item.Code == NotSet).Text);
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" tool_timeout_sec=700");
    }

    [Test]
    public async Task ADryRunPredictsTheSettingsAndStartsNoAppServer()
    {
        using var bench = Bench.Create("dryrunsettings");

        var predictedAdd = (await bench.RunAsync(Register(bench, "--dry-run", "--tool-approval", "writes"))).Results[0];

        await Assert.That(predictedAdd.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(predictedAdd.After.Held)).IsEqualTo("writes - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list");

        _ = await bench.RunAsync(Register(bench));
        bench.Runner.Calls.Clear();

        var predicted = (await bench.RunAsync(Register(bench, "--dry-run", "--tool-approval", "writes"))).Results[0];

        await Assert.That(predicted.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(predicted.After.Held)).IsEqualTo("writes - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\"");

        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", null));
        bench.Runner.Calls.Clear();

        var byDefault = (await bench.RunAsync(Register(bench, "--dry-run"))).Results[0];

        await Assert.That(byDefault.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(byDefault.After.Held)).IsEqualTo("approve - -");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo(string.Empty);
    }

    /// <summary>The settings of somebody else's entry are not read at all.</summary>
    [Test]
    public async Task StatusReportsTheSettingsOfTheCallersOwnEntry()
    {
        using var bench = Bench.Create("statussettings");

        _ = await bench.RunAsync(Register(bench, "--tool-approval", "approve", "--startup-timeout", "60", "--tool-timeout", "700"));

        var own = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(own.Before.State).IsEqualTo(State.Ours);
        await Assert.That(Values(own.Before.Held)).IsEqualTo("approve 60 700");

        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) { Printed = string.Empty } : null;

        var unread = await bench.RunAsync(Status(bench));

        await Assert.That(unread.ExitCode).IsEqualTo(6);
        await Assert.That(unread.Results[0].Error).IsEqualTo("The entry's Codex settings could not be read. 'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(unread.Results[0].Before.Held.Settings!.Error).IsEqualTo("'codex mcp get demo' exited 1, saying: Error: the read failed.");

        bench.Runner.Answer = null;
        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("tool_timeout_sec", 900));
        bench.Runner.Calls.Clear();

        var foreign = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(foreign.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(foreign.Before.Held.Settings).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list");
    }

    /// <summary>Codex prints no settings of a disabled entry, so the read switches it on for that one call, which Codex does not save.</summary>
    [Test]
    public async Task TheSettingsOfADisabledEntryAreReadAndItStaysDisabled()
    {
        using var bench = Bench.Create("disabled");

        _ = await bench.RunAsync(Register(bench, "--tool-timeout", "700"));
        Bench.SetCodexKeys(bench.CodexHome, ("enabled", false));

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(Values(status.Before.Held)).IsEqualTo("approve - 700");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--tool-timeout", "700"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo("default_tools_approval_mode=\"approve\" enabled=false tool_timeout_sec=700");
    }

    /// <summary>The advice is for the caller's own entry alone. RegisterAI reads no such switch in Claude Code, so there it is null.</summary>
    [Test]
    public async Task ASwitchedOffEntryIsShownAsSwitchedOffAndStaysSo()
    {
        const string Code = "entry-disabled";

        using var bench = Bench.Create("off");

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Before.Entry?.Enabled).IsNull();
        await Assert.That(added.After.Entry?.Enabled).IsTrue();
        await Assert.That(added.Advice.Any(item => item.Code is Code)).IsFalse();

        Bench.SetCodexKeys(bench.CodexHome, ("enabled", false));

        var status = (await bench.RunAsync(Status(bench))).Results[0];

        await Assert.That(status.Before.Entry?.Enabled).IsFalse();
        await Assert.That(status.Advice.Single(item => item.Code is Code).Text)
            .IsEqualTo($"The entry is switched off in Codex, so Codex does not start the server. To switch it on, set enabled = true for it in '{Path.Combine(bench.CodexHome, "config.toml")}'.");

        var kept = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(kept.Action).IsEqualTo(Change.None);
        await Assert.That(kept.Advice.Count(item => item.Code is Code)).IsEqualTo(1);

        var predicted = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--dry-run", "--replace", "--", bench.Server])).Results[0];

        await Assert.That(predicted.Action).IsEqualTo(Change.Replaced);
        await Assert.That(predicted.After.Entry?.Enabled).IsFalse();

        var rewritten = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--replace", "--", bench.Server])).Results[0];

        await Assert.That(rewritten.Action).IsEqualTo(Change.Replaced);
        await Assert.That(rewritten.After.Entry?.Enabled).IsFalse();
        await Assert.That(rewritten.Advice.Count(item => item.Code is Code)).IsEqualTo(1);
        await Assert.That(Keys(bench)).Contains("enabled=false");

        var foreign = (await bench.RunAsync("status", "--name", "demo", "--harness", "codex", "--owned-root", bench.Scratch.In("elsewhere"))).Results[0];

        await Assert.That(foreign.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(foreign.Before.Entry?.Enabled).IsFalse();
        await Assert.That(foreign.Advice.Any(item => item.Code is Code)).IsFalse();

        var removed = (await bench.RunAsync("unregister", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root)).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That(removed.After.Entry?.Enabled).IsNull();
        await Assert.That(removed.Advice.Any(item => item.Code is Code)).IsFalse();

        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        var claude = (await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root)).Results[0];

        await Assert.That(claude.Before.State).IsEqualTo(State.Ours);
        await Assert.That(claude.Before.Entry?.Enabled).IsNull();
    }

    /// <summary>Codex gives a reason when an organisation switched the entry off, and the word unknown counts as none.</summary>
    [Test]
    [Arguments("\"enabled\": true, \"disabled_reason\": null", true, null)]
    [Arguments("\"enabled\": false, \"disabled_reason\": null", false, null)]
    [Arguments("\"enabled\": false, \"disabled_reason\": \"unknown\"", false, null)]
    [Arguments("\"enabled\": false, \"disabled_reason\": \"requirements (MDM)\"", false, "requirements (MDM)")]
    [Arguments("\"enabled\": \"no\"", null, null)]
    [Arguments("\"other\": 1", null, null)]
    public async Task TheListSaysWhetherAnEntryIsOn(string fields, bool? enabled, string? reason)
    {
        var entry = CodexHarness.FromList("[{\"name\": \"demo\", " + fields + ", \"transport\": {\"type\": \"stdio\", \"command\": \"demo.exe\"}}]", "demo").Entry!;

        await Assert.That(entry.Enabled).IsEqualTo(enabled);
        await Assert.That(entry.DisabledReason).IsEqualTo(reason);
    }

    /// <summary>An organisation chose the other value, so it is no error.</summary>
    [Test]
    public async Task ASettingAManagedLayerOverridesIsReportedAsOverridden()
    {
        using var bench = Bench.Create("managed");

        bench.Variables[CodexModel.ManagedVariable] = "default_tools_approval_mode=prompt";

        var run = await bench.RunAsync(Register(bench, "--tool-approval", "approve", "--tool-timeout", "700"));
        var codex = run.Results[0];

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Error).IsNull();
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(Values(codex.After.Held)).IsEqualTo("prompt - 700");
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text)
            .Contains("default_tools_approval_mode should be approve and is prompt: Codex reports that a setting above the user's own, such as an organisation's, wins");

        // The error names only the setting that failed.
        bench.Variables[CodexModel.LacksVariable] = "startup_timeout_sec";

        var both = await bench.RunAsync(Register(bench, "--tool-approval", "approve", "--startup-timeout", "60"));

        await Assert.That(both.ExitCode).IsEqualTo(6);
        await Assert.That(both.Results[0].Error!).StartsWith("Codex did not take this setting for the entry: startup_timeout_sec should be 60 and is not set: ");
    }

    [Test]
    [Arguments("60.0 approve", "60 approve")]
    [Arguments("1.50 Approve", "1.5 Approve")]
    [Arguments("61 prompt", "61 prompt")]
    [Arguments("- -", " ")]
    public async Task ASettingReadsAsOneSpellingOfWhatCodexPrints(string printed, string read)
    {
        var values = printed.Split(' ');
        var held = CodexSettings.FromGet($"demo\n  env: -\n  startup_timeout_sec: {values[0]}\n  default_tools_approval_mode: {values[1]}\n", "demo");

        await Assert.That(CodexSetting.All[1].In(held) + " " + CodexSetting.All[0].In(held)).IsEqualTo(read);
    }

    [Test]
    public async Task TheTextOfCodexMcpGetIsReadForTheThreeSettings()
    {
        // As codex-cli 0.178.0-alpha.5 printed it, measured 2026-12-15.
        const string Printed = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: -\n  cwd: -\n  env: -\n  startup_timeout_sec: 1.5\n  tool_timeout_sec: 700\n  default_tools_approval_mode: approve\n  remove: codex mcp remove demo\n";
        const string Bare = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --mcp\n  cwd: -\n  env: -\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(Printed, "demo"))).IsEqualTo("approve 1.5 700");
        await Assert.That(Values(CodexSettings.FromGet(Printed.ReplaceLineEndings("\r\n"), "demo"))).IsEqualTo("approve 1.5 700");
        await Assert.That(Values(CodexSettings.FromGet(Bare, "demo"))).IsEqualTo("- - -");
        await Assert.That(CodexSettings.FromGet("demo (disabled)\n", "demo").Settings!.Error!).Contains("disabled");
        await Assert.That(CodexSettings.FromGet("other\n  enabled: true\n", "demo").Settings!.Error!).Contains("printed no entry of that name");
        await Assert.That(CodexSettings.FromGet("demo\n  tool_timeout_sec: soon\n", "demo").Settings!.Error!).Contains("not a number of seconds");

        // An argument can hold a line that looks like a setting. Codex prints the arguments before the variables,
        // and only what comes after those counts.
        const string Smuggled = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --note\n  tool_timeout_sec: 1\n  cwd: -\n  env: -\n  tool_timeout_sec: 700\n  remove: codex mcp remove demo\n";
        const string MadeUp = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: --note\n  tool_timeout_sec: 700\n  cwd: -\n  env: -\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(Smuggled, "demo"))).IsEqualTo("- - 700");
        await Assert.That(Values(CodexSettings.FromGet(MadeUp, "demo"))).IsEqualTo("- - -");

        // The name of a variable can hold such a line too. The last line of a setting counts, which is Codex's own.
        const string NamedAcross = "demo\n  enabled: true\n  transport: stdio\n  command: C:\\Apps\\Demo\\demo.exe\n  args: -\n  cwd: -\n  env: A\n  tool_timeout_sec: 1=*****\n  tool_timeout_sec: 700\n  remove: codex mcp remove demo\n";

        await Assert.That(Values(CodexSettings.FromGet(NamedAcross, "demo"))).IsEqualTo("- - 700");
    }

    [Test]
    public async Task TheTimeLimitsTakeWholeSecondsOrUnset()
    {
        string[] codex = ["register", "--name", "demo", "--harness", "codex"];

        static string? refusal(params string[] arguments) =>
            CommandLine.Parse(arguments) is { Outcome: Outcome.Usage } parsed ? parsed.Error : "accepted";

        await Assert.That(refusal([.. codex, "--startup-timeout", "0", "--", "x.exe"])!).Contains("--startup-timeout '0' is not a whole number of seconds from 1 to 86400, or unset.");
        await Assert.That(refusal([.. codex, "--startup-timeout", "86401", "--", "x.exe"])!).Contains("is not a whole number of seconds from 1 to 86400, or unset.");
        await Assert.That(refusal([.. codex, "--tool-timeout", "1.5", "--", "x.exe"])!).Contains("is not a whole number of seconds from 1 to 86400, or unset.");

        var request = Bench.Parse([.. codex, "--startup-timeout", "86400", "--tool-timeout", "unset", "--", "x.exe"]);

        await Assert.That(string.Join(' ', request.Settings.OrderBy(pair => pair.Key).Select(pair => pair.Key + "=" + (pair.Value?.ToString(CultureInfo.InvariantCulture) ?? "null"))))
            .IsEqualTo("StartupTimeout=86400 ToolTimeout=null");
        await Assert.That(Bench.Parse([.. codex, "--", "x.exe"]).Settings).IsEmpty();
    }

    /// <summary>A call for all harnesses is refused for a word that Claude Code does not have. A time limit goes to the harnesses that have one.</summary>
    [Test]
    public async Task WhatOneOfTheHarnessesDoesNotHaveIsAUsageErrorThatNamesIt()
    {
        foreach (var harnesses in new string[][] { ["claude-code"], ["claude-code", "codex"], ["all"], [] })
        {
            string[] register = ["register", "--name", "demo", .. harnesses.SelectMany(harness => new[] { "--harness", harness })];

            foreach (var word in new[] { "auto", "prompt", "writes" })
            {
                var refused = CommandLine.Parse([.. register, "--tool-approval", word, "--", "x.exe"]);

                await Assert.That(refused.Outcome).IsEqualTo(Outcome.Usage);
                await Assert.That(refused.Error).IsEqualTo($"--tool-approval '{word}' is not a word for Claude Code, which takes approve or unset. Name with --harness only harnesses that take it.");
            }

            foreach (var (option, value) in new[] { ("--startup-timeout", "60"), ("--tool-timeout", "unset") })
            {
                var parsed = CommandLine.Parse([.. register, option, value, "--", "x.exe"]);
                var all = harnesses is [] or ["all"];

                await Assert.That(parsed.Outcome).IsEqualTo(all ? Outcome.Run : Outcome.Usage);
                await Assert.That(parsed.Error).IsEqualTo(all ? null : $"RegisterAI sets no {option} in Claude Code. Leave --harness out, or name only harnesses in which it does.");
            }
        }
    }

    [Test]
    public async Task TheGeneralOptionTakesApproveOrUnsetForEveryHarness()
    {
        foreach (var harness in new[] { "claude-code", "codex", "all" })
        {
            string[] register = ["register", "--name", "demo", "--harness", harness];

            await Assert.That(Bench.Parse([.. register, "--tool-approval", "approve", "--", "x.exe"]).ToolApproval).IsEqualTo("approve");
            await Assert.That(Bench.Parse([.. register, "--tool-approval", "unset", "--", "x.exe"]).ToolApproval).IsEqualTo("unset");
            await Assert.That(Bench.Parse([.. register, "--", "x.exe"]).ToolApproval).IsNull();

            foreach (var word in new[] { "never", "Approve", string.Empty })
            {
                var parsed = CommandLine.Parse([.. register, "--tool-approval=" + word, "--", "x.exe"]);

                await Assert.That(parsed.Outcome).IsEqualTo(Outcome.Usage);
                await Assert.That(parsed.Error!).Contains($"--tool-approval '{word}' is not a word for {(harness is "codex" ? "Codex, which takes approve, unset, auto, prompt or writes." : "Claude Code, which takes approve or unset.")}");
            }
        }
    }

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, .. options, "--", bench.Server];

    private static string[] Status(Bench bench) =>
        ["status", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server];

    /// <summary>The approval, the startup timeout and the tool timeout, with '-' for one that is not set, or why they could not be read.</summary>
    private static string Values(Held held) =>
        held.Settings switch
        {
            null => "null",
            { Error: { } error } => "unread: " + error,
            _ => string.Join(' ', CodexSetting.All.Select(setting => setting.In(held) ?? "-")),
        };

    /// <summary>The keys of the model's entry beside its command, arguments and variables, as key=JSON.</summary>
    private static string Keys(Bench bench) =>
        string.Join(' ', bench.CodexKeys().OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));

    /// <summary>What one conversation wrote, as keyPath=JSON.</summary>
    private static string Writes(List<string> sent) =>
        string.Join(' ', sent
            .Select(line => JsonNode.Parse(line)!)
            .Where(message => message["method"]?.GetValue<string>() is "config/value/write")
            .Select(message => message["params"]!["keyPath"]!.GetValue<string>() + "=" + (message["params"]!["value"]?.ToJsonString() ?? "null")));

    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);
}
