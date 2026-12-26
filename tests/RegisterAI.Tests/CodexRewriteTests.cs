// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// A rewrite of the caller's own Codex entry, against the harness model in process. It is
/// written in place, through one <c>config/batchWrite</c> of its command, arguments and
/// variables, so every other key of its table stays. When the app-server does not take
/// that write the run fails, and the entry is as it was: it is never removed and added
/// again, which would drop those keys.
/// </summary>
internal sealed class CodexRewriteTests
{
    private const string NotSet = "settings-not-set";

    /// <summary>
    /// A rewrite with <c>--replace</c> or for a new command writes the entry in place: one
    /// conversation with the app-server and no remove or add. The command,
    /// the arguments and the variables are as asked, a variable of the old entry is gone,
    /// and everything else a person set in the table stays: <c>enabled = false</c>, the
    /// disabled tools, a rule for one tool, the approval and the variables passed through.
    /// </summary>
    /// <param name="replace">Whether <c>--replace</c> asks for it; otherwise the command moved.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ARewriteOfTheCallersOwnEntryIsWrittenInPlaceAndKeepsEveryOtherKey(bool replace)
    {
        using var bench = Bench.Create("codexinplace");
        var home = bench.CodexHome;

        bench.WriteCodexEntry(home, replace ? bench.Server : Path.Combine(bench.Root, "old", "demo-mcp.exe"));
        Bench.SetCodexKeys(home, [.. PersonsKeys(), ("env", new JsonObject { ["OLD"] = "1" })]);

        var result = (await bench.RunAsync(Register(bench, replace ? ["--replace", "--env", "NEW=2"] : ["--env", "NEW=2"], "--stdio"))).Results[0];
        var entry = CodexModel.LoadServers(home)["demo"]!.AsObject();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Error).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(entry["command"]!.GetValue<string>()).IsEqualTo(bench.Server);
        await Assert.That(entry["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(entry["env"]!.ToJsonString()).IsEqualTo("{\"NEW\":\"2\"}");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table(PersonsKeys())));
        await Assert.That(result.After.Held.ToolApproval).IsEqualTo("prompt");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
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

        var result = (await bench.RunAsync(Register(bench, ["--take-over"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list remove add list get app-server get");
        await Assert.That(Kept(CodexModel.LoadServers(bench.CodexHome)["demo"]!.AsObject())).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
    }

    /// <summary>
    /// When the app-server does not take the write in place, or cannot be talked to at all,
    /// the run fails with exit code 1 and every key of the entry is as it was. The error
    /// says why in Codex's own words, that the entry is as it was, and what a person can do;
    /// where nothing is left to read the entry back with, it says that nothing was written.
    /// </summary>
    /// <param name="mode">How the app-server misbehaves.</param>
    /// <param name="timeout">The run's <c>--timeout</c>.</param>
    /// <param name="why">What the error says of it.</param>
    /// <param name="rest">What the error says after that.</param>
    /// <param name="verbs">The calls of the run.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("no-batch-write", "30", "Codex refused the write: Invalid request: unknown variant `config/batchWrite`", "The entry is as it was. Run it again, after an update of Codex if it keeps failing.", "list get app-server list")]
    [Arguments("refuse-batch", "30", "Codex refused the write: Invalid configuration: the fake app-server was told to refuse", "The entry is as it was. Run it again, after an update of Codex if it keeps failing.", "list get app-server list")]
    [Arguments("crash", "30", "'codex app-server' exited 101", "The entry is as it was. Run it again, after an update of Codex if it keeps failing.", "list get app-server list")]
    [Arguments("absent", "30", "'codex app-server' exited 1, saying: Error: stdin is not a terminal", "The entry is as it was. Run it again, after an update of Codex if it keeps failing.", "list get app-server list")]
    [Arguments("silent", "1", "'codex app-server' did not answer in time and was stopped", "Nothing was written. Run it again with a larger --timeout.", "list get app-server")]
    public async Task AWriteInPlaceCodexDoesNotTakeFailsAndLeavesTheEntryAsItWas(string mode, string timeout, string why, string rest, string verbs)
    {
        using var bench = Bench.Create("codexnottaken");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var before = CodexModel.LoadServers(bench.CodexHome).ToJsonString();
        var run = await bench.RunAsync(Register(bench, ["--replace", "--timeout", timeout], "--stdio"));
        var result = run.Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error!).StartsWith("Codex's app-server ");
        await Assert.That(result.Error!).Contains("the entry's command, arguments and variables in place: " + why);
        await Assert.That(result.Error!).EndsWith(". " + rest + " To write the entry afresh, run unregister and then register; every other key of its table is then gone.");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
        await Assert.That(result.Manual!).Contains("mcp add demo");
        await Assert.That(result.Advice).IsEmpty();
    }

    /// <summary>
    /// Where only a variable's value is new, that value says whether the write was taken: one
    /// Codex says it took and did not write fails, and so does one it was stopped before,
    /// while one it wrote and never answered counts. No value is shown.
    /// </summary>
    /// <param name="mode">How the app-server misbehaves.</param>
    /// <param name="had">The value before.</param>
    /// <param name="error">What the error says after its first words, null for none.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("ignore-batch", "hush-old", "took the entry's command, arguments and variables in place, but the entry does not read back as written: variables with another value: TOKEN.")]
    [Arguments("crash", "hush-old", "stopped before it said whether it took the entry's command, arguments and variables in place: 'codex app-server' exited 101, and it ended its output without answering the write, saying: thread 'main' panicked at app-server/src/config.rs:1:1: the fake app-server was told to crash. The entry is as it was.")]
    [Arguments("crash", "hush-new", "stopped before it said whether it took the entry's command, arguments and variables in place: 'codex app-server' exited 101, and it ended its output without answering the write, saying: thread 'main' panicked at app-server/src/config.rs:1:1: the fake app-server was told to crash. The entry is as it was.")]
    [Arguments("crash-after-batch", "hush-old", null)]
    public async Task AWriteInPlaceOfANewValueIsKnownByThatValue(string mode, string had, string? error)
    {
        using var bench = Bench.Create("codexvalue");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, [.. PersonsKeys(), ("env", new JsonObject { ["TOKEN"] = had })]);
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = (await bench.RunAsync(Register(bench, ["--replace", "--env", "TOKEN=hush-new"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(error is null ? Change.Replaced : Change.Failed);
        await Assert.That(result.Error).IsEqualTo(error is null ? null : $"Codex's app-server {error} Run it again, after an update of Codex if it keeps failing. To write the entry afresh, run unregister and then register; every other key of its table is then gone.");
        await Assert.That(string.Join(' ', [result.Error, result.Said, .. result.Advice.Select(advice => advice.Text)])).DoesNotContain("hush");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome)["demo"]!["env"]!.ToJsonString()).IsEqualTo($"{{\"TOKEN\":\"{(error is null ? "hush-new" : had)}\"}}");
    }

    /// <summary>
    /// An app-server that stopped after the write in place was sent, where the entry then
    /// cannot be read back, leaves it unknown whether the write was taken: the run fails,
    /// and the error says that, with the reason the read gave.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceThatCannotBeReadBackFails()
    {
        using var bench = Bench.Create("codexunreadback");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "crash";

        var lists = 0;

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "list", ..] && ++lists is 2 ? new RunOutcome(1, "the fake list was told to fail", false, null) { Printed = "the fake list was told to fail" } : null;

        var before = CodexModel.LoadServers(bench.CodexHome).ToJsonString();
        var result = (await bench.RunAsync(Register(bench, ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).Contains("the fake app-server was told to crash. The entry could not be read back, so whether it was written is not known: 'codex mcp list --json' exited 1, saying: the fake list was told to fail, so what Codex has registered is not known. Run it again, after an update of Codex if it keeps failing.");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

    /// <summary>
    /// An app-server that wrote the entry in place and stopped before it answered is read
    /// back: the entry reads as asked and no longer as before, so the write was taken.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceTakenButNotAnsweredIsKnownByHowTheEntryReadsBack()
    {
        using var bench = Bench.Create("codextakenmute");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());
        bench.Variables[AppServerModel.ModeVariable] = "crash-after-batch";

        var result = (await bench.RunAsync(Register(bench, ["--replace"], "--stdio"))).Results[0];
        var entry = CodexModel.LoadServers(bench.CodexHome)["demo"]!.AsObject();

        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Error).IsNull();
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get");
        await Assert.That(entry["args"]!.ToJsonString()).IsEqualTo("[\"--stdio\"]");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table(PersonsKeys())));
    }

    /// <summary>
    /// When Codex answers that it took the write in place and the entry does not read back
    /// as asked, the run fails, and the error says how the entry reads.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AWriteInPlaceThatDoesNotReadBackFails()
    {
        using var bench = Bench.Create("codexignored");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "ignore-batch";

        var result = (await bench.RunAsync(Register(bench, ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).IsEqualTo($"Codex's app-server took the entry's command, arguments and variables in place, but the entry reads back as '{bench.Server}' with 0 argument(s) and 0 variable(s), not as written. Run it again, after an update of Codex if it keeps failing. To write the entry afresh, run unregister and then register; every other key of its table is then gone.");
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

        var before = CodexModel.LoadServers(bench.CodexHome).ToJsonString();

        bench.Clock = clock;
        Spend(bench, clock, "get", 30 - 2.99);

        var result = (await bench.RunAsync(Register(bench, ["--replace"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Error).IsEqualTo("codex.exe was not started: writing the entry again needs 3 s, and 2.9 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(result.Said).IsNull();
        await Assert.That(result.Ran[^1].Argv[^1]).IsEqualTo("app-server");
        await Assert.That(result.Ran[^1].ExitCode).IsNull();
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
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

        var run = await bench.RunAsync(Register(bench, ["--replace", "--tool-timeout", "600"]));
        var result = run.Results[0];
        var entry = CodexModel.LoadServers(bench.CodexHome)["demo"]!.AsObject();

        await Assert.That(run.ExitCode).IsEqualTo(6);
        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.Said!).DoesNotContain("config/value/write");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list get get");
        await Assert.That(Kept(entry)).IsEqualTo(Kept(Table([.. PersonsKeys(), ("tool_timeout_sec", 700)])));
        await Assert.That(result.Advice.Single(item => item.Code == NotSet).Text).Contains(
            "tool_timeout_sec asked 600, reads 700: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the run's --timeout of 30 s was left");
    }

    /// <summary>
    /// The value of a variable reaches no part of the result, whether the write in place is
    /// taken or refused with a message that repeats what it was sent: with a quote, a
    /// backslash, a tab or a line's end in the value, which such a message writes escaped,
    /// when another variable's value is the first part of it, when it has three characters,
    /// and when it is so long that the message is cut in the middle of it.
    /// </summary>
    /// <param name="mode">How the app-server answers.</param>
    /// <param name="value">The value, before the letters that make it longer.</param>
    /// <param name="longer">How many letters.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", "Wq7\"Zx\\Yk", 0)]
    [Arguments("refuse-batch", "Wq7\"Zx\\Yk", 0)]
    [Arguments("refuse-batch", "Wq7\"Zx\\Yk", 250)]
    [Arguments("refuse-batch", "Wq7\tZx\nYk\r\n", 0)]
    [Arguments("refuse-batch", "Wq7\rZx", 0)]
    [Arguments("refuse-batch", "demo-userWq7", 0)]
    [Arguments("refuse-batch", "Wq7", 0)]
    public async Task AVariablesValueReachesNoPartOfTheResult(string mode, string value, int longer)
    {
        using var bench = Bench.Create("codexsecret");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = (await bench.RunAsync(Register(bench, ["--replace", "--env", "DEMO_USER=demo-user", "--env", "DEMO_TOKEN=" + value + new string('k', longer)]))).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)];

        await Assert.That(result.Action).IsEqualTo(mode is "" ? Change.Replaced : Change.Failed);
        await Assert.That(result.Said).IsNotNull();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>A variable's value that is an everyday word is taken out of what Codex said, and not out of RegisterAI's own sentence.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AValueThatIsAnEverydayWordLeavesTheSentenceAlone()
    {
        using var bench = Bench.Create("codexword");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "refuse-batch";

        var result = (await bench.RunAsync(Register(bench, ["--replace", "--env", "MODE=entry"]))).Results[0];

        await Assert.That(result.Error!).Contains("did not take the entry's command, arguments and variables in place: Codex refused the write: ");
        await Assert.That(result.Error!).EndsWith("To write the entry afresh, run unregister and then register; every other key of its table is then gone.");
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

    private static string[] Register(Bench bench, string[] options, params string[] arguments) =>
        ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, .. options, "--", bench.Server, .. arguments];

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
