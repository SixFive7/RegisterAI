// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// What is started when little of the run's <c>--timeout</c> is left: a client command
/// that writes only with the time it needs, one that reads while anything is left. The
/// clock stands still until a call to the client model lets time pass, so both sides of a
/// limit are met exactly.
/// </summary>
internal sealed class TimeLeftTests
{
    /// <summary>
    /// A write runs with exactly the time it needs left, and with a hundredth of a second
    /// less nothing of it does: 3 s, or half of <c>--timeout</c> when that is less, for
    /// each command it takes, and a rewrite of the caller's own Codex entry is one, the
    /// conversation that writes it in place. The clock stands still while the write runs,
    /// so a new or rewritten entry then has the same time left for its approval. The command that was
    /// not started is in <c>ran</c> without an exit code, the refusal says what was left
    /// and what is needed, the entry stays as it was with its settings not known, and the
    /// line to run by hand is there.
    /// </summary>
    /// <param name="write">Which write.</param>
    /// <param name="timeout">The run's <c>--timeout</c>.</param>
    /// <param name="needed">What has to be left, in seconds.</param>
    /// <param name="refusal">What the refusal says about the time.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("add", "30", 3.0, "writing the entry needs 3 s, and 2.9 s of the run's --timeout of 30 s was left")]
    [Arguments("add", "5", 2.5, "writing the entry needs 2.5 s, and 2.4 s of the run's --timeout of 5 s was left")]
    [Arguments("remove", "3600", 3.0, "removing the entry needs 3 s, and 2.9 s of the run's --timeout of 3600 s was left")]
    [Arguments("remove", "1", 0.5, "removing the entry needs 0.5 s, and 0.4 s of the run's --timeout of 1 s was left")]
    [Arguments("rewrite", "30", 3.0, "writing the entry again needs 3 s, and 2.9 s of the run's --timeout of 30 s was left")]
    [Arguments("rewrite", "5", 2.5, "writing the entry again needs 2.5 s, and 2.4 s of the run's --timeout of 5 s was left")]
    public async Task AWriteIsStartedOnlyWithTheTimeItNeeds(string write, string timeout, double needed, string refusal)
    {
        var all = double.Parse(timeout, CultureInfo.InvariantCulture);

        async Task<(EngineResult Run, string Verbs, string Entries)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeleft");
            string[] place = ["--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--timeout", timeout];

            if (write is not "add")
            {
                bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            }

            bench.Clock = clock;
            Spend(bench, clock, "list", all - left);

            var result = await bench.RunAsync(write switch
            {
                "remove" => ["unregister", .. place],
                "rewrite" => ["register", .. place, "--replace", "--", bench.Server],
                _ => ["register", .. place, "--", bench.Server],
            });

            return (result, string.Join(' ', bench.Runner.Verbs), string.Join(' ', ClientModel.LoadServers(bench.CodexHome).Select(server => server.Key)));
        }

        var (enough, ran, written) = await run(needed);

        await Assert.That(enough.Results[0].Error).IsNull();
        await Assert.That(enough.ExitCode).IsEqualTo(0);
        await Assert.That(ran).IsEqualTo(write switch
        {
            "remove" => "list remove list",
            "rewrite" => "list get app-server list get app-server get",
            _ => "list add list get app-server get",
        });
        await Assert.That(written).IsEqualTo(write is "remove" ? string.Empty : "demo");

        var (late, read, kept) = await run(needed - 0.01);
        var refused = late.Results[0];
        var first = refused.Ran[^1];

        await Assert.That(refused.Error).IsEqualTo($"codex.exe was not started: {refusal}. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That(refused.Action).IsEqualTo(Change.Failed);
        await Assert.That(late.ExitCode).IsEqualTo(1);
        await Assert.That(read).IsEqualTo(write is "rewrite" ? "list get" : "list");
        await Assert.That(refused.Ran.Count).IsEqualTo(write is "rewrite" ? 3 : 2);
        await Assert.That(write is "rewrite" ? first.Argv[^1] : first.Argv[2]).IsEqualTo(write switch
        {
            "add" => "add",
            "remove" => "remove",
            _ => "app-server",
        });
        await Assert.That(first.ExitCode).IsNull();
        await Assert.That(first.TimedOut).IsFalse();
        await Assert.That(kept).IsEqualTo(write is "add" ? string.Empty : "demo");
        await Assert.That(refused.After.State).IsEqualTo(refused.Before.State);
        await Assert.That(refused.After.Codex).IsNull();
        await Assert.That(refused.After.ToolApproval).IsNull();
        await Assert.That(refused.Said).IsNull();
        await Assert.That(refused.Advice.Count).IsEqualTo(0);
        await Assert.That(refused.Manual!).Contains(write is "remove" ? "mcp remove demo" : "mcp add demo");
    }

    /// <summary>
    /// The conversation that writes the Codex settings is a write as well. Too late for
    /// it, nothing is said to an app-server, the entry stays registered, and the advice
    /// about the settings says what was left and what is needed.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheSettingsAreWrittenOnlyWithTheTimeThatNeeds()
    {
        static async Task<(ClientResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timesettings");

            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "list", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--codex-tool-timeout", "700", "--", bench.Server);

            return (result.Results[0], string.Join(' ', bench.Runner.Verbs));
        }

        var (enough, talked) = await run(3);

        await Assert.That(enough.Action).IsEqualTo(Change.Updated);
        await Assert.That(talked).IsEqualTo("list get app-server get");

        var (late, silent) = await run(2.99);
        var talk = late.Ran.Single(ran => ran.Argv[^1] is "app-server");

        await Assert.That(late.Action).IsEqualTo(Change.None);
        await Assert.That(late.Error).IsNull();
        await Assert.That(silent).IsEqualTo("list get get");
        await Assert.That(talk.ExitCode).IsNull();
        await Assert.That(talk.TimedOut).IsFalse();
        await Assert.That(late.Advice.Single().Code).IsEqualTo("codex-settings-not-set");
        await Assert.That(late.Advice.Single().Text).Contains(
            "tool_timeout_sec asked 700, reads not set: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the run's --timeout of 30 s was left.");
    }

    /// <summary>
    /// A new Codex entry is approved in a conversation after the add, and that conversation
    /// is a write as well. Too late for it, the entry is added all the same, nothing is said
    /// to an app-server, the exit code is 0, and the advice about the settings says what was
    /// left and what is needed.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANewCodexEntryIsApprovedOnlyWithTheTimeThatNeeds()
    {
        static async Task<(EngineResult Run, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeapproval");

            bench.Clock = clock;
            Spend(bench, clock, "add", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);

            return (result, string.Join(' ', bench.Runner.Verbs));
        }

        var (enough, talked) = await run(3);

        await Assert.That(enough.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(enough.Results[0].After.ToolApproval).IsEqualTo("approve");
        await Assert.That(talked).IsEqualTo("list add list get app-server get");

        var (late, silent) = await run(2.99);
        var added = late.Results[0];

        await Assert.That(late.ExitCode).IsEqualTo(0);
        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.Error).IsNull();
        await Assert.That(silent).IsEqualTo("list add list get get");
        await Assert.That(added.Ran.Single(ran => ran.Argv[^1] is "app-server").ExitCode).IsNull();
        await Assert.That(added.After.ToolApproval).IsEqualTo("none");
        await Assert.That(added.Advice.Single(advice => advice.Code is "codex-settings-not-set").Text).Contains(
            "default_tools_approval_mode by default approve, reads not set: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the run's --timeout of 30 s was left.");
    }

    /// <summary>
    /// Once a rewrite has removed the old entry, the new one is written with whatever is
    /// left, because without it there is no entry at all. With nothing left it is not
    /// started, as before, and the result says that the entry is gone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnEntryAlreadyRemovedIsWrittenAgainWithWhateverIsLeft()
    {
        static async Task<(ClientResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timerewrite");

            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "remove", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--client", "claude-code", "--scope", "user", "--owned-root", bench.Root, "--replace", "--", bench.Server);

            return (result.Results[0], string.Join(' ', bench.Runner.Verbs));
        }

        var (little, both) = await run(0.01);

        await Assert.That(both).IsEqualTo("remove add");
        await Assert.That(little.Action).IsEqualTo(Change.Replaced);

        var (nothing, one) = await run(0);

        await Assert.That(one).IsEqualTo("remove");
        await Assert.That(nothing.Ran.Count).IsEqualTo(2);
        await Assert.That(nothing.Ran[1].ExitCode).IsNull();
        await Assert.That(nothing.Action).IsEqualTo(Change.Failed);
        await Assert.That(nothing.After.State).IsEqualTo(State.Absent);
        await Assert.That(nothing.Error!).StartsWith("claude.exe could not be started: the run's --timeout of 30 s was spent before it started");
    }

    /// <summary>
    /// For Codex the read after the writes is a command too. Where the app-server does not
    /// take the entry in place and it is removed, with nothing left once the remove has
    /// run, neither the add nor the list after it starts, so the entry reads unreadable and
    /// not absent, the run fails with exit code 1, and the entry is gone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ACodexEntryAlreadyRemovedReadsUnreadableWhenNothingIsLeft()
    {
        var clock = new StoppedClock();
        using var bench = Bench.Create("timerewritecodex");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";
        bench.Clock = clock;
        Spend(bench, clock, "remove", 30);

        var run = await bench.RunAsync("register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--replace", "--", bench.Server);
        var nothing = run.Results[0];

        await Assert.That(string.Join(' ', bench.Runner.Verbs)).IsEqualTo("list get app-server remove");
        await Assert.That(nothing.Ran.Count).IsEqualTo(6);
        await Assert.That(nothing.Ran[4].Argv[2]).IsEqualTo("add");
        await Assert.That(nothing.Ran[4].ExitCode).IsNull();
        await Assert.That(nothing.Ran[5].Argv[2]).IsEqualTo("list");
        await Assert.That(nothing.Ran[5].ExitCode).IsNull();
        await Assert.That(nothing.Action).IsEqualTo(Change.Failed);
        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(nothing.After.State).IsEqualTo(State.Unreadable);
        await Assert.That(nothing.Error!).StartsWith("Codex's app-server did not take the entry's command, arguments and variables in place: ");
        await Assert.That(nothing.Error!).Contains(" codex.exe could not be started: the run's --timeout of 30 s was spent before it started");
        await Assert.That(ClientModel.LoadServers(bench.CodexHome).ContainsKey("demo")).IsFalse();
    }

    /// <summary>
    /// A rewrite of the caller's own Codex entry that the app-server does not take in place
    /// removes the entry, adds it again and writes the old entry's settings back in a
    /// conversation after the add, which writes none of them. Once the remove has run,
    /// that conversation starts with whatever is left, as the add does, because refusing
    /// it would lose them for good; with nothing left it is not started. Before the
    /// remove such a rewrite needs what a write needs for each of its three commands.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ARewriteThatCarriesSettingsWritesThemBackWithWhateverIsLeft()
    {
        static async Task<(EngineResult Run, string Verbs, string? Kept)> run(string verb, double seconds, int call = 1)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timecarry");

            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            Bench.SetCodexKeys(bench.CodexHome, ("tool_timeout_sec", 700));
            bench.Variables[AppServerModel.ModeVariable] = "no-batch-write";
            bench.Clock = clock;
            Spend(bench, clock, verb, seconds, call);

            var result = await bench.RunAsync("register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--replace", "--", bench.Server);
            var kept = bench.CodexKeys().GetValueOrDefault("tool_timeout_sec");

            return (result, string.Join(' ', bench.Runner.Verbs), kept);
        }

        // The add left less than a write needs, and the settings are written back all the same.
        var (late, talked, kept) = await run("add", 30 - 2.99);
        var carried = late.Results[0];

        await Assert.That(talked).IsEqualTo("list get app-server remove add list get app-server get");
        await Assert.That(carried.Action).IsEqualTo(Change.Replaced);
        await Assert.That(late.ExitCode).IsEqualTo(0);
        await Assert.That(kept).IsEqualTo("700");
        await Assert.That(carried.Advice.Select(advice => advice.Code)).DoesNotContain("codex-settings-not-set");

        // The read after the add spent more than was left: nothing is said to an app-server.
        var (spent, silent, lost) = await run("get", 31, call: 2);
        var gone = spent.Results[0];

        await Assert.That(silent).IsEqualTo("list get app-server remove add list get");
        await Assert.That(gone.Action).IsEqualTo(Change.Replaced);
        await Assert.That(spent.ExitCode).IsEqualTo(0);
        await Assert.That(lost).IsNull();
        await Assert.That(gone.Ran.Last(ran => ran.Argv[^1] is "app-server").ExitCode).IsNull();
        await Assert.That(gone.Advice.Single(advice => advice.Code is "codex-settings-not-set").Text).Contains(
            "'codex app-server' could not be started: the run's --timeout of 30 s was spent before it started");

        // Before the remove, three commands: the remove, the add and the conversation. The
        // conversation that did not write the entry in place came before and spent nothing.
        var (enough, all, _) = await run("list", 30 - 9);

        await Assert.That(all).IsEqualTo("list get app-server remove add list get app-server get");
        await Assert.That(enough.Results[0].Action).IsEqualTo(Change.Replaced);

        var (tooLittle, read, still) = await run("list", 30 - 8.99);
        var refused = tooLittle.Results[0];

        await Assert.That(read).IsEqualTo("list get app-server");
        await Assert.That(refused.Action).IsEqualTo(Change.Failed);
        await Assert.That(tooLittle.ExitCode).IsEqualTo(1);
        await Assert.That(still).IsEqualTo("700");
        await Assert.That(refused.Error).EndsWith(
            "codex.exe was not started: removing the entry, writing it again and writing back its settings needs 9 s, and 8.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
    }

    /// <summary>A read is started while anything is left, and not when nothing is, as before.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AReadIsStartedWhileAnythingIsLeft()
    {
        static async Task<(ClientResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeread");

            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "list", 30 - left);

            var result = await bench.RunAsync("status", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--", bench.Server);

            return (result.Results[0], string.Join(' ', bench.Runner.Verbs));
        }

        var (little, both) = await run(0.01);

        await Assert.That(both).IsEqualTo("list get");
        await Assert.That(little.Before.Codex!.Error).IsNull();

        var (nothing, one) = await run(0);

        await Assert.That(one).IsEqualTo("list");
        await Assert.That(nothing.Ran.Count).IsEqualTo(2);
        await Assert.That(nothing.Ran[1].ExitCode).IsNull();
        await Assert.That(nothing.Before.Codex!.Error!).Contains("could not be started: the run's --timeout of 30 s was spent before it started");
    }

    /// <summary>
    /// One budget covers both clients: a Claude Code that took nearly all of it leaves too
    /// little for Codex, whose folder in the project is then not made either.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteThatIsTooLateMakesNoCodexFolderInTheProject()
    {
        var clock = new StoppedClock();
        using var bench = Bench.Create("timeproject");

        bench.Clock = clock;
        Spend(bench, clock, "add", 28);

        var result = await bench.RunAsync("register", "--name", "demo", "--client", "all", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server);

        await Assert.That(string.Join(' ', bench.Runner.Verbs)).IsEqualTo("add");
        await Assert.That(result.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(result.Results[1].Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Results[1].Error!).Contains("writing the entry needs 3 s, and 2 s of the run's --timeout of 30 s was left");
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(Directory.Exists(Path.Combine(bench.Project, ".codex"))).IsFalse();
    }

    /// <summary>Lets one call of one verb take this long, the first unless told which, and has the model answer every call as before.</summary>
    private static void Spend(Bench bench, StoppedClock clock, string verb, double seconds, int call = 1)
    {
        var seen = 0;

        bench.Runner.Answer = _ =>
        {
            if (bench.Runner.Verbs[^1] == verb && ++seen == call)
            {
                clock.Pass(seconds);
            }

            return null;
        };
    }
}
