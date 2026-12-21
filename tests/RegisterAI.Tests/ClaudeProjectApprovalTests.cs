// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// Claude Code's approval of a server in a project's .mcp.json: the answer yes of Claude
/// Code's own dialog, the server's name in <c>enabledMcpjsonServers</c> of the project's
/// <c>.claude\settings.local.json</c>, written by register at project scope beside the rule
/// in the user's settings.json, read by status, kept beside an answer a person gave, and
/// taken out by unregister, against the client model in process.
/// </summary>
internal sealed class ClaudeProjectApprovalTests
{
    private const string NotSet = "claude-settings-not-set";
    private const string Git = "claude-local-file-git";

    /// <summary>
    /// A register at project scope approves the server for the person in the project's
    /// local file and its tools in the user's file, and nowhere else; status reads both, and
    /// once the answer is gone from the local file, status says so and a register gives it
    /// again.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProjectRegisterApprovesTheServerForThePersonInTheProjectsLocalFile()
    {
        using var bench = Bench.Create("claude-project");
        var local = ClaudeSettings.LocalFile(bench.Project);

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(local)).IsEqualTo("{\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n");
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).IsEqualTo("{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");
        await Assert.That(string.Join(' ', Directory.GetFileSystemEntries(Path.Combine(bench.Project, ".claude")).Select(Path.GetFileName))).IsEqualTo("settings.local.json");
        await Assert.That(added.Advice.Single(item => item.Code is "claude-approve-project").Text).Contains("every other copy of the project");
        await Assert.That(Codes(added)).DoesNotContain(NotSet);
        await Assert.That(Codes(added)).DoesNotContain(Git);
        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.ToolApproval).IsEqualTo("approve");

        // The answer goes from the file: status tells, and a register gives it again.
        await File.WriteAllTextAsync(local, "{\n  \"enabledMcpjsonServers\": []\n}\n");

        await Assert.That((await bench.RunAsync(Status(bench))).Results[0].Before.ToolApproval).IsEqualTo("none");

        var again = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(again.Action).IsEqualTo(Change.Updated);
        await Assert.That(again.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(local)).IsEqualTo("{\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n");
        await Assert.That(Codes(again)).DoesNotContain("claude-restart-session");
    }

    /// <summary>
    /// An answer yes the files give already, in the project's local file or in the user's
    /// own, is kept, and the local file is neither made nor changed.
    /// </summary>
    /// <param name="where">The file that holds the answer.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("local", "{\n  \"enabledMcpjsonServers\": [\n    \"other\",\n    \"demo\"\n  ]\n}\n")]
    [Arguments("local", "{\n  \"enableAllProjectMcpServers\": true\n}\n")]
    [Arguments("user", "{\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n")]
    [Arguments("user", "{\n  \"enableAllProjectMcpServers\": true\n}\n")]
    public async Task AnAnswerYesTheFilesGiveAlreadyIsKept(string where, string answer)
    {
        using var bench = Bench.Create("claude-answered");
        var local = ClaudeSettings.LocalFile(bench.Project);
        var file = where is "local" ? local : bench.ClaudeSettingsFile;

        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, answer);

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.After.ToolApproval).IsEqualTo("approve");

        if (where is "local")
        {
            await Assert.That(await File.ReadAllTextAsync(local)).IsEqualTo(answer);
        }
        else
        {
            await Assert.That(File.Exists(local)).IsFalse();
        }
    }

    /// <summary>
    /// The answer no of Claude Code's dialog, the name in <c>disabledMcpjsonServers</c> of
    /// either file, is a person's: without the option nothing is written and the word is
    /// deny; with <c>approve</c> the rule is written and the answer stays, with the advice.
    /// </summary>
    /// <param name="where">The file that holds the answer.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("local")]
    [Arguments("user")]
    public async Task AnAnswerNoStaysAndIsReported(string where)
    {
        using var bench = Bench.Create("claude-rejected");
        var local = ClaudeSettings.LocalFile(bench.Project);
        var file = where is "local" ? local : bench.ClaudeSettingsFile;
        const string No = "{\n  \"disabledMcpjsonServers\": [\n    \"demo\"\n  ]\n}\n";

        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, No);

        var quiet = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(quiet.After.ToolApproval).IsEqualTo("deny");
        await Assert.That(Codes(quiet)).DoesNotContain(NotSet);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(No);
        await Assert.That(File.Exists(where is "local" ? bench.ClaudeSettingsFile : local)).IsFalse();

        var asked = (await bench.RunAsync(Register(bench, "--tool-approval", "approve"))).Results[0];

        await Assert.That(asked.After.ToolApproval).IsEqualTo("deny");
        await Assert.That(asked.Advice.Single(item => item.Code is NotSet).Text).Contains("disabledMcpjsonServers");
        await Assert.That(await File.ReadAllTextAsync(file)).Contains("\"disabledMcpjsonServers\": [\n    \"demo\"\n  ]");
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("\"mcp__demo__*\"");
    }

    /// <summary>
    /// <c>--tool-approval unset</c> takes the rule out and leaves the answer about the
    /// server, which could be the person's own; unregister then takes the answer yes out of
    /// the local file, and a person's answer no about another server stays.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task UnsetLeavesTheAnswerAndUnregisterTakesTheAnswerYesOut()
    {
        using var bench = Bench.Create("claude-unset-project");
        var local = ClaudeSettings.LocalFile(bench.Project);

        _ = await bench.RunAsync(Register(bench));
        await File.WriteAllTextAsync(local, "{\n  \"enabledMcpjsonServers\": [\n    \"demo\"\n  ],\n  \"disabledMcpjsonServers\": [\n    \"other\"\n  ]\n}\n");

        var unset = (await bench.RunAsync(Register(bench, "--tool-approval", "unset"))).Results[0];

        await Assert.That(unset.Action).IsEqualTo(Change.Updated);
        await Assert.That(unset.After.ToolApproval).IsEqualTo("none");
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).DoesNotContain("mcp__demo");
        await Assert.That(await File.ReadAllTextAsync(local)).Contains("\"demo\"");

        var removed = (await bench.RunAsync(Unregister(bench))).Results[0];

        await Assert.That(removed.Action).IsEqualTo(Change.Removed);
        await Assert.That(await File.ReadAllTextAsync(local)).IsEqualTo("{\n  \"enabledMcpjsonServers\": [],\n  \"disabledMcpjsonServers\": [\n    \"other\"\n  ]\n}\n");
        await Assert.That(Codes(removed)).DoesNotContain(NotSet);
    }

    /// <summary>
    /// A local file RegisterAI makes in a git work tree, found by a .git folder in the
    /// project or a .git file above it, is named in the advice, because git leaves it out of
    /// a commit only where an ignore file names it; a file that was there already is not.
    /// </summary>
    /// <param name="git">Where the .git entry is.</param>
    /// <param name="existing">Whether the local file was there before the register.</param>
    /// <param name="advised">Whether the advice is given.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("folder in the project", false, true)]
    [Arguments("file above the project", false, true)]
    [Arguments("folder in the project", true, false)]
    [Arguments("none", false, false)]
    public async Task ANewLocalFileInAGitWorkTreeIsNamed(string git, bool existing, bool advised)
    {
        using var bench = Bench.Create("claude-git");
        var local = ClaudeSettings.LocalFile(bench.Project);

        if (git is "folder in the project")
        {
            _ = Directory.CreateDirectory(Path.Combine(bench.Project, ".git"));
        }
        else if (git is "file above the project")
        {
            await File.WriteAllTextAsync(bench.Scratch.In(".git"), "gitdir: D:\\Other\\repo\\.git\\worktrees\\demo\n");
        }

        if (existing)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            await File.WriteAllTextAsync(local, "{\n  \"enabledPlugins\": {}\n}\n");
        }

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(Codes(added).Contains(Git)).IsEqualTo(advised);

        if (advised)
        {
            await Assert.That(added.Advice.Single(item => item.Code is Git).Text).Contains(local);
        }
    }

    /// <summary>A local file Claude Code would not read is left as it is, and the word is not known.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ALocalFileClaudeCodeCannotReadIsLeftAndReported()
    {
        using var bench = Bench.Create("claude-local-bad");
        var local = ClaudeSettings.LocalFile(bench.Project);
        const string Commented = "{\n  // a person's note\n  \"enabledMcpjsonServers\": []\n}\n";

        _ = Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        await File.WriteAllTextAsync(local, Commented);

        var added = (await bench.RunAsync(Register(bench))).Results[0];

        await Assert.That(added.Action).IsEqualTo(Change.Added);
        await Assert.That(added.After.ToolApproval).IsNull();
        await Assert.That(added.Advice.Single(item => item.Code is NotSet).Text).Contains(local);
        await Assert.That(await File.ReadAllTextAsync(local)).IsEqualTo(Commented);
    }

    /// <summary>A dry run at project scope predicts the word and the advice, and writes neither file.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ADryRunPredictsTheProjectApprovalAndWritesNothing()
    {
        using var bench = Bench.Create("claude-project-dry");
        _ = Directory.CreateDirectory(Path.Combine(bench.Project, ".git"));

        var dry = (await bench.RunAsync(Register(bench, "--dry-run"))).Results[0];

        await Assert.That(dry.After.ToolApproval).IsEqualTo("approve");
        await Assert.That(Codes(dry)).Contains(Git);
        await Assert.That(File.Exists(ClaudeSettings.LocalFile(bench.Project))).IsFalse();
        await Assert.That(File.Exists(bench.ClaudeSettingsFile)).IsFalse();
    }

    /// <summary>
    /// The word at project scope, from the user's file and the project's local file: approve
    /// only with the rule and an answer yes, deny with a deny rule or an answer no, ask with
    /// an ask rule, none without one of the two, and not known when a file cannot be read.
    /// </summary>
    /// <param name="user">The user's settings.json, empty for none.</param>
    /// <param name="local">The project's settings.local.json, empty for none.</param>
    /// <param name="word">The word, or "null".</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Rule, "", "none")]
    [Arguments(Rule, Yes, "approve")]
    [Arguments("", Yes, "none")]
    [Arguments(Rule, "{\"enableAllProjectMcpServers\": true}", "approve")]
    [Arguments("{\"permissions\": {\"allow\": [\"mcp__demo__*\"]}, \"enabledMcpjsonServers\": [\"demo\"]}", "", "approve")]
    [Arguments("{\"permissions\": {\"allow\": [\"mcp__demo__*\"], \"ask\": [\"mcp__demo\"]}}", Yes, "ask")]
    [Arguments(Rule, "{\"enabledMcpjsonServers\": [\"demo\"], \"disabledMcpjsonServers\": [\"demo\"]}", "deny")]
    [Arguments("{\"permissions\": {\"allow\": [\"mcp__demo__*\"]}, \"disabledMcpjsonServers\": [\"demo\"]}", Yes, "deny")]
    [Arguments(Rule, "{\"enabledMcpjsonServers\": [\"Demo\"]}", "none")]
    [Arguments(Rule, "{\"enabledMcpjsonServers\": \"demo\"}", "null")]
    [Arguments(Rule, "{\"enabledMcpjsonServers\": [\"demo\"],}", "null")]
    public async Task TheWordAtProjectScopeNeedsTheRuleAndAnAnswerYes(string user, string local, string word)
    {
        var view = ClaudeSettings.View(@"C:\Users\<you>\.claude\settings.json", Loaded(user), @"C:\Apps\Demo\.claude\settings.local.json", Loaded(local), "demo");

        await Assert.That(view.Word.Word ?? "null").IsEqualTo(word);
    }

    /// <summary>A name in a list of a project's servers is compared as Claude Code compares it: a character it does not allow in a name reads as '_', and case counts.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ANameInAListIsComparedAsClaudeCodeComparesIt()
    {
        await Assert.That(ClaudeSettings.Names("demo", "demo")).IsTrue();
        await Assert.That(ClaudeSettings.Names("demo.x", "demo_x")).IsTrue();
        await Assert.That(ClaudeSettings.Names("demo x", "demo_x")).IsTrue();
        await Assert.That(ClaudeSettings.Names("Demo", "demo")).IsFalse();
        await Assert.That(ClaudeSettings.Names("demo-x", "demo_x")).IsFalse();
    }

    private const string Rule = "{\"permissions\": {\"allow\": [\"mcp__demo__*\"]}}";
    private const string Yes = "{\"enabledMcpjsonServers\": [\"demo\"]}";

    private static Loaded Loaded(string text) => new(text.Length is 0 ? null : Encoding.UTF8.GetBytes(text), null);

    private static List<string> Codes(ClientResult result) => [.. result.Advice.Select(item => item.Code)];

    private static string[] Register(Bench bench, params string[] options) =>
        ["register", "--name", "demo", "--client", "claude-code", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, .. options, "--", bench.Server];

    private static string[] Unregister(Bench bench) =>
        ["unregister", "--name", "demo", "--client", "claude-code", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root];

    private static string[] Status(Bench bench) =>
        ["status", "--name", "demo", "--client", "claude-code", "--scope", "project", "--project", bench.Project, "--owned-root", bench.Root, "--", bench.Server];
}
