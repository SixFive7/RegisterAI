// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// What Codex printed when a call failed, as it reaches the result: an error that quotes
/// the config.toml it stopped in shows the values of the entry's variables.
/// </summary>
internal sealed class CodexOutputTests
{
    /// <summary>
    /// An app-server that stops at its first write with a panic that quotes its whole
    /// config.toml is quoted in the result without the values of the entry's variables,
    /// whether it stopped writing a setting of a new entry or writing the caller's own
    /// entry in place; also when the value is so long that the quote is cut in the middle
    /// of it.
    /// </summary>
    /// <param name="replace">Whether the entry is there and rewritten in place; otherwise it is added with a setting.</param>
    /// <param name="longer">How many letters the value has beyond its first nine.</param>
    /// <returns>The test.</returns>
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
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)];

        await Assert.That(texts.Any(text => text?.Contains("TOML parse error at line", StringComparison.Ordinal) is true)).IsTrue();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>
    /// A setting the app-server refuses with a message that repeats the entry's variable is
    /// reported without its value, also when the value has more than one line, when the
    /// message is cut inside it, and when the message ends at the line feed it ends with.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Wq7\nZx9")]
    [Arguments("Wq7-0123456789-0123456789-0123456789")]
    [Arguments("Wq7-Zx9\n")]
    public async Task ARefusedSettingIsReportedWithoutAVariablesValue(string value)
    {
        using var bench = Bench.Create("codexrepeat");
        bench.Variables[AppServerModel.ModeVariable] = "refuse-repeat";

        var result = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=" + value, "--tool-timeout", "700", "--", bench.Server])).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text)];

        await Assert.That(result.Error!).Contains("Codex refused the write: Invalid configuration: ");
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true || text?.Contains("Zx9", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>
    /// A <c>codex mcp get</c> or <c>codex mcp list</c> that fails with an error that quotes a
    /// line of config.toml is quoted without the value of the entry's variable: in the
    /// entry's settings and in the advice about the settings that could not be read back,
    /// or in the error of a run that could not read what Codex has registered.
    /// </summary>
    /// <param name="verb">The command that fails.</param>
    /// <returns>The test.</returns>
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
        string?[] texts = [result.Said, result.Error, result.Manual, result.Before.Held.Settings?.Error, result.After.Held.Settings?.Error, .. result.Advice.Select(item => item.Text)];

        await Assert.That(texts.Any(text => text?.Contains("TOML parse error at line", StringComparison.Ordinal) is true)).IsTrue();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>
    /// A read whose output a process Codex left behind holds gives that as the reason, and
    /// not that Codex printed something else: of the entry's settings, and of the entry once
    /// it is written.
    /// </summary>
    /// <param name="verb">The command that is held.</param>
    /// <param name="from">From which call on.</param>
    /// <param name="exitCode">How the run ends.</param>
    /// <returns>The test.</returns>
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

    /// <summary>A value is found in what a command printed also where that lost the line feed the value ends with.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AValueIsFoundInWhatACommandPrinted()
    {
        using var bench = Bench.Create("codexprinted");
        bench.Runner.Answer = arguments => CodexModel.Overrides(arguments).Command is [_, "add", ..]
            ? new RunOutcome(1, "cannot set Wq7-Zx9", false, null) { Printed = "cannot set Wq7-Zx9" }
            : null;

        var result = (await bench.RunAsync(["register", "--name", "demo", "--harness", "codex", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=Wq7-Zx9\n", "--replace", "--", bench.Server])).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text)];

        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
        await Assert.That(texts.Any(text => text?.Contains("<redacted>", StringComparison.Ordinal) is true)).IsTrue();
    }

    /// <summary>
    /// A rewrite that gives a variable a new value does not repeat the old one, which this
    /// run was not given, when the app-server stops with an error that quotes its line or
    /// refuses the write with one.
    /// </summary>
    /// <param name="mode">What the app-server does.</param>
    /// <returns>The test.</returns>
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
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)];

        await Assert.That(texts.Any(text => text?.Contains("TOML parse error at line", StringComparison.Ordinal) is true)).IsTrue();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true || text?.Contains("Zx9", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>
    /// When Codex cannot read config.toml at all, RegisterAI knows no value in it, so the
    /// lines the error quotes are left out for every verb, whoever's server they are of.
    /// Where the error was and what was wrong stay.
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <param name="end">How the message ends its lines.</param>
    /// <returns>The test.</returns>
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
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text)];

        await Assert.That(result.Error!).Contains("TOML parse error at line 11, column 9");
        await Assert.That(result.Error!).Contains("11 | <redacted>");
        await Assert.That(result.Error!).Contains("invalid basic string");
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true || text?.Contains("Zx9", StringComparison.Ordinal) is true)).IsEmpty();
    }

    /// <summary>
    /// A list that fails after Codex printed it holds the variables of every server with their
    /// values, of which RegisterAI was given none, so nothing of it is repeated. What Codex
    /// wrote beside it is.
    /// </summary>
    /// <param name="how">How it fails.</param>
    /// <returns>The test.</returns>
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
    /// The other shape of Codex's error, for a value of a wrong kind, names the value in the
    /// sentence. It is left out there as well, and its kind and its key stay. A message
    /// without a value in it is not touched.
    /// </summary>
    /// <param name="message">What Codex printed.</param>
    /// <param name="shown">What RegisterAI repeats of it.</param>
    /// <returns>The test.</returns>
    /// <remarks>The first three as codex-cli 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 printed them, measured 2026-12-25; the third is its app-server's warning, a line of JSON.</remarks>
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
