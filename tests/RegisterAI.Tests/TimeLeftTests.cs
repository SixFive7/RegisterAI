// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>What is still started when little of <c>--timeout</c> is left. The clock stands still until a call lets time pass, so both sides of a limit are met exactly.</summary>
internal sealed class TimeLeftTests
{
    /// <summary>A write needs 3 s for each of its commands, and never more than half of <c>--timeout</c>. A rewrite is one command, and taking an entry over is two.</summary>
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
            using var bench = Bench.Create("timeleft");
            string[] place = ["--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--timeout", timeout];

            if (write is not "add")
            {
                bench.WriteCodexEntry(bench.CodexHome, write is "take-over" ? @"D:\Other\demo-mcp.exe" : bench.Server);
            }

            bench.Spend("list", all - left);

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

    /// <summary>The time left is looked at once for each command. A second look could give less than nothing, which .NET takes for no limit or refuses.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACommandGetsTheTimeThatWasLeftWhenItWasDecided(bool talks)
    {
        using var bench = Bench.Create("timeonce");
        bench.Clock = new RunningClock();
        var run = new HarnessRun(Bench.Codex, Bench.Parse("status", "--name", "demo", "--timeout", "1"), bench.Machine, 499);

        _ = talks ? await run.ConverseAsync(CodexAppServer.Arguments, "writing the settings", (_, _) => Task.CompletedTask) : await run.RunAsync(["mcp", "list"]);

        await Assert.That(bench.Runner.Budget).IsEqualTo(TimeSpan.FromMilliseconds(500));
    }

    [Test]
    public async Task TheSettingsAreWrittenOnlyWithTheTimeThatNeeds()
    {
        static Task<(HarnessResult Result, string Verbs)> run(double left) => RunAsync(left, "list", "register", "codex", "--tool-timeout", "700");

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

    [Test]
    public async Task ANewCodexEntryIsApprovedOnlyWithTheTimeThatNeeds()
    {
        static Task<(HarnessResult Result, string Verbs)> run(double left) => RunAsync(left, "add", "register", "codex");

        var (enough, talked) = await run(3);

        await Assert.That(enough.Action).IsEqualTo(Change.Added);
        await Assert.That(enough.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(talked).IsEqualTo("list add list get app-server get");

        var (added, silent) = await run(2.99);

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.Error).IsEqualTo(added.Advice.Single(advice => advice.Code is "settings-not-set").Text);
        await Assert.That(silent).IsEqualTo("list add list get get");
        await Assert.That(added.Ran.Single(ran => ran.Argv[^1] is "app-server").ExitCode).IsNull();
        await Assert.That(added.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(added.Advice.Single(advice => advice.Code is "settings-not-set").Text).Contains(
            "default_tools_approval_mode should be approve and is not set: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the 30 s allowed was left.");
    }

    /// <summary>Once the old entry is removed there is none, so the new one is written also when less than 3 s are left.</summary>
    [Test]
    public async Task AnEntryAlreadyRemovedIsWrittenAgainWithWhateverIsLeft()
    {
        static Task<(HarnessResult Result, string Verbs)> run(double left) => RunAsync(left, "remove", "register", "claude-code", "--replace");

        var (little, both) = await run(0.01);

        await Assert.That(both).IsEqualTo("remove add");
        await Assert.That(little.Action).IsEqualTo(Change.Replaced);

        var (nothing, one) = await run(0);

        await Assert.That(one).IsEqualTo("remove");
        await Assert.That(nothing.Ran.Count).IsEqualTo(2);
        await Assert.That(nothing.Ran[1].ExitCode).IsNull();
        await Assert.That(nothing.Action).IsEqualTo(Change.Failed);
        await Assert.That(nothing.After.State).IsEqualTo(State.Absent);
        await Assert.That(nothing.Error).IsEqualTo("claude.exe could not be started for writing the entry: the 30 s allowed had run out. The old entry was removed before that, and no new one was found.");
    }

    /// <summary>Reading Codex back is a command too, so with nothing left it is not started.</summary>
    [Test]
    public async Task ACodexEntryAlreadyRemovedReadsUnreadableWhenNothingIsLeft()
    {
        using var bench = Bench.Create("timetakeover");

        bench.WriteCodexEntry(bench.CodexHome, @"D:\Other\demo-mcp.exe");
        bench.Spend("remove", 30);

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
        await Assert.That(nothing.Error).IsEqualTo("codex.exe could not be started for writing the entry: the 30 s allowed had run out. The old entry was removed before that, and whether there is a new one is not known.");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ContainsKey("demo")).IsFalse();
    }

    [Test]
    public async Task AReadIsStartedWhileAnythingIsLeft()
    {
        static Task<(HarnessResult Result, string Verbs)> run(double left) => RunAsync(left, "list", "status", "codex");

        var (little, both) = await run(0.01);

        await Assert.That(both).IsEqualTo("list get");
        await Assert.That(little.Before.Held.Settings!.Error).IsNull();

        var (nothing, one) = await run(0);

        await Assert.That(one).IsEqualTo("list");
        await Assert.That(nothing.Ran.Count).IsEqualTo(2);
        await Assert.That(nothing.Ran[1].ExitCode).IsNull();
        await Assert.That(nothing.Before.Held.Settings!.Error!).Contains("could not be started: the 30 s allowed had run out");
    }

    /// <summary>One call with this much of its 30 s left after the first command with this verb. Only for an add is there no entry before.</summary>
    private static async Task<(HarnessResult Result, string Verbs)> RunAsync(double left, string verb, string command, string harness, params string[] options)
    {
        using var bench = Bench.Create("timeleft");

        if (verb is not "add")
        {
            Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
            bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        }

        bench.Spend(verb, 30 - left);

        var run = await bench.RunAsync([command, "--name", "demo", "--harness", harness, "--owned-root", bench.Root, .. options, "--", bench.Server]);

        return (run.Results[0], string.Join(' ', bench.Runner.Verbs));
    }

    /// <summary>A clock on which 999 ms pass with each look at it.</summary>
    private sealed class RunningClock : TimeProvider
    {
        private long _passed;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _passed += 999;
    }
}
