// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Tests;

/// <summary>
/// One scope: every entry is the user's, for all of their projects. <c>--scope user</c> is
/// still taken and may be left out; a project's scope is a usage error that says since
/// when, ahead of every other check of the line.
/// </summary>
internal sealed class ScopeTests
{
    /// <summary>
    /// A command line that asks for a project's scope, in any spelling and beside any other
    /// option, is a usage error that says RegisterAI registers for all projects only. That
    /// holds also with an option RegisterAI no longer has after it, <c>--path-folder</c>,
    /// as an older caller's project line carries it.
    /// </summary>
    /// <param name="line">The command line, its words separated by spaces.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(@"status --name demo --scope project --project C:\Apps\Demo")]
    [Arguments(@"status --name demo --project C:\Apps\Demo")]
    [Arguments(@"status --name demo --scope project")]
    [Arguments(@"register --name demo --harness claude-code --scope project --project C:\Apps\Demo -- C:\Apps\Demo\demo-mcp.exe")]
    [Arguments(@"register --name demo --harness codex --scope project --project C:\Apps\Demo --path-folder C:\Apps\Demo -- demo-mcp.exe")]
    [Arguments(@"register --name demo --harness all --owned-root C:\Apps\Demo --scope=project --project=C:\Apps\Demo -- C:\Apps\Demo\demo-mcp.exe")]
    [Arguments(@"unregister --name demo --harness codex --project C:\Apps\Demo --scope project")]
    public async Task AProjectsScopeIsAUsageErrorThatSaysSinceWhen(string line)
    {
        var parsed = CommandLine.Parse(line.Split(' '));

        await Assert.That(parsed.Outcome).IsEqualTo(Outcome.Usage);
        await Assert.That(parsed.Error!).StartsWith("RegisterAI registers for all projects only since 1.0.0");
    }

    /// <summary>
    /// The user's scope is taken with <c>--scope user</c> and without <c>--scope</c>, for
    /// every verb that reads or writes an entry, in the shapes the callers give it; any
    /// other word is not a scope.
    /// </summary>
    /// <param name="line">The command line, its words separated by spaces.</param>
    /// <param name="error">The start of the usage error, or empty when the line is taken.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(@"status --name demo --owned-root C:\Apps\Demo --timeout 30", "")]
    [Arguments(@"status --name demo --scope user", "")]
    [Arguments(@"register --name demo --harness codex --scope user --owned-root C:\Apps\Demo --timeout 30 -- C:\Apps\Demo\demo-mcp.exe", "")]
    [Arguments(@"register --name demo --harness claude-code --owned-root C:\Apps\Demo -- C:\Apps\Demo\demo-mcp.exe", "")]
    [Arguments(@"unregister --name demo --harness codex --scope user --owned-root C:\Apps\Demo --timeout 30 -- C:\Apps\Demo\demo-mcp.exe", "")]
    [Arguments(@"unregister --name demo --harness claude-code", "")]
    [Arguments(@"status --name demo --scope local", "'local' is not a scope. Use user")]
    public async Task TheUsersScopeIsTakenWithOrWithoutTheOption(string line, string error)
    {
        var parsed = CommandLine.Parse(line.Split(' '));

        await Assert.That(parsed.Outcome).IsEqualTo(error.Length is 0 ? Outcome.Run : Outcome.Usage);
        await Assert.That(parsed.Error ?? string.Empty).StartsWith(error);
    }
}
