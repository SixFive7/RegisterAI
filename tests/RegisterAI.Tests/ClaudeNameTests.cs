// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// RegisterAI writes and removes no rule for a name that has __ in it or ends in _. Claude Code 2.1.353 reads such a rule as
/// one for another server too: mcp__demo__x__* covers the tools of demo that begin with x__, mcp__demo___* those that begin
/// with _, and an ask rule mcp__demo__x covers the tool x of demo.
/// </summary>
internal sealed class ClaudeNameTests
{
    private const string NotSet = "settings-not-set";

    /// <summary>The entry is registered all the same, with exit code 6 when an approval was wanted.</summary>
    [Test]
    [Arguments("demo__x", "demo", "x__*")]
    [Arguments("demo_", "demo", "_*")]
    [Arguments("a__b__c", "a", "b__c__*")]
    public async Task ANameClaudeCodeReadsAsAnotherServersGetsNoRule(string name, string server, string tools)
    {
        using var bench = Bench.Create("claude-name");
        var settings = bench.ClaudeSettingsFile;
        var why = $"In Claude Code the rule mcp__{name}__* also covers the tools of the server '{server}' whose names match '{tools}'";

        var run = await bench.RunAsync(Register(bench, name));
        var added = run.Results[0];

        await Assert.That(run.ExitCode).IsEqualTo(6);
        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.After.Held.ToolApproval).IsEqualTo("none");
        await Assert.That(File.Exists(settings)).IsFalse();
        await Assert.That(added.Advice.Single(item => item.Code is NotSet).Text).IsEqualTo(
            $"RegisterAI wrote no approval into '{settings}'. {why}. Give the server a name without '__' and without a '_' at its end.");
        await Assert.That(added.Error).IsEqualTo(added.Advice.Single(item => item.Code is NotSet).Text);

        var text = $"{{\n  \"permissions\": {{\n    \"allow\": [\n      \"mcp__{name}__*\"\n    ],\n    \"ask\": [\n      \"mcp__{name}\"\n    ]\n  }}\n}}\n";
        await File.WriteAllTextAsync(settings, text);

        var approved = (await bench.RunAsync(Register(bench, name, "--tool-approval", "approve"))).Results[0];

        await Assert.That(approved.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(approved.Advice.Single(item => item.Code is NotSet).Text).StartsWith($"RegisterAI wrote no approval into '{settings}'. {why}");
        await Assert.That(approved.Error).IsEqualTo(approved.Advice.Single(item => item.Code is NotSet).Text);

        var unset = (await bench.RunAsync(Register(bench, name, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.None);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(unset.Advice.Single(item => item.Code is NotSet).Text).IsEqualTo(
            $"RegisterAI took no rule out of '{settings}'. {why}, so it can be meant for that server.");
        await Assert.That(unset.Error).IsNull();

        var removed = (await bench.RunAsync(["unregister", "--name", name, "--harness", "claude-code", "--owned-root", bench.Root])).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(text);
        await Assert.That(removed.Advice.Select(item => item.Code)).DoesNotContain(NotSet);
    }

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
    /// In the names of a server's tools Claude Code writes _ for every character other than a letter, a digit, _ and -, so
    /// mcp__demo_x__* is the rule of demo.x as well.
    /// </summary>
    [Test]
    public async Task UnregisterLeavesTheRuleWhileAnotherNameThatMapsToItUsesIt()
    {
        using var bench = Bench.Create("claude-maps");

        _ = await bench.RunAsync(Register(bench, "demo_x"));

        var entries = JsonNode.Parse(await File.ReadAllTextAsync(bench.ClaudeUserFile))!;
        entries["mcpServers"]!["demo.x"] = new JsonObject { ["command"] = @"D:\Other\other.exe" };
        await File.WriteAllTextAsync(bench.ClaudeUserFile, entries.ToJsonString());

        var removed = (await bench.RunAsync(["unregister", "--name", "demo_x", "--harness", "claude-code", "--owned-root", bench.Root])).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("mcp__demo_x__*");
    }

    private static string[] Register(Bench bench, string name, params string[] options) =>
        ["register", "--name", name, "--harness", "claude-code", "--owned-root", bench.Root, .. options, "--", bench.Server];
}
