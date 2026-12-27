// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// What is started when little of the run's <c>--timeout</c> is left: a harness command
/// that writes only with the time it needs, one that reads while anything is left. The
/// clock stands still until a call to the harness model lets time pass, so both sides of a
/// limit are met exactly.
/// </summary>
internal sealed class TimeLeftTests
{
    /// <summary>
    /// A write runs with exactly the time it needs left, and with a hundredth of a second
    /// less nothing of it does: 3 s for each command it takes, and never more than half of
    /// <c>--timeout</c>. A rewrite of the caller's own Codex entry is one command, the
    /// conversation that writes it in place, and an entry taken over is two, the remove and
    /// the add, also where the call names a setting. The clock stands still while the write runs,
    /// so a new or rewritten entry then has the same time left for its approval. The command that was
    /// not started is in <c>ran</c> without an exit code, the refusal says what was left
    /// and what is needed, the entry stays as it was with its settings not known, and the
    /// line to run by hand is there.
    /// </summary>
    /// <param name="write">Which write.</param>
    /// <param name="timeout">The run's <c>--timeout</c>.</param>
    /// <param name="needed">What has to be left, in seconds.</param>
    /// <param name="refusal">What the refusal says about the time.</param>
    [Test]
    [Arguments("add", "30", 3.0, "writing the entry needs 3 s, and 2.9 s of the 30 s allowed was left")]
    [Arguments("add", "5", 2.5, "writing the entry needs 2.5 s, and 2.4 s of the 5 s allowed was left")]
    [Arguments("remove", "3600", 3.0, "removing the entry needs 3 s, and 2.9 s of the 3600 s allowed was left")]
    [Arguments("remove", "1", 0.5, "removing the entry needs 0.5 s, and 0.4 s of the 1 s allowed was left")]
    [Arguments("rewrite", "30", 3.0, "writing the entry again needs 3 s, and 2.9 s of the 30 s allowed was left")]
    [Arguments("rewrite", "5", 2.5, "writing the entry again needs 2.5 s, and 2.4 s of the 5 s allowed was left")]
    [Arguments("take-over", "30", 6.0, "removing the entry and writing it again needs 6 s, and 5.9 s of the 30 s allowed was left")]
    [Arguments("take-over", "5", 2.5, "removing the entry and writing it again needs 2.5 s, and 2.4 s of the 5 s allowed was left")]
    public async Task AWriteIsStartedOnlyWithTheTimeItNeeds(string write, string timeout, double needed, string refusal)
    {
        var all = double.Parse(timeout, CultureInfo.InvariantCulture);

        async Task<(EngineResult Run, string Verbs, string Entries)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeleft");
            string[] place = ["--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--timeout", timeout];

            if (write is not "add")
            {
                bench.WriteCodexEntry(bench.CodexHome, write is "take-over" ? @"D:\Other\demo-mcp.exe" : bench.Server);
            }

            bench.Clock = clock;
            Spend(bench, clock, "list", all - left);

            var result = await bench.RunAsync(write switch
            {
                "remove" => ["unregister", .. place],
                "rewrite" => ["register", .. place, "--replace", "--", bench.Server],
                "take-over" => ["register", .. place, "--take-over", "--tool-timeout", "700", "--", bench.Server],
                _ => ["register", .. place, "--", bench.Server],
            });

            return (result, string.Join(' ', bench.Runner.Verbs), string.Join(' ', CodexModel.LoadServers(bench.CodexHome).Select(server => server.Key)));
        }

        var (enough, ran, written) = await run(needed);

        await Assert.That(enough.Results[0].Error).IsNull();
        await Assert.That(enough.ExitCode).IsEqualTo(0);
        await Assert.That(ran).IsEqualTo(write switch
        {
            "remove" => "list remove list",
            "rewrite" => "list get app-server list get app-server get",
            "take-over" => "list remove add list get app-server get",
            _ => "list add list get app-server get",
        });
        await Assert.That(written).IsEqualTo(write is "remove" ? string.Empty : "demo");

        var (late, read, kept) = await run(needed - 0.01);
        var refused = late.Results[0];
        var first = refused.Ran[^1];

        await Assert.That(refused.Error).IsEqualTo($"Nothing was changed in Codex: {refusal}.");
        await Assert.That(refused.Action).IsEqualTo(Change.Failed);
        await Assert.That(late.ExitCode).IsEqualTo(1);
        await Assert.That(read).IsEqualTo(write is "rewrite" ? "list get" : "list");
        await Assert.That(refused.Ran.Count).IsEqualTo(write is "rewrite" ? 3 : 2);
        await Assert.That(write is "rewrite" ? first.Argv[^1] : first.Argv[2]).IsEqualTo(write switch
        {
            "add" => "add",
            "remove" or "take-over" => "remove",
            _ => "app-server",
        });
        await Assert.That(first.ExitCode).IsNull();
        await Assert.That(first.TimedOut).IsFalse();
        await Assert.That(kept).IsEqualTo(write is "add" ? string.Empty : "demo");
        await Assert.That(refused.After.State).IsEqualTo(refused.Before.State);
        await Assert.That(refused.After.Held.Settings).IsNull();
        await Assert.That(refused.After.Held.ToolApproval).IsNull();
        await Assert.That(refused.Said).IsNull();
        await Assert.That(refused.Advice.Count).IsEqualTo(0);
        await Assert.That(refused.Manual!).Contains(write is "remove" ? "mcp remove demo" : "mcp add demo");
    }

    /// <summary>The time left is looked at once for each command: a millisecond over it is over, and never the -1 that .NET takes for no limit.</summary>
    [Test]
    public async Task ACommandGetsTheTimeThatWasLeftWhenItWasDecided()
    {
        using var bench = Bench.Create("timeonce");
        bench.Clock = new RunningClock();

        _ = await new HarnessRun(Bench.Codex, Bench.Parse("status", "--name", "demo", "--timeout", "1"), bench.Machine, 0).RunAsync(["mcp", "list"]);

        await Assert.That(bench.Runner.Budget).IsEqualTo(TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// The conversation that writes the Codex settings is a write as well. Too late for
    /// it, nothing is said to an app-server, the entry stays registered, and the advice
    /// about the settings and the error say what was left and what is needed.
    /// </summary>
    [Test]
    public async Task TheSettingsAreWrittenOnlyWithTheTimeThatNeeds()
    {
        static async Task<(HarnessResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timesettings");

            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "list", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--tool-timeout", "700", "--", bench.Server);

            return (result.Results[0], string.Join(' ', bench.Runner.Verbs));
        }

        var (enough, talked) = await run(3);

        await Assert.That(enough.Action).IsEqualTo(Change.Updated);
        await Assert.That(talked).IsEqualTo("list get app-server get");

        var (late, silent) = await run(2.99);
        var talk = late.Ran.Single(ran => ran.Argv[^1] is "app-server");

        await Assert.That(late.Action).IsEqualTo(Change.None);
        await Assert.That(late.Error).IsEqualTo(late.Advice.Single().Text);
        await Assert.That(silent).IsEqualTo("list get get");
        await Assert.That(talk.ExitCode).IsNull();
        await Assert.That(talk.TimedOut).IsFalse();
        await Assert.That(late.Advice.Single().Code).IsEqualTo("settings-not-set");
        await Assert.That(late.Advice.Single().Text).Contains(
            "tool_timeout_sec should be 700 and is not set: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the 30 s allowed was left.");
    }

    /// <summary>
    /// A new Codex entry is approved in a conversation after the add, and that conversation
    /// is a write as well. Too late for it, the entry is added all the same, nothing is said
    /// to an app-server, the exit code is 6, and the advice about the settings and the error
    /// say what was left and what is needed.
    /// </summary>
    [Test]
    public async Task ANewCodexEntryIsApprovedOnlyWithTheTimeThatNeeds()
    {
        static async Task<(EngineResult Run, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeapproval");

            bench.Clock = clock;
            Spend(bench, clock, "add", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server);

            return (result, string.Join(' ', bench.Runner.Verbs));
        }

        var (enough, talked) = await run(3);

        await Assert.That(enough.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(enough.Results[0].After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(talked).IsEqualTo("list add list get app-server get");

        var (late, silent) = await run(2.99);
        var added = late.Results[0];

        await Assert.That(late.ExitCode).IsEqualTo(6);
        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.Error).IsEqualTo(added.Advice.Single(advice => advice.Code is "settings-not-set").Text);
        await Assert.That(silent).IsEqualTo("list add list get get");
        await Assert.That(added.Ran.Single(ran => ran.Argv[^1] is "app-server").ExitCode).IsNull();
        await Assert.That(added.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(added.Advice.Single(advice => advice.Code is "settings-not-set").Text).Contains(
            "default_tools_approval_mode should be approve and is not set: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the 30 s allowed was left.");
    }

    /// <summary>
    /// Once a rewrite has removed the old entry, the new one is written with whatever is
    /// left, because without it there is no entry at all. With nothing left it is not
    /// started, and the result says that the entry is gone.
    /// </summary>
    [Test]
    public async Task AnEntryAlreadyRemovedIsWrittenAgainWithWhateverIsLeft()
    {
        static async Task<(HarnessResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timerewrite");

            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "remove", 30 - left);

            var result = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--replace", "--", bench.Server);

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
        await Assert.That(nothing.Error!).StartsWith("claude.exe could not be started for writing the entry: the 30 s allowed had run out");
    }

    /// <summary>
    /// For Codex the read after the writes is a command too. With nothing left once the
    /// remove of an entry taken over has run, neither the add nor the list after it starts,
    /// so the entry reads unreadable and not absent, the run fails with exit code 1, and the
    /// entry is gone.
    /// </summary>
    [Test]
    public async Task ACodexEntryAlreadyRemovedReadsUnreadableWhenNothingIsLeft()
    {
        var clock = new StoppedClock();
        using var bench = Bench.Create("timetakeover");

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        bench.Clock = clock;
        Spend(bench, clock, "remove", 30);

        var run = await bench.RunAsync("register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--take-over", "--", bench.Server);
        var nothing = run.Results[0];

        await Assert.That(string.Join(' ', bench.Runner.Verbs)).IsEqualTo("list remove");
        await Assert.That(nothing.Ran.Count).IsEqualTo(4);
        await Assert.That(nothing.Ran[2].Argv[2]).IsEqualTo("add");
        await Assert.That(nothing.Ran[2].ExitCode).IsNull();
        await Assert.That(nothing.Ran[3].Argv[2]).IsEqualTo("list");
        await Assert.That(nothing.Ran[3].ExitCode).IsNull();
        await Assert.That(nothing.Action).IsEqualTo(Change.Failed);
        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(nothing.After.State).IsEqualTo(State.Unreadable);
        await Assert.That(nothing.Error!).StartsWith("codex.exe could not be started for writing the entry: the 30 s allowed had run out");
        await Assert.That(nothing.Error!).EndsWith(" The old entry was removed before that, and no new one was found.");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ContainsKey("demo")).IsFalse();
    }

    /// <summary>A read is started while anything is left, and not when nothing is.</summary>
    [Test]
    public async Task AReadIsStartedWhileAnythingIsLeft()
    {
        static async Task<(HarnessResult Result, string Verbs)> run(double left)
        {
            var clock = new StoppedClock();
            using var bench = Bench.Create("timeread");

            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
            bench.Clock = clock;
            Spend(bench, clock, "list", 30 - left);

            var result = await bench.RunAsync("status", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server);

            return (result.Results[0], string.Join(' ', bench.Runner.Verbs));
        }

        var (little, both) = await run(0.01);

        await Assert.That(both).IsEqualTo("list get");
        await Assert.That(little.Before.Held.Settings!.Error).IsNull();

        var (nothing, one) = await run(0);

        await Assert.That(one).IsEqualTo("list");
        await Assert.That(nothing.Ran.Count).IsEqualTo(2);
        await Assert.That(nothing.Ran[1].ExitCode).IsNull();
        await Assert.That(nothing.Before.Held.Settings!.Error!).Contains("could not be started: the 30 s allowed had run out");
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

    /// <summary>A clock on which 999 ms pass with each look at it.</summary>
    private sealed class RunningClock : TimeProvider
    {
        private long _passed;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _passed += 999;
    }
}
