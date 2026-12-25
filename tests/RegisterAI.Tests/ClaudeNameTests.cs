// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// A server whose name holds <c>__</c> or ends in <c>_</c> gets no rule in Claude Code's
/// settings.json, and none of its rules are taken out. Claude Code 2.1.353 reads
/// <c>mcp__demo__x__*</c> as a rule for the tools of the server <c>demo</c> whose names
/// begin with <c>x__</c>, <c>mcp__demo___*</c> as one for those of <c>demo</c> that begin
/// with <c>_</c>, and an ask rule <c>mcp__demo__x</c> as one for the tool <c>x</c> of
/// <c>demo</c>: such a rule is another server's as well.
/// </summary>
internal sealed class ClaudeNameTests
{
    private const string NotSet = "settings-not-set";

    /// <summary>
    /// Register writes no rule for such a name, by default or with <c>approve</c>, and says
    /// why; <c>approve</c> leaves an ask rule that names a tool of the shorter server, and
    /// <c>unset</c> and unregister leave an allow rule of the form register would write.
    /// The entry is registered all the same, with exit code 6 where an approval was wanted.
    /// </summary>
    /// <param name="name">The server's name.</param>
    /// <param name="server">The server Claude Code reads the rule as one for.</param>
    /// <param name="tools">The tools of that server the rule matches.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("demo__x", "demo", "x__*")]
    [Arguments("demo_", "demo", "_*")]
    [Arguments("a__b__c", "a", "b__c__*")]
    public async Task ANameClaudeCodeReadsAsAnotherServersGetsNoRule(string name, string server, string tools)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var bench = Bench.Create("claude-name");
        var settings = bench.ClaudeSettingsFile;
        var why = $"Claude Code reads the rule mcp__{name}__* as one for the tools of the server '{server}' whose names match '{tools}' as well";

        var run = await bench.RunAsync(Register(bench, name));
        var added = run.Results[0];

        await Assert.That(run.ExitCode).IsEqualTo(6);
        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(File.Exists(settings)).IsFalse();
        await Assert.That(added.Advice.Single(item => item.Code is NotSet).Text).IsEqualTo(
            $"RegisterAI wrote no approval of this server's tools into '{settings}': {why}, and would approve them too. A server whose name holds '__' or ends in '_' gets no rule; with a name without them it gets one.");
        await Assert.That(added.Error).IsEqualTo(added.Advice.Single(item => item.Code is NotSet).Text);

        var text = $"{{\n  \"permissions\": {{\n    \"allow\": [\n      \"mcp__{name}__*\"\n    ],\n    \"ask\": [\n      \"mcp__{name}\"\n    ]\n  }}\n}}\n";
        await File.WriteAllTextAsync(settings, text);

        var approved = (await bench.RunAsync(Register(bench, name, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(approved.Advice.Single(item => item.Code is NotSet).Text).StartsWith($"RegisterAI wrote no approval of this server's tools into '{settings}': {why}");
        await Assert.That(approved.Error).IsEqualTo(approved.Advice.Single(item => item.Code is NotSet).Text);

        var unset = (await bench.RunAsync(Register(bench, name, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(unset.Advice.Single(item => item.Code is NotSet).Text).IsEqualTo(
            $"RegisterAI took no rule out of '{settings}': {why}, so a rule of that form may be that server's. A server whose name holds '__' or ends in '_' gets no rule from RegisterAI.");
        await Assert.That(unset.Error).IsNull();

        var removed = (await bench.RunAsync(["unregister", "--name", name, "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root])).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(removed.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

    /// <summary>A name without <c>__</c> that does not end in <c>_</c> is read as its own server's, and gets the rule.</summary>
    /// <param name="name">The server's name.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("demo")]
    [Arguments("demo_x")]
    [Arguments("_demo")]
    [Arguments("demo-x")]
    [Arguments("a_b_c")]
    public async Task ANameClaudeCodeReadsAsItsOwnGetsTheRule(string name)
    {
        using var bench = Bench.Create("claude-name-own");

        var result = (await bench.RunAsync(Register(bench, name))).Results[0];

        await Assert.That(ClaudeSettings.ReadAsAnother(name)).IsNull();
        await Assert.That(result.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(result.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains($"\"mcp__{name}__*\"");
    }

    /// <summary>
    /// Unregister leaves the rule while Claude Code's user file holds another entry whose
    /// name Claude Code reads as the same, at user scope or at local scope in a project:
    /// Claude Code puts every character of a server's name other than a letter, a digit,
    /// <c>_</c> and <c>-</c> as <c>_</c> into its tools' names, so <c>mcp__demo_x__*</c> is
    /// the rule of <c>demo.x</c> as well. With no such entry the rule goes.
    /// </summary>
    /// <param name="where">Where the other entry is: user, local or none.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("user")]
    [Arguments("local")]
    [Arguments("none")]
    public async Task UnregisterLeavesTheRuleWhileAnotherNameThatMapsToItUsesIt(string where)
    {
        using var bench = Bench.Create("claude-maps");
        var settings = bench.ClaudeSettingsFile;
        var server = bench.Server.Replace(@"\", @"\\", StringComparison.Ordinal);
        var other = $"\"demo.x\": {{\"type\": \"stdio\", \"command\": \"{server.Replace("demo-mcp", "other-mcp", StringComparison.Ordinal)}\", \"args\": [], \"env\": {{}}}}";
        var own = $"\"demo_x\": {{\"type\": \"stdio\", \"command\": \"{server}\", \"args\": [], \"env\": {{}}}}";
        var users = where is "user" ? $"{own}, {other}" : own;
        var projects = where is "local" ? $", \"projects\": {{\"C:/src/repo\": {{\"mcpServers\": {{{other}}}}}}}" : string.Empty;
        await File.WriteAllTextAsync(bench.ClaudeUserFile, $"{{\"mcpServers\": {{{users}}}{projects}}}");
        await File.WriteAllTextAsync(settings, "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo_x__*\"\n    ]\n  }\n}\n");

        var removed = (await bench.RunAsync(["unregister", "--name", "demo_x", "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root])).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That((await File.ReadAllTextAsync(settings)).Contains("mcp__demo_x__*", StringComparison.Ordinal)).IsEqualTo(where is not "none");
    }

    private static string[] Register(Bench bench, string name, params string[] options) =>
        ["register", "--name", name, "--harness", "claude-code", "--scope", "user", "--owned-root", bench.Root, .. options, "--", bench.Server];
}
