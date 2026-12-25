// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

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
        string[] register = ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=Wq7\"Zx\\Yk" + new string('k', longer)];

        if (replace)
        {
            _ = await bench.RunAsync([.. register, "--", bench.Server]);
        }

        bench.Variables[AppServerModel.ModeVariable] = "crash-quote-config";

        string[] options = replace ? ["--replace"] : ["--codex-tool-timeout", "700"];
        var result = (await bench.RunAsync([.. register, .. options, "--", bench.Server])).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)];

        await Assert.That(texts.Any(text => text?.Contains("TOML parse error at line", StringComparison.Ordinal) is true)).IsTrue();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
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

        bench.Runner.Answer = arguments => ClientModel.Overrides(arguments).Command is [_, var called, ..] && called == verb
            ? new RunOutcome(1, "TOML parse error at line 4, column 1\n  |\n4 | DEMO_TOKEN = 'Wq7\"Zx\\Yk'\n  | ^", false, null) { Printed = string.Empty }
            : null;

        var result = (await bench.RunAsync(["register", "--name", "demo", "--client", "codex", "--scope", "user", "--owned-root", bench.Root, "--env", "DEMO_TOKEN=Wq7\"Zx\\Yk", "--codex-tool-timeout", "700", "--", bench.Server])).Results[0];
        string?[] texts = [result.Said, result.Error, result.Manual, result.Before.Codex?.Error, result.After.Codex?.Error, .. result.Advice.Select(item => item.Text)];

        await Assert.That(texts.Any(text => text?.Contains("TOML parse error at line", StringComparison.Ordinal) is true)).IsTrue();
        await Assert.That(texts.Where(text => text?.Contains("Wq7", StringComparison.Ordinal) is true)).IsEmpty();
    }
}
