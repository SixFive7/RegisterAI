// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// The three Codex settings register writes through <c>codex app-server</c> and reads
/// back with <c>codex mcp get</c>, against the client model in process: each one set,
/// changed, cleared and left alone, a write only where a value differs, a rewrite that
/// carries them over, and a Codex that cannot take one, which keeps its entry and gets
/// the codex-settings-not-set advice. The converser's budget is held against the fake
/// client's own process.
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

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("- 20 -");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--codex-startup-timeout", "20"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");

        var cleared = (await bench.RunAsync(Register(bench, "--codex-startup-timeout", "unset"))).Results[0];

        await Assert.That(cleared.Action).IsEqualTo(Change.Updated);
        await Assert.That(Values(cleared.After.Codex)).IsEqualTo("- - -");
        await Assert.That(Keys(bench)).IsEqualTo(string.Empty);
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
    [Arguments("crash", "tool_timeout_sec asked 700, reads not set: 'codex app-server' exited 101, and it ended its output after answering 0 of 1 writes, saying: thread 'main' panicked")]
    [Arguments("silent", "tool_timeout_sec asked 700, reads not known: 'codex app-server' did not answer in time and was stopped")]
    public async Task AnAppServerThatCannotWriteKeepsTheEntryAndSaysWhy(string mode, string why)
    {
        using var bench = Bench.Create("appserver");

        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700", "--timeout", "3"));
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
        await Assert.That(Values(codex.After.Codex)).IsEqualTo("- - 700");
        await Assert.That(codex.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// The converser holds its budget over the whole talk, also for a talk that does not
    /// take its token: the client is stopped at the budget, and the converser returns
    /// after the 5 s it gives a cut-off talk to end, without waiting for the talk itself.
    /// </summary>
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
                await Task.Delay(TimeSpan.FromSeconds(8), CancellationToken.None);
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
            ? new RunOutcome(1, "Error: the read failed", false, null)
            : null;

        var result = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        var codex = result.Results[0];

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(codex.Action).IsEqualTo(Change.Added);
        await Assert.That(codex.After.Codex!.Error).IsEqualTo("'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(codex.Advice.Single(item => item.Code == NotSet).Text)
            .IsEqualTo("Codex did not take this setting for the entry, which is registered as it reads: tool_timeout_sec asked 700, reads not known: it could not be read back: 'codex mcp get demo' exited 1, saying: Error: the read failed.");
        await Assert.That(Keys(bench)).IsEqualTo("tool_timeout_sec=700");
    }

    /// <summary>
    /// A rewrite of the caller's own entry, which <c>codex mcp add</c> writes without any
    /// of the settings, puts back every setting the old entry had and the call did not
    /// name; a setting the call names wins, and one it unsets is not carried.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARewriteOfTheCallersOwnEntryKeepsItsSettings()
    {
        using var bench = Bench.Create("carry");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-approval", "approve", "--codex-startup-timeout", "60", "--codex-tool-timeout", "700"));
        bench.Runner.Calls.Clear();

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(replaced.Before.Codex)).IsEqualTo("approve 60 700");
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("approve 60 700");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get remove add list get app-server get");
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
    /// A foreign entry taken over passes none of its settings on: they were somebody
    /// else's, and an approval mode is a grant this caller was never given.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AForeignEntryTakenOverPassesNoSettingsOn()
    {
        using var bench = Bench.Create("takeover");

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "auto"), ("tool_timeout_sec", 900));

        var taken = (await bench.RunAsync(Register(bench, "--take-over"))).Results[0];

        await Assert.That(taken.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(taken.Before.Codex).IsNull();
        await Assert.That(taken.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Values(taken.After.Codex)).IsEqualTo("- - -");
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(taken.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// When the old entry's settings cannot be read before a rewrite drops them, the
    /// advice says they are gone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task SettingsTheOldEntryHadThatCouldNotBeReadAreReportedLost()
    {
        using var bench = Bench.Create("lost");

        _ = await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"));
        bench.Runner.Calls.Clear();
        bench.Runner.Answer = arguments => arguments is ["-c", ..] && !bench.Runner.Verbs.Contains("add")
            ? new RunOutcome(1, "Error: the read failed", false, null)
            : null;

        var replaced = (await bench.RunAsync(Register(bench, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(replaced.Before.Codex!.Error).IsNotNull();
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("- - -");
        await Assert.That(replaced.Advice.Single(item => item.Code == NotSet).Text).Contains("could not be read before it was written again, so any it had that were not named are gone.");
    }

    /// <summary>
    /// At project scope the settings are read and reported, and a setting a rewrite
    /// dropped is reported and not written, because Codex's app-server would put its own
    /// state files into the project's .codex folder.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AtProjectScopeACarriedSettingIsReportedAndNotWritten()
    {
        using var bench = Bench.Create("projectcarry");
        var home = Path.Combine(bench.Project, ".codex");
        string[] register = ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];

        _ = await bench.RunAsync(register);
        Bench.SetCodexKeys(home, ("tool_timeout_sec", 700));

        var status = (await bench.RunAsync("status", "--name", "demo", "--client", "codex", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("- - 700");

        bench.Runner.Calls.Clear();
        var replaced = (await bench.RunAsync(With(register, "--replace"))).Results[0];

        await Assert.That(replaced.Action).IsEqualTo(Change.Replaced);
        await Assert.That(bench.Runner.Verbs).DoesNotContain("app-server");
        await Assert.That(Values(replaced.After.Codex)).IsEqualTo("- - -");
        await Assert.That(replaced.Advice.Single(item => item.Code == NotSet).Text)
            .Contains("tool_timeout_sec asked 700, reads not set: writing the entry again dropped it, and RegisterAI writes Codex settings only at --scope user");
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

        bench.Runner.Answer = arguments => arguments is ["-c", ..] ? new RunOutcome(1, "Error: the read failed", false, null) : null;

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

        await Assert.That(Values(status.Before.Codex)).IsEqualTo("- - 700");

        bench.Runner.Calls.Clear();
        var same = (await bench.RunAsync(Register(bench, "--codex-tool-timeout", "700"))).Results[0];

        await Assert.That(same.Action).IsEqualTo(Change.None);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(Keys(bench)).IsEqualTo("enabled=false tool_timeout_sec=700");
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
            .Contains("--codex-tool-timeout is for --scope user.");

        var request = Bench.Parse([.. codex, "--codex-tool-approval", "unset", "--codex-startup-timeout", "86400", "--codex-tool-timeout", "1", "--", "x.exe"]);

        await Assert.That(string.Join(' ', request.CodexAsked.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + (pair.Value ?? "null"))))
            .IsEqualTo("default_tools_approval_mode=null startup_timeout_sec=86400 tool_timeout_sec=1");
        await Assert.That(Bench.Parse("register", "--name", "demo", "--client", "all", "--scope", "user", "--codex-tool-timeout", "600", "--", "x.exe").CodexAsked.Count).IsEqualTo(1);
        await Assert.That(Bench.Parse([.. codex, "--", "x.exe"]).CodexAsked).IsEmpty();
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
