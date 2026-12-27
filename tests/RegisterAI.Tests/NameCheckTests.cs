// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests;

/// <summary>In .NET a pattern that ends in $ lets a line feed at the end through. These names are checked to their last character.</summary>
internal sealed class NameCheckTests
{
    [Test]
    [Arguments("demo", "DEMO_TOKEN=value", null)]
    [Arguments("demo\n", "DEMO_TOKEN=value", "is not a server name")]
    [Arguments("demo\r\n", "DEMO_TOKEN=value", "is not a server name")]
    [Arguments("\ndemo", "DEMO_TOKEN=value", "is not a server name")]
    [Arguments("demo", "DEMO_TOKEN\n=value", "--env needs KEY=VALUE")]
    [Arguments("demo", "DEMO_TOKEN\r\n=value", "--env needs KEY=VALUE")]
    public async Task ANameIsCheckedToItsLastCharacter(string name, string pair, string? error)
    {
        var parsed = CommandLine.Parse(["register", "--name", name, "--env", pair, "--dry-run", "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        await Assert.That(parsed.Outcome is Outcome.Usage).IsEqualTo(error is not null);
        await Assert.That(parsed.Error ?? string.Empty).Contains(error ?? string.Empty);
    }
}
