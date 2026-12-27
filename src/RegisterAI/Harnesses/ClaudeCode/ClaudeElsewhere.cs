// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>A rule outside the user's settings.json that covers every tool of the server.</summary>
internal sealed record ClaudeRule(string Word, string Rule, string Where);

/// <summary>
/// The rules outside the user's settings.json, read and never written: an organisation's, which
/// hold in every project, and those of the projects Claude Code lists. Of all of them a deny wins
/// over an ask, and an ask over an allow.
/// </summary>
internal sealed class ClaudeElsewhere
{
    private const string AloneKey = "allowManagedPermissionRulesOnly";
    private const string MergeKey = "managedSourcesBehavior";
    private const string PolicyKey = @"SOFTWARE\Policies\ClaudeCode";

    /// <summary>A project's settings files, in its <c>.claude</c> folder.</summary>
    private static readonly string[] ProjectFiles = ["settings.json", "settings.local.json"];

    /// <summary>A file whose bytes are elsewhere and come when it is read: offline, recalled on open, recalled on read.</summary>
    private const FileAttributes Recalled = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private static readonly JsonElement Empty = JsonElement.Parse("{}");

    private readonly List<string> _unread = [];
    private ClaudeRule? _organisation;
    private string? _alone;

    /// <summary>The strongest ask or deny in each project.</summary>
    public IReadOnlyList<ClaudeRule> Projects { get; private set; } = [];

    /// <summary>Reads an organisation's settings, and those of the projects where they can count.</summary>
    public static ClaudeElsewhere Read(Machine machine, string config, string settings, string name, Func<bool> timeLeft)
    {
        var found = new ClaudeElsewhere();

        found.ReadOrganisation(machine, name);

        if (found._alone is null)
        {
            found.Projects = [.. Folders(config)
                .Select(folder => found.Project(folder, settings, name, timeLeft()))
                .OfType<ClaudeRule>()];
        }

        return found;
    }

    private ClaudeRule? Project(string folder, string settings, string name, bool timeLeft)
    {
        var home = Path.Combine(folder, ".claude");

        if (!timeLeft)
        {
            if (Directory.Exists(home))
            {
                _unread.Add(folder);
            }

            return null;
        }

        return ProjectFiles.Select(file => Path.Combine(home, file))
            .Where(file => !string.Equals(file, Path.GetFullPath(settings), StringComparison.OrdinalIgnoreCase))
            .Select(file => ProjectRule(file, name))
            .OfType<ClaudeRule>()
            .Where(rule => rule.Word is ClaudeSettings.Deny or ClaudeSettings.Ask)
            .MaxBy(rule => Rank(rule.Word));
    }

    /// <summary>Whether the user's file still has an entry that uses the rule, the user's own or one of a project; null when it cannot be read.</summary>
    public static bool? HoldsAnywhere(string file, string name)
    {
        try
        {
            var root = SettingsJson.Read(SettingsFile.Read(file));

            return holds(root) || ProjectEntries(root).Any(project => holds(project.Value));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }

        bool holds(JsonElement owner) =>
            owner.ValueKind is JsonValueKind.Object
            && owner.TryGetProperty("mcpServers", out var servers)
            && servers.ValueKind is JsonValueKind.Object
            && servers.EnumerateObject().Any(server => ClaudeSettings.Names(server.Name, name));
    }

    private static JsonElement.ObjectEnumerator ProjectEntries(JsonElement root) =>
        (root.TryGetProperty("projects", out var projects) && projects.ValueKind is JsonValueKind.Object ? projects : Empty).EnumerateObject();

    /// <summary>The word that holds in every project: the user's and the organisation's together.</summary>
    public string? Word(ClaudeApproval user) =>
        _alone is not null ? _organisation?.Word ?? ApprovalWords.None
            : user.Word is not null && Rank(_organisation?.Word) > Rank(user.Word) ? _organisation!.Word
            : user.Word;

    /// <summary>What wins over the user's settings, and what was not read and could, as sentences, or null when there is neither.</summary>
    public string? Advice(ClaudeApproval user)
    {
        var word = Word(user);
        var told = new List<string>();

        if (word != user.Word)
        {
            var rule = _organisation is null ? null : $"{(word is ApprovalWords.Approve ? "allow" : word)} rule {_organisation.Rule} in '{_organisation.Where}'";

            told.Add(_alone is null
                ? $"An organisation's {rule} wins over the user's settings, so Claude Code {Does(word)}."
                : $"An organisation's settings in '{_alone}' let only their own rules count, so the rules in the user's settings have no effect. {(rule is null ? string.Empty : $"By the {rule} ")}Claude Code {Does(word)}.");
        }

        // An ask rule changes nothing where Claude Code asks already.
        var projects = Projects.Where(rule => Rank(rule.Word) > Rank(word) && (rule.Word is ClaudeSettings.Deny || word is ApprovalWords.Approve)).ToList();

        if (projects.Count > 0)
        {
            told.Add($"In {(projects.Count is 1 ? "1 project" : $"{projects.Count} projects")} a rule of the project wins over the user's settings: {string.Join("; ", projects.Select(rule => $"the {rule.Word} rule {rule.Rule} in '{rule.Where}'"))}. "
                + "Where an ask rule wins, Claude Code asks before each of the server's tools; where a deny rule wins, it does not offer them.");
        }

        // Nothing wins over a deny.
        if (_unread.Count > 0 && word is not ClaudeSettings.Deny)
        {
            told.Add($"'{string.Join("', '", _unread)}' {(_unread.Count is 1 ? "was" : "were")} not read, so whether a rule there wins over the user's settings is not known.");
        }

        return told.Count is 0 ? null : string.Join(' ', told) + " RegisterAI changes nothing there.";
    }

    private static string Does(string? word) => word switch
    {
        ClaudeSettings.Deny => "does not offer the server's tools",
        ApprovalWords.Approve => "runs the server's tools without asking",
        _ => "asks before each of the server's tools",
    };

    private static int Rank(string? word) => word switch
    {
        ClaudeSettings.Deny => 3,
        ClaudeSettings.Ask => 2,
        ApprovalWords.Approve => 1,
        _ => 0,
    };

    private static ClaudeRule? Rule(ClaudeApproval approval, string where) =>
        approval is { Word: { } word, Rule: { } rule } ? new ClaudeRule(word, rule, where) : null;

    // The machine's registry key goes before the files, and alone unless it says "merge". The
    // user's key counts only when neither of the two sets anything and both could be read.
    private void ReadOrganisation(Machine machine, string name)
    {
        var policy = Take(Policy(machine, forMachine: true), name);

        if (policy is Source.Only)
        {
            return;
        }

        var files = Take(Files(Path.Combine(machine.ProgramFiles, "ClaudeCode")), name);

        if (policy is Source.Empty && files is Source.Empty && _unread.Count is 0)
        {
            _ = Take(Policy(machine, forMachine: false), name);
        }
    }

    private enum Source
    {
        Empty,
        Only,
        Merge,
    }

    // The lists of a source's parts are added up. Of a switch the last part that sets it counts.
    private Source Take(IEnumerable<(string Where, byte[]? Bytes)> parts, string name)
    {
        var sets = false;
        var merge = false;
        string? alone = null;

        foreach (var (where, bytes) in parts)
        {
            if (bytes is null)
            {
                _unread.Add(where);
                continue;
            }

            try
            {
                // An empty file is {}. Every key is read before anything of the part counts,
                // because one that is no text makes all of it unreadable.
                var top = SettingsJson.Read(bytes.Length is 0 ? null : bytes);

                sets |= top.EnumerateObject().Select(member => member.Name is not (MergeKey or "wslInheritsWindowsSettings") && member.Value.ValueKind is not JsonValueKind.Null).ToList().Contains(true);
                merge |= top.TryGetProperty(MergeKey, out var mode) && mode.GetRawText() is "\"merge\"";

                if (top.TryGetProperty(AloneKey, out var value))
                {
                    // Claude Code takes any other value for true, so that a mistake lets nothing through.
                    alone = value.GetRawText() is "null" or "false" or "\"false\"" ? null : where;
                }

                var rule = Rule(ClaudeSettings.From(top, name), where);

                if (rule is not null && Rank(rule.Word) > Rank(_organisation?.Word))
                {
                    _organisation = rule;
                }
            }
            catch (Exception failure) when (failure is JsonException or InvalidOperationException)
            {
                _unread.Add(where);
            }
        }

        _alone ??= alone;
        return !sets ? Source.Empty : merge ? Source.Merge : Source.Only;
    }

    private static List<(string Where, byte[]? Bytes)> Policy(Machine machine, bool forMachine) =>
        machine.RegistryText(forMachine, PolicyKey, "Settings") is { } text
            ? [((forMachine ? @"HKLM\" : @"HKCU\") + PolicyKey, Encoding.UTF8.GetBytes(text))]
            : [];

    private static IEnumerable<(string Where, byte[]? Bytes)> Files(string folder)
    {
        var parts = Path.Combine(folder, "managed-settings.d");
        List<string> files = [Path.Combine(folder, "managed-settings.json")];

        try
        {
            if (Directory.Exists(parts))
            {
                files.AddRange(Directory.EnumerateFiles(parts, "*.json").Where(file => !Path.GetFileName(file).StartsWith('.')).Order(StringComparer.Ordinal));
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // The folder counts as a place that is not read, as each file in it would.
            files.Add(parts);
        }

        foreach (var file in files.Where(Path.Exists))
        {
            yield return (file, ClaudeSettings.Load(file).Bytes);
        }
    }

    // A project's file can be anybody's: a large one, and one that has to be fetched first, is not read.
    private ClaudeRule? ProjectRule(string file, string name)
    {
        var left = new FileInfo(file) is { Exists: true } info && ((info.Attributes & Recalled) is not 0 || info.Length > 1 << 20);
        var loaded = left ? null : ClaudeSettings.Load(file);

        if (loaded is not { Problem: null })
        {
            _unread.Add(file);
            return null;
        }

        return loaded.Bytes is null ? null : Rule(ClaudeSettings.Of(loaded.Bytes, file, name), file);
    }

    private static List<string> Folders(string config)
    {
        try
        {
            return [.. ProjectEntries(SettingsJson.Read(SettingsFile.Read(config)))
                .Select(project => project.Name)
                .Where(key => key.Length > 3 && char.IsAsciiLetter(key[0]) && key[1] is ':' && key[2] is '/' or '\\')
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(folder => new DriveInfo(folder[..1]).DriveType is DriveType.Fixed)];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            // What the file holds of the entry itself is read, and reported, elsewhere.
            return [];
        }
    }
}
