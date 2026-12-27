// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// RegisterAI writes the caller's own Codex entry again in place, through one config/batchWrite of its command,
/// arguments and variables. To remove the entry and add it again would drop every other key of its table.
/// </summary>
internal sealed class CodexRewriteTests
{
    private const string NotSet = "settings-not-set";

    /// <summary>Without --replace it is the new path of the command that asks for the rewrite.</summary>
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

    /// <summary>What the table holds was chosen for another server.</summary>
    [Test]
    public async Task AForeignEntryTakenOverIsWrittenAfreshAndPassesNothingOn()
    {
        using var bench = Bench.Create("codexforeign");

        bench.WriteCodexEntry(bench.CodexHome, Path.Combine(bench.Profile, "elsewhere", "other-mcp.exe"));
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());

        var result = (await bench.RunAsync(Register(bench, ["--take-over"]))).Results[0];

        await Assert.That(result.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(result.Before.Held.Settings).IsNull();
        await Assert.That(result.Action).IsEqualTo(Change.Replaced);
        await Assert.That(result.After.Held).IsEqualTo(new Held("approve", new EntrySettings(null, null)));
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list remove add list get app-server get");
        await Assert.That(Kept(CodexModel.LoadServers(bench.CodexHome)["demo"]!.AsObject())).IsEqualTo("default_tools_approval_mode=\"approve\"");
        await Assert.That(result.Advice.Any(item => item.Code == NotSet)).IsFalse();
    }

    /// <summary>The silent app-server uses up the time. The entry is then not read back, and the error says that nothing was written.</summary>
    [Test]
    [Arguments("no-batch-write", "30", "Codex refused the write: Invalid request: unknown variant `config/batchWrite`", "The entry is as it was. Try again. If it keeps failing, update Codex.", "list get app-server list")]
    [Arguments("refuse-batch", "30", "Codex refused the write: Invalid configuration: the fake app-server was told to refuse", "The entry is as it was. Try again. If it keeps failing, update Codex.", "list get app-server list")]
    [Arguments("crash", "30", "'codex app-server' exited 101", "The entry is as it was. Try again. If it keeps failing, update Codex.", "list get app-server list")]
    [Arguments("absent", "30", "'codex app-server' exited 1, saying: Error: stdin is not a terminal", "The entry is as it was. Try again. If it keeps failing, update Codex.", "list get app-server list")]
    [Arguments("silent", "1", "'codex app-server' did not answer in time and was stopped", "Nothing was written. Try again.", "list get app-server")]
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
        await Assert.That(result.Error!).EndsWith(". " + rest);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo(verbs);
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
        await Assert.That(result.Manual!).Contains("mcp add demo");
        await Assert.That(result.Advice).IsEmpty();
    }

    /// <summary>Only the value of a variable is new, so that value shows whether Codex took the write. Where it was the same before, it shows nothing.</summary>
    [Test]
    [Arguments("ignore-batch", "hush-old", "took the entry's command, arguments and variables in place, but the entry is not as it was written: variables with another value: TOKEN.")]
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
        await Assert.That(result.Error).IsEqualTo(error is null ? null : $"Codex's app-server {error} Try again. If it keeps failing, update Codex.");
        await Assert.That(string.Join(' ', [result.Error, result.Said, .. result.Advice.Select(advice => advice.Text)])).DoesNotContain("hush");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome)["demo"]!["env"]!.ToJsonString()).IsEqualTo($"{{\"TOKEN\":\"{(error is null ? "hush-new" : had)}\"}}");
    }

    /// <summary>The app-server stopped after the write was sent, so without the read nobody knows whether Codex took it.</summary>
    [Test]
    public async Task AWriteInPlaceThatCannotBeReadBackFails()
    {
        using var bench = Bench.Create("codexunreadback");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "crash";

        var lists = 0;

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "list", ..] && ++lists is 2 ? new RunOutcome(1, "the fake list was told to fail", false, null) { Printed = string.Empty } : null;

        var before = CodexModel.LoadServers(bench.CodexHome).ToJsonString();
        var result = (await bench.RunAsync(Register(bench, ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).Contains("the fake app-server was told to crash. The entry could not be read afterwards, so whether it was written is not known. What Codex has registered is not known: 'codex mcp list --json' exited 1, saying: the fake list was told to fail. Try again. If it keeps failing, update Codex.");
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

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

    [Test]
    public async Task AWriteInPlaceThatDoesNotReadBackFails()
    {
        using var bench = Bench.Create("codexignored");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "ignore-batch";

        var result = (await bench.RunAsync(Register(bench, ["--replace"], "--stdio"))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get app-server list");
        await Assert.That(result.Error).IsEqualTo($"Codex's app-server took the entry's command, arguments and variables in place, but the entry is now '{bench.Server}' with 0 argument(s) and 0 variable(s), which is not what was written. Try again. If it keeps failing, update Codex.");
    }

    [Test]
    public async Task TooLateForTheWriteInPlaceNothingIsStartedAndNothingChanges()
    {
        using var bench = Bench.Create("codexinplacelate");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        Bench.SetCodexKeys(bench.CodexHome, PersonsKeys());

        var before = CodexModel.LoadServers(bench.CodexHome).ToJsonString();

        bench.Spend("get", 30 - 2.99);

        var result = (await bench.RunAsync(Register(bench, ["--replace"]))).Results[0];

        await Assert.That(result.Action).IsEqualTo(Change.Failed);
        await Assert.That(result.Error).IsEqualTo("Nothing was changed in Codex: writing the entry again needs 3 s, and 2.9 s of the 30 s allowed was left.");
        await Assert.That(Sequence(bench.Runner.Verbs)).IsEqualTo("list get");
        await Assert.That(result.Said).IsNull();
        await Assert.That(result.Ran[^1].Argv[^1]).IsEqualTo("app-server");
        await Assert.That(result.Ran[^1].ExitCode).IsNull();
        await Assert.That(CodexModel.LoadServers(bench.CodexHome).ToJsonString()).IsEqualTo(before);
    }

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
            "tool_timeout_sec should be 600 and is 700: 'codex app-server' could not be started: writing the settings needs 3 s, and 2.9 s of the 30 s allowed was left");
    }

    /// <summary>
    /// A refusal can repeat what Codex was sent, with characters escaped, and RegisterAI cuts it at 200 characters.
    /// One value here starts with the value of DEMO_USER, and one has only three characters.
    /// </summary>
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

        await Assert.That(result.Action).IsEqualTo(mode is "" ? Change.Replaced : Change.Failed);
        await Assert.That(result.Said).IsNotNull();
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7");
    }

    /// <summary>The value is taken out of what Codex said, and not out of RegisterAI's own words.</summary>
    [Test]
    public async Task AValueThatIsAnEverydayWordLeavesTheSentenceAlone()
    {
        using var bench = Bench.Create("codexword");

        bench.WriteCodexEntry(bench.CodexHome, bench.Server);
        bench.Variables[AppServerModel.ModeVariable] = "refuse-batch";

        var result = (await bench.RunAsync(Register(bench, ["--replace", "--env", "MODE=entry"]))).Results[0];

        await Assert.That(result.Error!).Contains("did not take the entry's command, arguments and variables in place: Codex refused the write: ");
        await Assert.That(result.Error!).EndsWith("The entry is as it was. Try again. If it keeps failing, update Codex.");
    }

    /// <summary>What a person can have set in the entry's table.</summary>
    private static (string Key, JsonNode? Value)[] PersonsKeys() =>
    [
        ("enabled", JsonValue.Create(false)),
        ("disabled_tools", new JsonArray("x")),
        ("tools", new JsonObject { ["send"] = new JsonObject { ["approval_mode"] = "prompt" } }),
        ("default_tools_approval_mode", "prompt"),
        ("env_vars", new JsonArray("DEMO_TOKEN")),
    ];

    private static JsonObject Table((string Key, JsonNode? Value)[] keys) =>
        new([.. keys.Select(pair => KeyValuePair.Create(pair.Key, pair.Value))]);

    /// <summary>The keys beside the command, arguments and variables, as key=JSON.</summary>
    private static string Kept(JsonObject table) =>
        string.Join(' ', table.Where(pair => pair.Key is not ("command" or "args" or "env") && pair.Value is not null).Select(pair => pair.Key + "=" + pair.Value!.ToJsonString()).Order(StringComparer.Ordinal));

    private static string[] Register(Bench bench, string[] options, params string[] arguments) =>
        ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, .. options, "--", bench.Server, .. arguments];

    private static string Sequence(IEnumerable<string> items) => string.Join(' ', items);
}
