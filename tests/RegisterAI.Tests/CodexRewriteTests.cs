// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// A rewrite of the caller's own Codex entry, against the client model in process. It is
/// written in place, through one <c>config/batchWrite</c> of its command, arguments and
/// variables, so every other key of its table stays. Only when the app-server does not
/// take that write, and the entry still reads as before, is it removed and added again,
/// and the advice names what that dropped.
/// </summary>
internal sealed class CodexRewriteTests
{
    private const string NotSet = "codex-settings-not-set";

    /// <summary>
    /// A rewrite with <c>--replace</c> or for a new command writes the entry in place, at
    /// both scopes: one conversation with the app-server and no remove or add. The command,
    /// the arguments and the variables are as asked, a variable of the old entry is gone,
    /// and everything else a person set in the table stays: <c>enabled = false</c>, the
    /// disabled tools, a rule for one tool, the approval and the variables passed through.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="replace">Whether <c>--replace</c> asks for it; otherwise the command moved.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("user", true)]
    [Arguments("user", false)]
    [Arguments("project", true)]
    [Arguments("project", false)]
    public async Task ARewriteOfTheCallersOwnEntryIsWrittenInPlaceAndKeepsEveryOtherKey(string scope, bool replace)
    {
        using var bench = Bench.Create("codexinplace");
        var home = Home(bench, scope);

        bench.WriteCodexEntry(home, replace ? bench.Server : Path.Combine(bench.Root, "old", "demo-mcp.exe"));
        Bench.SetCodexKeys(home, [.. PersonsKeys(), ("env", new JsonObject { ["OLD"] = "1" })]);

        var result = (await bench.RunAsync(Register(bench, scope, replace ? ["--replace", "--env", "NEW=2"] : ["--env", "NEW=2"], "--stdio"))).Results[0];
        var entry = ClientModel.LoadServers(home)["demo"]!.AsObject();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Error).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(entry["command"]!.GetValue<string>()).IsEqualTo(bench.Server);
        await Assert.That(entry["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(entry["env"]!.ToJsonString()).IsEqualTo("{\"NEW\":\"2\"}");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table(PersonsKeys())));
        await Assert.That(result.After.ToolApproval).IsEqualTo("prompt");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
    }

    /// <summary>
    /// A foreign entry taken over is removed and added afresh, as before: it passes nothing
    /// on, because what its table holds was chosen for somebody else's server, and it gets
    /// the approval a new entry gets. No advice names what it had.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AForeignEntryTakenOverIsWrittenAfreshAndPassesNothingOn()
    {
        using var bench = Bench.Create("codexforeign");

        bench.WriteCodexEntry(bench.CodexHome, Path.Combine(bench.Profile, "elsewhere", "other-mcp.exe"));
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());

        var result = (await bench.RunAsync(Register(bench, "user", ["--take-over"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list remove add list get app-server get");
        await Assert.That(Kept(ClientModel.LoadServers(bench.CodexHome)["demo"]!.AsObject())).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
    }

    /// <summary>
    /// When the app-server does not take the write in place, and the entry still reads as
    /// before, the entry is removed and added again, the settings RegisterAI carries over
    /// are written back where Codex takes them, and the advice names the server's file and
    /// every other key of the old table as it stood, with its value where that says how the
    /// entry and its tools are used and without it otherwise, says why the write in place
    /// was not taken, and that the entry's approval now holds for each of its tools. An
    /// app-server that stopped after the write was sent is read back first: the entry
    /// still reads as before, so the write was not taken.
    /// </summary>
    /// <param name="mode">How the app-server misbehaves.</param>
    /// <param name="why">What the advice says of it.</param>
    /// <param name="verbs">The calls of the run.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("no-batch-write", "Codex refused the write: Invalid request: unknown variant `config/batchWrite`", "list get app-server remove add list get app-server get")]
    [Arguments("refuse-batch", "Codex refused the write: Invalid configuration: the fake app-server was told to refuse", "list get app-server remove add list get app-server get")]
    [Arguments("crash", "'codex app-server' exited 101", "list get app-server list remove add list get app-server get")]
    public async Task WhenCodexDoesNotTakeTheEntryInPlaceItIsAddedAgainAndTheAdviceNamesWhatIsGone(string mode, string why, string verbs)
    {
        using var bench = Bench.Create("codexfallback");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, [.. PersonsKeys(), ("note", "C:\\Apps\\Demo\\kept.txt")]);
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"], "--stdio"))).Results[0];
        var dropped = result.Advice.Where(item => item.Code == NotSet && item.Text.Contains("removed the entry and added it again", StringComparison.Ordinal)).ToList();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(ClientModel.LoadServers(bench.CodexHome)["demo"]!["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(dropped.Count).IsEqualTo(1);
        await Assert.That(dropped[0].Text).StartsWith("Codex's app-server did not take the entry's command, arguments and variables in place: " + why);
        await Assert.That(dropped[0].Text).EndsWith(
            $"so these keys of the old entry in '{Path.Combine(bench.CodexHome, "config.toml")}' are gone: enabled = false; disabled_tools = [\"x\"]; tools.send.approval_mode = \"prompt\"; env_vars = [\"DEMO_TOKEN\"]; note, whose value is not repeated here. The entry's approval now holds for each of its tools.");
        await Assert.That(dropped[0].Text.Contains("kept.txt", StringComparison.Ordinal)).IsFalse();
        await Assert.That(Kept(ClientModel.LoadServers(bench.CodexHome)["demo"]!.AsObject())).IsEqualTo(mode is "crash" ? string.Empty : "default_tools_approval_mode=\"prompt\"");
    }

    /// <summary>
    /// When the app-server answers nothing, so the old table could not be read before it
    /// was removed, the advice says that, and what may be gone with it.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhenTheOldTableCouldNotBeReadTheAdviceSaysWhatMayBeGone()
    {
        using var bench = Bench.Create("codexunread");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = "absent";

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"]))).Results[0];
        var dropped = result.Advice.Single(item => item.Code == NotSet && item.Text.Contains("removed the entry and added it again", StringComparison.Ordinal));

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(dropped.Text).StartsWith("Codex's app-server did not take the entry's command, arguments and variables in place: 'codex app-server' exited 1");
        await Assert.That(dropped.Text).Contains(
            $"and the old entry's table in '{Path.Combine(bench.CodexHome, "config.toml")}' could not be read first, so any rule it had for one tool, any list of disabled tools and every other key it had beside those settings are gone, and the entry's approval holds for each of its tools.");
    }

    /// <summary>
    /// An app-server that stopped after the write in place was sent, for a rewrite that
    /// changes nothing Codex prints back, leaves it unknown whether the write was taken: the
    /// entry is not removed and added again, the run fails, and the error says why.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceNobodyCanTellWasTakenIsNotFollowedByARemove()
    {
        using var bench = Bench.Create("codexunknown");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, [.. PersonsKeys(), ("env", new JsonObject { ["NEW"] = "1" })]);
        bench.Variables[AppServerModel.ModeVariable] = "crash";

        var before = ClientModel.LoadServers(bench.CodexHome).ToJsonString();
        var result = (await bench.RunAsync(Register(bench, "user", ["--replace", "--env", "NEW=2"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).IsEqualTo(
            "Codex's app-server stopped before it said whether it took the entry's command, arguments and variables in place: 'codex app-server' exited 101, and it ended its output without answering the write, saying: thread 'main' panicked at app-server/src/config.rs:1:1: the fake app-server was told to crash. The entry reads back the same either way, because Codex does not print a variable's value, so RegisterAI did not remove it and add it again. Run it again.");
        await Assert.That(ClientModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

    /// <summary>
    /// An app-server that stopped after the write in place was sent, where the entry then
    /// cannot be read back, leaves it unknown whether the write was taken: the run fails
    /// without a remove, and the entry is as it was.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceThatCannotBeReadBackIsNotFollowedByARemove()
    {
        using var bench = Bench.Create("codexunreadback");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "crash";

        var lists = 0;

        bench.Runner.Answer = arguments => ClientModel.Overrides(arguments).Command is [_, "list", ..] && ++lists is 2 ? new RunOutcome(1, "the fake list was told to fail", false, null) { Printed = "the fake list was told to fail" } : null;

        var before = ClientModel.LoadServers(bench.CodexHome).ToJsonString();
        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).EndsWith("the fake app-server was told to crash. The entry could not be read back, so RegisterAI did not remove it and add it again. Run it again.");
        await Assert.That(ClientModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

    /// <summary>
    /// An app-server that wrote the entry in place and stopped before it answered is read
    /// back: the entry reads as asked and no longer as before, so the write was taken, and
    /// it is not removed and added again.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceTakenButNotAnsweredIsKnownByHowTheEntryReadsBack()
    {
        using var bench = Bench.Create("codextakenmute");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = "crash-after-batch";

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"], "--stdio"))).Results[0];
        var entry = ClientModel.LoadServers(bench.CodexHome)["demo"]!.AsObject();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Error).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(entry["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table(PersonsKeys())));
    }

    /// <summary>
    /// When Codex answers that it took the write in place and the entry does not read back
    /// as asked, the run fails and the entry is not removed and added again, because the
    /// write went somewhere that Codex does not read the entry from.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceThatDoesNotReadBackFailsWithoutARemove()
    {
        using var bench = Bench.Create("codexignored");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "ignore-batch";

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).IsEqualTo($"Codex's app-server took the entry's command, arguments and variables in place, but the entry reads back as '{bench.Server}' with 0 argument(s) and 0 variable(s), not as written.");
    }

    /// <summary>
    /// At project scope a write in place Codex does not take is followed by the remove and
    /// the add as at user scope, and the advice names the project's config.toml. A project
    /// file that changes while the app-server writes its copy, twice, keeps the copy from
    /// being put back, so the write was not taken either.
    /// </summary>
    /// <param name="mode">How the app-server answers.</param>
    /// <param name="moved">Whether the project's file changes during each write into its copy.</param>
    /// <param name="why">What the advice says of it.</param>
    /// <param name="verbs">The calls of the run.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("no-batch-write", false, "Codex refused the write: Invalid request: unknown variant `config/batchWrite`", "list get app-server remove add list get app-server get")]
    [Arguments("", true, "Codex took the write into a copy of the project's config.toml, and '{0}' changed while the app-server wrote into a copy of it, so the copy was not put back", "list get app-server app-server remove add list get app-server get")]
    public async Task AtProjectScopeAWriteInPlaceNotTakenIsFollowedByTheRemoveAndTheAdd(string mode, bool moved, string why, string verbs)
    {
        using var bench = Bench.Create("codexprojectfallback");
        var home = Home(bench, "project");
        var file = Path.Combine(home, "config.toml");
        var talks = 0;

        bench.WriteCodexEntry(home, bench.Server);
        Bench.SetCodexKeys(home, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = mode;
        bench.Runner.DuringTalk = _ =>
        {
            if (moved && ++talks <= 2)
            {
                File.AppendAllText(file, " ");
            }
        };

        var result = (await bench.RunAsync(Register(bench, "project", ["--replace"], "--stdio"))).Results[0];
        var dropped = result.Advice.Single(item => item.Code == NotSet && item.Text.Contains("removed the entry and added it again", StringComparison.Ordinal));

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(dropped.Text).StartsWith("Codex's app-server did not take the entry's command, arguments and variables in place: " + why.Replace("{0}", file, StringComparison.Ordinal));
        await Assert.That(dropped.Text).Contains($"so these keys of the old entry in '{file}' are gone: enabled = false;");
        await Assert.That(ClientModel.LoadServers(home)["demo"]!["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(Directory.GetFileSystemEntries(bench.Temp)).IsEmpty();
    }

    /// <summary>
    /// When the old table held nothing the remove and add drop beyond the settings RegisterAI
    /// carries over, an older key Codex reads in a setting's place included, the fallback
    /// names nothing.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhenNothingIsLostTheFallbackNamesNothing()
    {
        using var bench = Bench.Create("codexnothing");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, ("default_tools_approval_mode", "prompt"), ("tool_timeout_sec", 700), ("startup_timeout_ms", 20000));
        bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server remove add list get app-server get");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
        await Assert.That(Kept(ClientModel.LoadServers(bench.CodexHome)["demo"]!.AsObject())).IsEqualTo("default_tools_approval_mode=\"prompt\" startup_timeout_sec=20 tool_timeout_sec=700");
    }

    /// <summary>
    /// Too late for the write in place, nothing is started and nothing changes: the
    /// app-server stands in <c>ran</c> without an exit code, and the error says what was
    /// left and what is needed.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TooLateForTheWriteInPlaceNothingIsStartedAndNothingChanges()
    {
        var clock = new StoppedClock();
        using var bench = Bench.Create("codexinplacelate");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());

        var before = ClientModel.LoadServers(bench.CodexHome).ToJsonString();

        bench.Clock = clock;
        Spend(bench, clock, "get", 30 - 2.99);

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Error).IsEqualTo("codex.exe was not started: writing the entry again needs 3 s, and 2.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(result.Ran[^1].Argv[^1]).IsEqualTo("app-server");
        await Assert.That(result.Ran[^1].ExitCode).IsNull();
        await Assert.That(ClientModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

    /// <summary>
    /// When the app-server refused the write in place and took the time that a remove, an
    /// add and the conversation writing back the entry's settings need, the remove is not
    /// started: the entry stays as it was, with every key, and the error says why the write
    /// in place was not taken and what was left.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TimeSpentInAConversationCodexRefusedLeavesTheEntryAsItWas()
    {
        var clock = new StoppedClock();
        using var bench = Bench.Create("codexrefusedlate");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";

        var before = ClientModel.LoadServers(bench.CodexHome).ToJsonString();

        bench.Clock = clock;
        bench.Runner.DuringTalk = _ => clock.Pass(30 - 8.99);

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Error).StartsWith("Codex's app-server did not take the entry's command, arguments and variables in place: Codex refused the write: Invalid request: unknown variant `config/batchWrite`");
        await Assert.That(result.Error).EndsWith("codex.exe was not started: removing the entry, writing it again and writing back its settings needs 9 s, and 8.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server");
        await Assert.That(ClientModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

    /// <summary>
    /// Once a rewrite has removed the entry, a setting the call names is gone with it, as
    /// one the old entry had is, because <c>codex mcp add</c> writes none of them: the
    /// conversation after the add that writes it starts with whatever is left. That holds
    /// at both scopes, for an entry taken over, which passes nothing on, and for the
    /// approval <c>--tool-approval approve</c> asks for. Before the remove such a rewrite
    /// needs what a write needs for each of its three commands. A setting the call takes
    /// away is not there after the add, so nothing writes it, also an approval
    /// <c>--codex-tool-approval unset</c> takes away where <c>--tool-approval approve</c>
    /// asks for one, and the approval a new entry gets by default is not counted for an old
    /// entry that had none: such a rewrite needs what a write needs for two.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ASettingTheCallNamesIsWrittenAfterTheRemoveWithWhateverIsLeft()
    {
        static async Task<(EngineResult Run, string Verbs, JsonObject? Entry)> run(string scope, string[] options, string verb, double seconds, bool foreign = false)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("codexnamedtime");
            var home = Home(bench, scope);

            bench.WriteCodexEntry(home, foreign ? Path.Combine(bench.Profile, "elsewhere", "other-mcp.exe") : bench.Server);
            bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";
            bench.Clock = clock;
            Spend(bench, clock, verb, seconds);

            var result = await bench.RunAsync(Register(bench, scope, options));

            return (result, Sequence(bench.Runner.Verbs), ClientModel.LoadServers(home)["demo"]?.AsObject());
        }

        const string Again = "list get app-server remove add list get app-server get";
        string[] named = ["--replace", "--codex-tool-timeout", "700"];

        // The add left less than a write needs, and the setting asked for is written all the same.
        var (late, talked, entry) = await run("user", named, "add", 30 - 2.99);

        await Assert.That(talked).IsEqualTo(Again);
        await Assert.That(late.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(late.ExitCode).IsEqualTo(0);
        await Assert.That(entry!["tool_timeout_sec"]?.ToJsonString()).IsEqualTo("700");
        await Assert.That(late.Results[0].Advice.Select(item => item.Code)).DoesNotContain(NotSet);

        var (project, inProject, projectEntry) = await run("project", named, "add", 30 - 2.99);

        await Assert.That(inProject).IsEqualTo(Again);
        await Assert.That(project.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(projectEntry!["tool_timeout_sec"]?.ToJsonString()).IsEqualTo("700");

        var (taken, takenOver, takenEntry) = await run("user", ["--take-over", "--codex-tool-timeout", "700"], "add", 30 - 2.99, foreign: true);

        await Assert.That(takenOver).IsEqualTo("list remove add list get app-server get");
        await Assert.That(taken.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(takenEntry!["tool_timeout_sec"]?.ToJsonString()).IsEqualTo("700");

        var (approved, approving, approvedEntry) = await run("user", ["--replace", "--tool-approval", "approve"], "add", 30 - 2.99);

        await Assert.That(approving).IsEqualTo(Again);
        await Assert.That(approved.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(approvedEntry!["default_tools_approval_mode"]?.ToJsonString()).IsEqualTo("\"approve\"");

        // Before the remove, three commands: the remove, the add and the conversation. The
        // conversation that did not write the entry in place came before and spent nothing.
        var (enough, all, _) = await run("user", named, "list", 30 - 9);

        await Assert.That(all).IsEqualTo(Again);
        await Assert.That(enough.Results[0].Action).IsEqualTo(Change.Replaced);

        var (tooLittle, read, still) = await run("user", named, "list", 30 - 8.99);

        await Assert.That(read).IsEqualTo("list get app-server");
        await Assert.That(tooLittle.Results[0].Action).IsEqualTo(Change.Failed);
        await Assert.That(tooLittle.ExitCode).IsEqualTo(1);
        await Assert.That(still!.ContainsKey("tool_timeout_sec")).IsFalse();
        await Assert.That(tooLittle.Results[0].Error).EndsWith(
            "codex.exe was not started: removing the entry, writing it again and writing the settings asked for needs 9 s, and 8.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");

        // A setting taken away is written by nothing after the add, and the approval an
        // entry that had none gets by default is not counted: two commands.
        string[] unset = ["--replace", "--codex-tool-timeout", "unset"];
        var (two, both, _) = await run("user", unset, "list", 30 - 6);

        await Assert.That(both).IsEqualTo(Again);
        await Assert.That(two.Results[0].Action).IsEqualTo(Change.Replaced);

        var (tooLittleForTwo, refusedRead, _) = await run("user", unset, "list", 30 - 5.99);

        await Assert.That(refusedRead).IsEqualTo("list get app-server");
        await Assert.That(tooLittleForTwo.Results[0].Error).EndsWith(
            "codex.exe was not started: removing the entry and writing it again needs 6 s, and 5.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");

        // For Codex the Codex option wins, so nothing is written after the add.
        var (overruled, overruling, _) = await run("user", ["--replace", "--tool-approval", "approve", "--codex-tool-approval", "unset"], "list", 30 - 6);

        await Assert.That(overruling).IsEqualTo("list get app-server remove add list get");
        await Assert.That(overruled.Results[0].Action).IsEqualTo(Change.Replaced);
    }

    /// <summary>
    /// Time that runs out after the entry was written in place loses nothing of it: the
    /// setting asked for is then not written, which the advice says, and every key the
    /// person set stays.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TimeThatRunsOutAfterTheWriteInPlaceLosesNothingOfTheEntry()
    {
        var clock = new StoppedClock();
        var passed = false;
        using var bench = Bench.Create("codexinplacethen");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, [.. PersonsKeys(), ("tool_timeout_sec", 700)]);
        bench.Clock = clock;
        bench.Runner.DuringTalk = _ =>
        {
            if (!passed)
            {
                passed = true;
                clock.Pass(30 - 2.99);
            }
        };

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace", "--codex-tool-timeout", "600"]))).Results[0];
        var entry = ClientModel.LoadServers(bench.CodexHome)["demo"]!.AsObject();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get get");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table([.. PersonsKeys(), ("tool_timeout_sec", 700)])));
        await Assert.That(result.Advice.Single(item => item.Code == NotSet).Text).Contains(
            "tool_timeout_sec asked 600, reads 700: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the run's --timeout of 30 s was left");
    }

    /// <summary>
    /// The value of a variable reaches no part of the result, whether the write in place is
    /// taken or refused with a message that repeats what it was sent, with a quote and a
    /// backslash in the value, which such a message writes escaped, and also when the value
    /// is so long that the message is cut in the middle of it.
    /// </summary>
    /// <param name="mode">How the app-server answers.</param>
    /// <param name="longer">How many letters the value has beyond its first nine.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", 0)]
    [Arguments("refuse-batch", 0)]
    [Arguments("refuse-batch", 250)]
    public async Task AVariablesValueReachesNoPartOfTheResult(string mode, int longer)
    {
        using var bench = Bench.Create("codexsecret");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = (await bench.RunAsync(Register(bench, "user", ["--replace", "--env", "DEMO_TOKEN=Wq7\"Zx\\Yk" + new string('k', longer)]))).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)];

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Said).IsNotNull();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>The keys a person set in the entry's table beside its command, arguments and variables.</summary>
    private static (string Key, JsonNode? Value)[] PersonsKeys() =>
    [
        ("enabled", JsonValue.Create(false)),
        ("disabled_tools", new JsonArray("x")),
        ("tools", new JsonObject { ["send"] = new JsonObject { ["approval_mode"] = "prompt" } }),
        ("default_tools_approval_mode", "prompt"),
        ("env_vars", new JsonArray("DEMO_TOKEN")),
    ];

    /// <summary>A table of keys.</summary>
    private static JsonObject Table((string Key, JsonNode? Value)[] keys) =>
        new([.. keys.Select(pair => KeyValuePair.Create(pair.Key, pair.Value))]);

    /// <summary>The keys of a table beside its command, arguments and variables, in order, as key=JSON.</summary>
    private static string Kept(JsonObject table) =>
        string.Join(' ', table.Where(pair => pair.Key is not ("command" or "args" or "env") && pair.Value is not null).Select(pair => pair.Key + "=" + pair.Value!.ToJsonString()).Order(StringComparer.Ordinal));

    /// <summary>The Codex home of a scope, made where it is a project's.</summary>
    private static string Home(Bench bench, string scope) =>
        scope is "user" ? bench.CodexHome : Directory.CreateDirectory(Path.Combine(bench.Project, ".codex")).FullName;

    private static string[] Register(Bench bench, string scope, string[] options, params string[] arguments) =>
        ["register", "--name", "demo", "--client", "codex", "--scope", scope, .. scope is "project" ? ["--project", bench.Project] : Array.Empty<string>(), "--owned-root", bench.Root, .. options, "--", bench.Server, .. arguments];

    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);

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
}
