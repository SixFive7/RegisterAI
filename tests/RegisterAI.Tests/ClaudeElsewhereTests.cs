// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>Claude Code's permission rules outside the user's settings.json: an organisation's, and those of a project.</summary>
internal sealed class ClaudeElsewhereTests
{
    /// <summary>An organisation's policy for Claude Code, in either hive of the registry.</summary>
    public const string PolicyValue = @"\SOFTWARE\Policies\ClaudeCode\Settings";

    private const string Overridden = "approval-overridden";
    private const string Approved = "{\"permissions\":{\"allow\":[\"mcp__demo__*\"]}}";

    /// <summary>A project's rule wins in that project alone, so the approval is written all the same.</summary>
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

    /// <summary>The profile can be one of the projects, and its settings.json is still the user's. Once the time is up, each project with a <c>.claude</c> folder is named as not read.</summary>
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

    /// <summary>Some editors put a byte order mark before the text.</summary>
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

    /// <summary>A deny wins over an ask and an ask over an approval, whichever file each is in. In the advice, <c>@</c> stands for the file.</summary>
    [Test]
    [Arguments("{\"permissions\":{\"ask\":[\"mcp__*\"]}}", Approved, "ask", "An organisation's ask rule mcp__* in '@' wins over the user's settings, so Claude Code asks before each of the server's tools.")]
    [Arguments("{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", Approved, "deny", "An organisation's deny rule mcp__demo in '@' wins over the user's settings, so Claude Code does not offer the server's tools.")]
    [Arguments("{\"permissions\":{\"ask\":[\"mcp__*\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "deny", null)]
    [Arguments("{\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{}", "approve", "An organisation's allow rule mcp__demo in '@' wins over the user's settings, so Claude Code runs the server's tools without asking.")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true}", Approved, "none", "An organisation's settings in '@' let only their own rules count, so the rules in the user's settings have no effect. Claude Code asks before each of the server's tools.")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":\"true\"}", Approved, "none", "An organisation's settings in '@' let only their own rules count")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true,\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "approve", "An organisation's settings in '@' let only their own rules count, so the rules in the user's settings have no effect. By the allow rule mcp__demo in '@' Claude Code runs the server's tools without asking.")]
    [Arguments("{\"allowManagedPermissionRulesOnly\":true}", "{}", "none", null)]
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

    /// <summary>A rule in such a file could win. A project's file that is not JSON is not named, because Claude Code leaves its rules out as well.</summary>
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

    /// <summary>Anybody can have written a project's file, so one of more than a megabyte is not read, nor one that Windows has to fetch first.</summary>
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

    /// <summary>A project's rule cannot win where only an organisation's count, nor its ask where Claude Code asks already. An organisation's file does not count beside a policy in the registry.</summary>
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

    /// <summary>.NET reads 64 levels deep unless it is asked for more, and this file has 100.</summary>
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

    /// <summary>The machine's registry key goes before the files, and those before the user's registry key. The user's own settings approve the server in every row.</summary>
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

    /// <summary>An organisation's ask rule does not keep register from writing the approval.</summary>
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

    [Test]
    [Arguments("approve", "{\"allowManagedPermissionRulesOnly\":true,\"permissions\":{\"allow\":[\"mcp__demo\"]}}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "approve")]
    [Arguments("approve", "{\"allowManagedPermissionRulesOnly\":true}", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "none")]
    [Arguments("approve", "{\"permissions\":{\"deny\":[\"mcp__demo\"]}}", "{\"permissions\":{\"ask\":[\"mcp__*\"]}}", "deny")]
    [Arguments("unset", "{\"permissions\":{\"allow\":[\"mcp__demo\"]}}", Approved, "approve")]
    public async Task RegisterNamesOnlyTheRuleThatDecides(string asked, string managed, string user, string word)
    {
        using var bench = Bench.Create("elsewhere-decides");
        _ = Managed(bench, "managed-settings.json", managed);
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, user);

        var register = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--tool-approval", asked, "--", bench.Server);

        await Assert.That(register.ExitCode).IsEqualTo(0);
        await Assert.That(register.Results[0].After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(string.Join(' ', register.Results[0].Advice.Select(item => item.Code))).IsEqualTo("restart-session " + Overridden);
    }

    /// <summary>The switch is in one file of the organisation and the rule in another, so both are named, also when the user's file is broken.</summary>
    [Test]
    [Arguments("deny", "{}", "deny")]
    [Arguments("allow", "{}", "approve")]
    [Arguments("deny", "broken", "deny")]
    public async Task TheSwitchAndTheRuleBesideItAreBothNamed(string list, string user, string word)
    {
        using var bench = Bench.Create("elsewhere-both");
        List(bench);
        var alone = Managed(bench, "managed-settings.json", "{\"allowManagedPermissionRulesOnly\":true}");
        var rule = Managed(bench, @"managed-settings.d\10-rules.json", Rules(list, "mcp__demo"));
        await File.WriteAllTextAsync(bench.ClaudeSettingsFile, user);

        var status = await StatusAsync(bench);

        await Assert.That(status.After.Held.ToolApproval).IsEqualTo(word);
        await Assert.That(status.Error?.StartsWith("It is not known how the user's settings approve this server's tools: ", StringComparison.Ordinal)).IsEqualTo(user is "broken" ? true : null);
        await Assert.That(status.Advice.Single().Text).IsEqualTo($"An organisation's settings in '{alone}' let only their own rules count, so the rules in the user's settings have no effect. By the {list} rule mcp__demo in '{rule}' Claude Code {(word is "deny" ? "does not offer the server's tools" : "runs the server's tools without asking")}. RegisterAI changes nothing there.");
    }

    private static async Task<HarnessResult> StatusAsync(Bench bench) =>
        (await bench.RunAsync("status", "--name", "demo", "--harness", "claude-code", "--owned-root", bench.Root)).Results[0];

    private static string Rules(string list, string rule) => $"{{\"permissions\":{{\"{list}\":[\"{rule}\"]}}}}";

    private static string Project(Bench bench, string name, string file, string text) => Scratch.Write(Path.Combine(bench.Scratch.In("projects"), name, ".claude", file), text);

    private static string Managed(Bench bench, string file, string text) => Scratch.Write(Path.Combine(bench.Machine.ProgramFiles, "ClaudeCode", file), text);

    /// <summary>Claude Code's user file with the caller's entry, and with these folders as its projects.</summary>
    private static void List(Bench bench, params string[] names) =>
        WriteProjects(bench, [.. names.Select(name => Key(Path.Combine(bench.Scratch.In("projects"), name)))]);

    private static void WriteProjects(Bench bench, params string[] keys)
    {
        Bench.WriteClaudeEntry(bench.ClaudeUserFile, bench.Server);
        var root = JsonNode.Parse(File.ReadAllText(bench.ClaudeUserFile))!.AsObject();
        root["projects"] = new JsonObject(keys.Select(key => KeyValuePair.Create(key, (JsonNode?)new JsonObject())));
        File.WriteAllText(bench.ClaudeUserFile, root.ToJsonString());
    }

    /// <summary>Claude Code names a project by its folder, with forward slashes.</summary>
    private static string Key(string folder) => folder.Replace('\\', '/');
}
