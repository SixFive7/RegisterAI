// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests;

/// <summary>
/// A server's name and a variable's name are checked to their last character: a line feed
/// at the end is not let through, as a pattern that ends in <c>$</c> lets it through in .NET.
/// </summary>
internal sealed class NameCheckTests
{
    /// <summary>A name that ends in a line feed is a usage error, and the same name without it is taken.</summary>
    /// <param name="name">The name.</param>
    /// <param name="taken">Whether it is taken.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("demo", true)]
    [Arguments("demo\n", false)]
    [Arguments("demo\r\n", false)]
    [Arguments("\ndemo", false)]
    public async Task AServerNameIsCheckedToItsLastCharacter(string name, bool taken)
    {
        var parsed = CommandLine.Parse(["register", "--name", name, "--harness", "codex", "--scope", "user", "--dry-run", "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        await Assert.That(parsed.Outcome is not Outcome.Usage).IsEqualTo(taken);

        if (!taken)
        {
            await Assert.That(parsed.Error!).Contains("is not a server name");
        }
    }

    /// <summary>A variable's name that ends in a line feed is a usage error, and the same name without it is taken.</summary>
    /// <param name="pair">The variable as given to <c>--env</c>.</param>
    /// <param name="taken">Whether it is taken.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("DEMO_TOKEN=value", true)]
    [Arguments("DEMO_TOKEN\n=value", false)]
    [Arguments("DEMO_TOKEN\r\n=value", false)]
    public async Task AVariableNameIsCheckedToItsLastCharacter(string pair, bool taken)
    {
        var parsed = CommandLine.Parse(["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--env", pair, "--dry-run", "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        await Assert.That(parsed.Outcome is not Outcome.Usage).IsEqualTo(taken);

        if (!taken)
        {
            await Assert.That(parsed.Error!).Contains("--env needs KEY=VALUE");
        }
    }
}
