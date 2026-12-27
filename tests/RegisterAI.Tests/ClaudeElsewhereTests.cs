// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// Claude Code's permission rules outside the user's settings.json, an organisation's and a
/// project's: which of them wins over the approval, and how status and register say so.
/// </summary>
internal sealed class ClaudeElsewhereTests
{
    /// <summary>Where an organisation's policy for Claude Code is in either hive.</summary>
    public const string PolicyValue = @"\SOFTWARE\Policies\ClaudeCode\Settings";

    private const string Overridden = "approval-overridden";
    private const string Approved = "{\"permissions\":{\"allow\":[\"mcp__demo__*\"]}}";

    /// <summary>
    /// A project's rule wins in that project alone: the approval is written and reads
    /// <c>approve</c>, and the advice names the rule and its file, for status and register.
    /// Both of a project's files count, and of two rules the deny is named.
    /// </summary>
    [Test]
    public async Task AProjectsRuleIsNamedAndLeavesTheApprovalAsItIs()
    {
        using var bench = Bench.Create("elsewhere-project");
        var asks = Project(bench, "asks", "settings.json", Rules("ask", "mcp__demo__*"));
        var denies = Project(bench, "denies", "settings.local.json", Rules("deny", "mcp__de*"));
        _ = Project(bench, "denies", "settings.json", Rules("ask", "mcp__demo"));
        _ = Project(bench, "one-tool", "settings.json", Rules("deny", "mcp__demo__ping"));
        _ = Project(bench, "broken", "settings.json", "{\"permissions\":{\"deny\":\"mcp__demo\"}}");
        List(bench, "asks", "denies", "one-tool", "broken", "gone");

        var register = (await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(register.After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("mcp__demo__*");

        var status = await StatusAsync(bench);

        await Assert.That(status.Before.Held.ToolApproval).IsEqualTo("approve");

        foreach (var result in new[] { register, status })
        {
            await Assert.That(result.Advice.Single(item => item.Code is Overridden).Text).IsEqualTo(
                $"In 2 projects a rule of the project wins over the user's settings: the ask rule mcp__demo__* in '{asks}'; the deny rule mcp__de* in '{denies}'. "
                + "Where an ask rule wins, Claude Code asks before each of the server's tools; where a deny rule wins, it does not offer them. RegisterAI changes nothing there.");
        }
    }

    /// <summary>
    /// The user's own settings.json is not a project's file, also when the profile folder is
    /// one of the projects; a folder on a network path is not looked at; one folder listed in
    /// two spellings counts once; and nothing is read once the time is up, which is said of each
    /// project that has settings of its own.
    /// </summary>
    [Test]
    public async Task OnlyAProjectsOwnFilesOnALocalDriveAreRead()
    {
        using var bench = Bench.Create("elsewhere-folders");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Rules("ask", "mcp__demo__*"));
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(Project(bench, "twice", "settings.json", Rules("deny", "mcp__demo"))))!;
        WriteProjects(bench, Key(bench.Profile), Key(folder), Key(folder).ToUpperInvariant(), Key(bench.Scratch.In("gone")), "//server/share/project", "relative", string.Empty);

        var read = ClaudeElsewhere.Read(bench.Machine, bench.ClaudeUserFile, bench.ClaudeSettingsFile, "demo", () => true);

        await Assert.That(read.Projects.Count).IsEqualTo(1);
        await Assert.That(read.Projects[0].Word).IsEqualTo("deny");

        var late = ClaudeElsewhere.Read(bench.Machine, bench.ClaudeUserFile, bench.ClaudeSettingsFile, "demo", () => false);

        await Assert.That(late.Projects.Count).IsEqualTo(0);
        await Assert.That(late.Advice(new ClaudeApproval(ApprovalWords.Approve, null))!).StartsWith($"'{bench.Profile}', '{folder}' were not read, ");
    }

    /// <summary>An organisation's file that is empty sets nothing: it hides no rule of a place that comes after it, and nothing is said of it.</summary>
    /// <param name="policy">The user's registry policy, or null.</param>
    /// <param name="word">The word.</param>
    [Test]
    [Arguments(null, "approve")]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "deny")]
    public async Task AnEmptyFileOfAnOrganisationSetsNothing(string? policy, string word)
    {
        using var bench = Bench.Create("elsewhere-empty");
        var file = Managed(bench, "managed-settings.json", string.Empty);
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);
        List(bench);

        if (policy is not null)
        {
            bench.Registry["HKCU" + PolicyValue] = policy;
        }

        var status = await StatusAsync(bench);

        await Assert.That(status.Before.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(status.Advice.Any(item => item.Text.Contains(file, StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A byte order mark, which some editors put before the text, hides no rule: neither in Claude Code's user file, which lists the projects, nor in an organisation's.</summary>
    [Test]
    public async Task AByteOrderMarkHidesNoRule()
    {
        using var bench = Bench.Create("elsewhere-mark");
        _ = Project(bench, "denies", "settings.json", "\uFEFF" + Rules("deny", "mcp__demo"));
        List(bench, "denies");
        await File.WriteAllTextAsync(bench.ClaudeUserFile, "\uFEFF" + await File.ReadAllTextAsync(bench.ClaudeUserFile));
        _ = Managed(bench, "managed-settings.json", "\uFEFF" + Rules("ask", "mcp__demo"));

        var read = ClaudeElsewhere.Read(bench.Machine, bench.ClaudeUserFile, bench.ClaudeSettingsFile, "demo", () => true);

        await Assert.That(read.Projects.Count).IsEqualTo(1);
        await Assert.That(read.Word(new ClaudeApproval(ApprovalWords.None, null))).IsEqualTo("ask");
    }

    /// <summary>
    /// An organisation's rule holds in every project, so it is the word: a deny wins over an
    /// ask and an ask over the user's approval, whichever file each is in, and its approval
    /// counts where the user's file says nothing. The advice names the rule and the place.
    /// </summary>
    /// <param name="managed">What the organisation's file holds.</param>
    /// <param name="user">What the user's settings.json holds.</param>
    /// <param name="word">The word.</param>
    /// <param name="advice">How the advice begins, with <c>@</c> for the file, or null for none.</param>
    [Test]
    [Arguments("{\"permissions\":{\"ask\":[\"mcp__*\"]}}", Approved, "ask", "An organisation's ask rule mcp__* in '@' wins over the user's settings, so Claude Code asks before each of the server's tools.")]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", Approved, "deny", "An organisation's deny rule mcp__demo in '@' wins over the user's settings, so Claude Code does not offer the server's tools.")]
    [Arguments("{\"permissions\":{\"ask\":[\"mcp__*\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "deny", null)]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{}", "approve", null)]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true}", Approved, "none", "An organisation's settings in '@' let only their own rules count, so the approval in the user's settings has no effect and Claude Code asks before each of the server's tools.")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":\"true\"}", Approved, "none", "An organisation's settings in '@' let only their own rules count")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true,\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "approve", null)]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__other\"]}}", Approved, "approve", null)]
    [Arguments("not json", Approved, "approve", "'@' was not read, so whether a rule there wins over the user's settings is not known. RegisterAI changes nothing there.")]
    [Arguments("not json", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "deny", null)]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__demo\",\"\\ud800\"]}}", Approved, "approve", "'@' was not read, so whether a rule there wins over the user's settings is not known. RegisterAI changes nothing there.")]
    [Arguments("{\"permissions\":{\"deny\":\"mcp__demo\"}}", Approved, "approve", "'@' was not read, so whether a rule there wins over the user's settings is not known. RegisterAI changes nothing there.")]
    public async Task AnOrganisationsRuleIsTheWord(string managed, string user, string word, string? advice)
    {
        using var bench = Bench.Create("elsewhere-managed");
        var file = Managed(bench, "managed-settings.json", managed);
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, user);
        List(bench);

        var status = await StatusAsync(bench);

        await Assert.That(status.Before.Held.ToolApproval).IsEqualTo(word);

        if (advice is null)
        {
            await Assert.That(status.Advice.Any(item => item.Code is Overridden)).IsFalse();
        }
        else
        {
            await Assert.That(status.Advice.Single(item => item.Code is Overridden).Text).StartsWith(advice.Replace("@", file, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A settings file that is there and cannot be read is named by status and register, an
    /// organisation's and a project's alike, because a rule in it could win. A project's
    /// that is not JSON is not, because Claude Code leaves its rules out as well.
    /// </summary>
    [Test]
    public async Task ASettingsFileThatCannotBeReadIsNamed()
    {
        using var bench = Bench.Create("elsewhere-unread");
        var managed = Managed(bench, "managed-settings.json", Rules("deny", "mcp__demo"));
        var project = Project(bench, "held", "settings.json", Rules("deny", "mcp__demo"));
        _ = Project(bench, "broken", "settings.json", "not json");
        List(bench, "held", "broken");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);

        foreach (var file in new[] { managed, project })
        {
            bench.Held.Add(new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None));
        }

        var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server);

        await Assert.That(register.ExitCode).IsEqualTo(0);

        foreach (var result in new[] { register.Results[0], await StatusAsync(bench) })
        {
            await Assert.That(result.Advice.Single(item => item.Code is Overridden).Text)
                .IsEqualTo($"'{managed}', '{project}' were not read, so whether a rule there wins over the user's settings is not known. RegisterAI changes nothing there.");
        }
    }

    /// <summary>
    /// A project's file is somebody else's as often as not: one of more than a megabyte is
    /// not read, nor one that would come from elsewhere first, and both are named.
    /// </summary>
    [Test]
    public async Task AProjectsFileThatIsTooLargeOrKeptElsewhereIsNamedAndNotRead()
    {
        using var bench = Bench.Create("elsewhere-large");
        var large = Project(bench, "large", "settings.json", Rules("deny", "mcp__demo") + new string(' ', 1 << 20));
        var away = Project(bench, "away", "settings.json", Rules("deny", "mcp__demo"));
        File.SetAttributes(away, FileAttributes.Offline);
        List(bench, "large", "away");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);

        await Assert.That((await StatusAsync(bench)).Advice.Single(item => item.Code is Overridden).Text).StartsWith($"'{large}', '{away}' were not read, ");
    }

    /// <summary>Nothing is said of what cannot win: a project's rule where only an organisation's count, a project's ask where Claude Code asks already, and a file in a place that does not count.</summary>
    /// <param name="machine">The machine's registry policy.</param>
    /// <param name="file">managed-settings.json, or null.</param>
    /// <param name="list">The list of the project's rule.</param>
    /// <param name="user">What the user's settings.json holds.</param>
    [Test]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true,\"permissions\":{\"allow\":[\"mcp__demo\"]}}", null, "deny", Approved)]
    [Arguments("{\"model\":\"any\"}", null, "ask", "{}")]
    [Arguments("{\"model\":\"any\"}", "not json", "allow", Approved)]
    public async Task WhatCannotWinIsNotNamed(string machine, string? file, string list, string user)
    {
        using var bench = Bench.Create("elsewhere-quiet");
        bench.Registry["HKLM" + PolicyValue] = machine;
        _ = file is null ? null : Managed(bench, "managed-settings.json", file);
        _ = Project(bench, "one", "settings.json", Rules(list, "mcp__demo"));
        List(bench, "one");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, user);

        await Assert.That((await StatusAsync(bench)).Advice.Any(item => item.Code is Overridden)).IsFalse();
    }

    /// <summary>Claude Code's user file is read as deep as its settings.json: for the entry, for the projects, and for another entry the rule covers.</summary>
    [Test]
    public async Task ADeeplyNestedUserFileIsRead()
    {
        using var bench = Bench.Create("elsewhere-deep");
        var asks = Project(bench, "asks", "settings.json", Rules("ask", "mcp__demo"));
        List(bench, "asks");
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);
        await File.WriteAllTextAsync(bench.ClaudeUserFile, (await File.ReadAllTextAsync(bench.ClaudeUserFile)).TrimEnd()[..^1] + ",\"zz\":" + new string('[', 100) + new string(']', 100) + "}");

        var status = await StatusAsync(bench);

        await Assert.That(status.Before.State).IsEqualTo(State.Ours);
        await Assert.That(status.Advice.Single(item => item.Code is Overridden).Text).Contains(asks);
        await Assert.That(ClaudeElsewhere.HoldsAnywhere(bench.ClaudeUserFile, "demo")).IsTrue();
    }

    /// <summary>A folder of an organisation's parts that cannot be listed is named, because a rule in one of them could win.</summary>
    [Test]
    public async Task AFolderOfPartsThatCannotBeListedIsNamed()
    {
        using var bench = Bench.Create("elsewhere-unlisted");
        var folder = new DirectoryInfo(Path.GetDirectoryName(Managed(bench, Path.Combine("managed-settings.d", "10-rules.json"), Rules("deny", "mcp__demo")))!);
        var everyone = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ListDirectory, AccessControlType.Deny);
        var rules = folder.GetAccessControl();
        List(bench);
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);

        rules.AddAccessRule(everyone);
        folder.SetAccessControl(rules);

        try
        {
            await Assert.That((await StatusAsync(bench)).Advice.Single(item => item.Code is Overridden).Text).StartsWith($"'{folder.FullName}' was not read, ");
        }
        finally
        {
            _ = rules.RemoveAccessRule(everyone);
            folder.SetAccessControl(rules);
        }
    }

    /// <summary>
    /// Which of an organisation's places counts: the machine's registry policy before the
    /// file, the first that holds a policy alone unless it says merge, the file with its
    /// folder of parts, of which the last that has a key gives its value, and the user's
    /// registry policy only where no other is present, one that cannot be read included.
    /// </summary>
    /// <param name="machine">The machine's registry policy, or null.</param>
    /// <param name="file">managed-settings.json, or null.</param>
    /// <param name="part">A part in managed-settings.d, or null.</param>
    /// <param name="user">The user's registry policy, or null.</param>
    /// <param name="word">The word, over an approval in the user's settings.</param>
    [Test]
    [Arguments("{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", null, null, "ask")]
    [Arguments("{\"managedSourcesBehavior\":\"merge\",\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", null, null, "deny")]
    [Arguments("{\"managedSourcesBehavior\":\"first-wins\"}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", null, null, "deny")]
    [Arguments(null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", null, "deny")]
    [Arguments(null, null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", null, "ask")]
    [Arguments(null, null, null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "ask")]
    [Arguments(null, "{}", null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "ask")]
    [Arguments(null, "{\"model\":\"any\"}", null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "approve")]
    [Arguments(null, "{\"model\":null}", null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "ask")]
    [Arguments(null, "not json", null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "approve")]
    [Arguments(null, "{\"\\ud800\":1}", null, "{\"permissions\":{\"ask\":[\"mcp__demo\"]}}", "approve")]
    [Arguments("{\"model\":\"any\",\"managedSourcesBehavior\":\"\\ud800\"}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", null, null, "approve")]
    [Arguments(null, "{\"allowManagedPermissionRulesOnly\":true}", "{\"allowManagedPermissionRulesOnly\":false}", null, "approve")]
    [Arguments(null, null, null, null, "approve")]
    public async Task OfAnOrganisationsPlacesTheHighestCounts(string? machine, string? file, string? part, string? user, string word)
    {
        using var bench = Bench.Create("elsewhere-rank");

        foreach (var (hive, policy) in new[] { ("HKLM", machine), ("HKCU", user) })
        {
            if (policy is not null)
            {
                bench.Registry[hive + PolicyValue] = policy;
            }
        }

        if (file is not null)
        {
            _ = Managed(bench, "managed-settings.json", file);
        }

        if (part is not null)
        {
            _ = Managed(bench, Path.Combine("managed-settings.d", "10-rules.json"), part);
            _ = Managed(bench, Path.Combine("managed-settings.d", ".hidden.json"), "{\"permissions\":{\"deny\":[\"*\"]}}");
        }

        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, Approved);
        List(bench);

        await Assert.That((await StatusAsync(bench)).Before.Held.ToolApproval).IsEqualTo(word);
    }

    /// <summary>
    /// The write follows the user's own file alone: an organisation's ask rule does not keep
    /// register from writing the approval, and an entry that is not the caller's gets no
    /// advice about rules.
    /// </summary>
    [Test]
    public async Task TheWriteFollowsTheUsersFileAlone()
    {
        using var bench = Bench.Create("elsewhere-write");
        _ = Managed(bench, "managed-settings.json", Rules("ask", "mcp__demo"));

        var register = (await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root, "--", bench.Server)).Results[0];

        await Assert.That(register.Action).IsEqualTo(Change.Added);
        await Assert.That(register.After.Held.ToolApproval).IsEqualTo("ask");
        await Assert.That(register.Advice.Count(item => item.Code is Overridden)).IsEqualTo(1);
        await Assert.That(register.Advice.Any(item => item.Code is "settings-not-set")).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(bench.ClaudeSettingsFile)).Contains("mcp__demo__*");

        var foreign = (await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Scratch.In("elsewhere"))).Results[0];

        await Assert.That(foreign.Before.State).IsEqualTo(State.Foreign);
        await Assert.That(foreign.Before.Held.ToolApproval).IsNull();
        await Assert.That(foreign.Advice.Any(item => item.Code is Overridden)).IsFalse();
    }

    /// <summary>Where an organisation's rule decides, register says that alone, and not what the user's own rule would have done.</summary>
    /// <param name="managed">What the organisation's file holds.</param>
    /// <param name="user">What the user's settings.json holds.</param>
    /// <param name="word">The word.</param>
    [Test]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true,\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "approve")]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "{\"permissions\":{\"ask\":[\"mcp__*\"]}}", "deny")]
    public async Task RegisterNamesOnlyTheRuleThatDecides(string managed, string user, string word)
    {
        using var bench = Bench.Create("elsewhere-decides");
        _ = Managed(bench, "managed-settings.json", managed);
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, user);

        var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--tool-approval", "approve", "--", bench.Server);

        await Assert.That(register.ExitCode).IsEqualTo(0);
        await Assert.That(register.Results[0].After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(register.Results[0].Advice.Any(item => item.Code is "settings-not-set")).IsFalse();
    }

    private static async Task<HarnessResult> StatusAsync(Bench bench) =>
        (await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root)).Results[0];

    private static string Rules(string list, string rule) => $"{{\"permissions\":{{\"{list}\":[\"{rule}\"]}}}}";

    /// <summary>A settings file of a project folder in scratch.</summary>
    private static string Project(Bench bench, string name, string file, string text) => Write(Path.Combine(bench.Scratch.In("projects"), name, ".claude", file), text);

    /// <summary>A file in the folder of an organisation's settings.</summary>
    private static string Managed(Bench bench, string file, string text) => Write(Path.Combine(bench.Machine.ProgramFiles, "ClaudeCode", file), text);

    private static string Write(string file, string text)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);

        return file;
    }

    /// <summary>Claude Code's user file with the caller's entry and these project folders of the scratch.</summary>
    private static void List(Bench bench, params string[] names) =>
        WriteProjects(bench, [.. names.Select(name => Key(Path.Combine(bench.Scratch.In("projects"), name)))]);

    private static void WriteProjects(Bench bench, params string[] keys)
    {
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        var root = JsonNode.Parse(File.ReadAllText(bench.ClaudeUserFile))!.AsObject();
        root["projects"] = new JsonObject(keys.Select(key => KeyValuePair.Create(key, (JsonNode?)new JsonObject())));
        File.WriteAllText(bench.ClaudeUserFile, root.ToJsonString());
    }

    /// <summary>A folder as Claude Code writes it as a key.</summary>
    private static string Key(string folder) => folder.Replace('\\', '/');
}
