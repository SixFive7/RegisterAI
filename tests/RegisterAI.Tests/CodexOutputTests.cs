// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>What Codex prints when a call fails can quote config.toml, and with it the values of variables.</summary>
internal sealed class CodexOutputTests
{
    /// <summary>
    /// The app-server stops at its first write, which is a setting of a new entry or the entry in place, and quotes
    /// config.toml. With 400 letters more, the value is longer than the 300 characters that RegisterAI repeats.
    /// </summary>
    [Test]
    [Arguments(false, 0)]
    [Arguments(false, 400)]
    [Arguments(true, 0)]
    public async Task APanicThatQuotesTheConfigurationIsQuotedWithoutAVariablesValue(bool replace, int longer)
    {
        using var bench = Bench.Create("codexpanic");
        string[] register = ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=Wq7\"Zx\\Yk" + new string('k', longer)];

        if (replace)
        {
            _ = await bench.RunAsync([.. register, "--", bench.Server]);
        }

        bench.Variables[AppServerModel.ModeVariable] = "crash-quote-config";

        string[] options = replace ? ["--replace"] : ["--tool-timeout", "700"];
        var result = (await bench.RunAsync([.. register, .. options, "--", bench.Server])).Results[0];

        await Assert.That(ResultText.All(result)).Contains("TOML parse error at line");
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7");
    }

    /// <summary>
    /// The message has 180 characters before the value, and RegisterAI cuts a message at 200. The other values have
    /// two lines, or end in a line feed.
    /// </summary>
    [Test]
    [Arguments("Wq7\nZx9")]
    [Arguments("Wq7-0123456789-0123456789-0123456789")]
    [Arguments("Wq7-Zx9\n")]
    public async Task ARefusedSettingIsReportedWithoutAVariablesValue(string value)
    {
        using var bench = Bench.Create("codexrepeat");
        bench.Variables[AppServerModel.ModeVariable] = "refuse-repeat";

        var result = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=" + value, "--tool-timeout", "700", "--", bench.Server])).Results[0];

        await Assert.That(result.Error!).Contains("Codex refused the write: Invalid configuration: ");
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7").And.DoesNotContain("Zx9");
    }

    [Test]
    [Arguments("get")]
    [Arguments("list")]
    public async Task AFailedReadThatQuotesAVariablesValueIsQuotedWithoutIt(string verb)
    {
        using var bench = Bench.Create("codexread");

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, var called, ..] && called == verb
            ? new RunOutcome(1, "TOML parse error at line 4, column 1\n  |\n4 | DEMO_TOKEN = 'Wq7\"Zx\\Yk'\n  | ^", false, null) { Printed = string.Empty }
            : null;

        var result = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=Wq7\"Zx\\Yk", "--tool-timeout", "700", "--", bench.Server])).Results[0];

        await Assert.That(ResultText.All(result)).Contains("TOML parse error at line");
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7");
    }

    /// <summary>The read of the settings is held each time, and the list only from its second time on, after the entry was written.</summary>
    [Test]
    [Arguments("get", 1, 6)]
    [Arguments("list", 2, 1)]
    public async Task AReadThatIsHeldGivesThatAsTheReason(string verb, int from, int exitCode)
    {
        const string Held = "(its output could not be read to its end, because a process it started still holds it)";
        using var bench = Bench.Create("codexheld");
        var calls = 0;

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, var called, ..] && called == verb && ++calls >= from
            ? new RunOutcome(0, Held, false, null) { Printed = string.Empty, Held = true }
            : null;

        var run = await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--", bench.Server]);

        await Assert.That(run.ExitCode).IsEqualTo(exitCode);
        await Assert.That(run.Results[0].Error!).Contains("exited 0, saying: " + Held);
        await Assert.That(run.Results[0].Error!).DoesNotContain("did not take");
    }

    /// <summary>A command can lose the line feed at the end of a value, or end the lines of a value in another way. A value of short lines is found as a whole.</summary>
    [Test]
    [Arguments("Wq7-Zx9\n", "cannot set Wq7-Zx9")]
    [Arguments("Wq\nZx\n", "cannot set Wq\nZx")]
    [Arguments("Wq\r\nZx", "cannot set \"Wq\\r\\nZx\"")]
    [Arguments("Wq7-Zx9\nWq7-Zx8", "cannot set Wq7-Zx9\r\nWq7-Zx8")]
    public async Task AValueIsFoundInWhatACommandPrinted(string value, string printed)
    {
        using var bench = Bench.Create("codexprinted");
        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "add", ..]
            ? new RunOutcome(1, printed, false, null) { Printed = printed }
            : null;

        var result = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=" + value, "--replace", "--", bench.Server])).Results[0];

        await Assert.That(ResultText.All(result)).DoesNotContain("Wq");
        await Assert.That(ResultText.All(result)).Contains("cannot set <redacted>").Or.Contains("cannot set \"<redacted>");
    }

    /// <summary>RegisterAI is not given the old value, so it leaves out the whole line that Codex quotes.</summary>
    [Test]
    [Arguments("crash-quote-config")]
    [Arguments("refuse-quote-config")]
    public async Task ARewriteThatChangesAVariableDoesNotRepeatItsOldValue(string mode)
    {
        using var bench = Bench.Create("codexoldvalue");
        string[] register(string value) => ["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=" + value, "--replace", "--", bench.Server];

        _ = await bench.RunAsync(register("old-value-Wq7"));
        bench.Variables[AppServerModel.ModeVariable] = mode;

        var result = (await bench.RunAsync(register("new-value-Zx9"))).Results[0];

        await Assert.That(ResultText.All(result)).Contains("TOML parse error at line");
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7").And.DoesNotContain("Zx9");
    }

    /// <summary>RegisterAI knows no value in a file that Codex cannot read, so it leaves out every line that the error quotes.</summary>
    [Test]
    [Arguments("status", "\n")]
    [Arguments("unregister", "\n")]
    [Arguments("register", "\n")]
    [Arguments("status", "\r\n")]
    public async Task ALineOfAConfigurationCodexCannotReadIsNotRepeated(string verb, string end)
    {
        using var bench = Bench.Create("codexbroken");
        string[] lines = ["Error: TOML parse error at line 11, column 9", "   |", "10 | [mcp_servers.other.env]", "11 | OTHER_TOKEN = \"Wq7 | Zx9", "   |               ^", "invalid basic string"];

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "list", ..]
            ? new RunOutcome(1, string.Join(end, lines), false, null) { Printed = string.Empty }
            : null;

        string[] command = verb is "register" ? ["--", bench.Server] : [];
        var result = (await bench.RunAsync([verb, "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, .. command])).Results[0];

        await Assert.That(result.Error!).Contains("TOML parse error at line 11, column 9");
        await Assert.That(result.Error!).Contains("11 | <redacted>");
        await Assert.That(result.Error!).Contains("invalid basic string");
        await Assert.That(ResultText.All(result)).DoesNotContain("Wq7").And.DoesNotContain("Zx9");
    }

    /// <summary>The list holds the variables of every server, and RegisterAI was given none of their values.</summary>
    [Test]
    [Arguments("exit")]
    [Arguments("time")]
    [Arguments("not-utf8")]
    public async Task AListThatFailsAfterItWasPrintedIsNotRepeated(string how)
    {
        using var bench = Bench.Create("codexlistfails");
        const string List = "[{\"name\":\"other\",\"transport\":{\"type\":\"stdio\",\"command\":\"x.exe\",\"env\":{\"OTHER_TOKEN\":\"Wq7-Zx9\"}}}]";

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "list", ..]
            ? new RunOutcome(how is "exit" ? 1 : how is "time" ? null : 0, List + "\nError: it broke", how is "time", null) { Printed = List, NotUtf8 = how is "not-utf8" }
            : null;

        var result = (await bench.RunAsync(["status", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root])).Results[0];

        await Assert.That(result.Error!).DoesNotContain("OTHER_TOKEN");
        await Assert.That(result.Error!).EndsWith(", saying: Error: it broke.");
    }

    /// <summary>
    /// The error for a value of a wrong kind names the value in the sentence itself. The first three are as
    /// codex-cli 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 printed them on 2026-12-25, the third as a line of JSON
    /// from its app-server.
    /// </summary>
    [Test]
    [Arguments("invalid type: string \"TOKEN=Wq7\", expected a map\n    in `mcp_servers.other.env`", "invalid type: string <redacted>, expected a map in `mcp_servers.other.env`")]
    [Arguments("invalid type: integer `987654321`, expected a string\n    in `mcp_servers.other.env.TOKEN`", "invalid type: integer <redacted>, expected a string in `mcp_servers.other.env.TOKEN`")]
    [Arguments("{\"details\":\"3:7: invalid type: string \\\"TOKEN=Wq7\\\", expected a map\"}", "{\"details\":\"3:7: invalid type: string <redacted>, expected a map\"}")]
    [Arguments("invalid value: string \"a\\\"Wq7, expected b\", expected a path", "invalid value: string <redacted>, expected a path")]
    [Arguments("invalid type: floating point `1.5`", "invalid type: floating point <redacted>")]
    [Arguments("invalid type: map, expected a string\n    in `mcp_servers.other.env.TOKEN`", "invalid type: map, expected a string in `mcp_servers.other.env.TOKEN`")]
    public async Task AValueOfAWrongKindIsNotRepeated(string message, string shown)
    {
        using var bench = Bench.Create("codexwrongkind");

        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "list", ..]
            ? new RunOutcome(1, message, false, null) { Printed = string.Empty }
            : null;

        var result = (await bench.RunAsync(["status", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root])).Results[0];

        await Assert.That(result.Error!).EndsWith(", saying: " + shown + ".");
    }
}
