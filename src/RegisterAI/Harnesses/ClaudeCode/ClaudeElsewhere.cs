// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>A rule outside the user's settings.json that covers every tool of the server.</summary>
/// <param name="Word"><see cref="ClaudeSettings.Deny"/>, <see cref="ClaudeSettings.Ask"/> or, of an organisation, <see cref="ApprovalWords.Approve"/>.</param>
/// <param name="Rule">The rule as it is written.</param>
/// <param name="Where">The file or registry key it is in.</param>
internal sealed record ClaudeRule(string Word, string Rule, string Where);

/// <summary>
/// Claude Code's permission rules outside the user's settings.json, read and never written:
/// an organisation's, which hold in every project, and those of the projects Claude Code
/// lists. A deny wins over an ask and an ask over an allow, whatever file each is in, so a
/// rule here can win over the approval register writes.
/// </summary>
/// <remarks>
/// <para>
/// An organisation's places, by rank: the machine's registry policy, the file
/// <c>managed-settings.json</c> with the parts in <c>managed-settings.d</c>, and the user's
/// registry policy, which counts only where neither other is present. The first that sets
/// anything counts alone, unless it says <c>merge</c>. Read 2026-12-25 in Claude Code's
/// documentation and the program text of 2.1.281; not measured.
/// </para>
/// <para>
/// A project's files are <c>.claude\settings.json</c> and <c>.claude\settings.local.json</c>
/// in the folder a session starts in, measured 2026-12-25 at 2.1.358. The folders come from
/// <c>projects</c> in Claude Code's user file, which names a repository by its root and
/// leaves some folders out, so a project that is not named here can still have a rule.
/// </para>
/// </remarks>
internal sealed class ClaudeElsewhere
{
    private const string AloneKey = "allowManagedPermissionRulesOnly";
    private const string MergeKey = "managedSourcesBehavior";
    private const string PolicyKey = @"SOFTWARE\Policies\ClaudeCode";

    /// <summary>A project's settings files, in its <c>.claude</c> folder.</summary>
    private static readonly string[] ProjectFiles = ["settings.json", "settings.local.json"];

    /// <summary>A file whose bytes are elsewhere and come when it is read: offline, recalled on open, recalled on read.</summary>
    private const FileAttributes Recalled = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    /// <summary>The places that are there and were not read, in which a rule could win.</summary>
    private readonly List<string> _unread = [];

    /// <summary>The organisation's rule that wins, or null when it has none for the server.</summary>
    private ClaudeRule? _organisation;

    /// <summary>The place whose settings let only an organisation's rules count, or null.</summary>
    private string? _alone;

    /// <summary>The rule that wins in each project that has one, a deny or an ask; none where only an organisation's rules count.</summary>
    public IReadOnlyList<ClaudeRule> Projects { get; private set; } = [];

    /// <summary>Reads the rules for a server.</summary>
    /// <param name="machine">Where an organisation's settings are read.</param>
    /// <param name="config">Claude Code's user file, which lists the projects.</param>
    /// <param name="settings">The user's settings.json, which is a project's file only by its folder.</param>
    /// <param name="name">The server's name.</param>
    /// <param name="timeLeft">Whether there is time to read another project.</param>
    /// <returns>What was found.</returns>
    public static ClaudeElsewhere Read(Machine machine, string config, string settings, string name, Func<bool> timeLeft)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(timeLeft);

        var found = new ClaudeElsewhere();

        found.ReadOrganisation(machine, name);
        found.Projects = [.. (found._alone is null ? Folders(config) : [])
            .Where(folder => timeLeft() || (Directory.Exists(Path.Combine(folder, ".claude")) && found.NotRead(folder)))
            .Select(folder => Strongest(ProjectFiles
                .Select(file => Path.Combine(folder, ".claude", file))
                .Where(file => !string.Equals(file, Path.GetFullPath(settings), StringComparison.OrdinalIgnoreCase))
                .Select(file => Rule(found.Project(file), file, name))))
            .OfType<ClaudeRule>()
            .Where(rule => rule.Word is ClaudeSettings.Deny or ClaudeSettings.Ask)];

        return found;
    }

    /// <summary>
    /// Whether Claude Code's user file still holds an entry whose tools the rule for a name
    /// covers, anywhere it keeps one: at user scope, or at local scope in any project it
    /// lists. Claude Code puts every character of a server's name other than an ASCII
    /// letter, a digit, <c>_</c> and <c>-</c> as <c>_</c> into its tools' names, so the rule
    /// for <c>demo_x</c> covers <c>demo.x</c> as well; names are compared that way.
    /// </summary>
    /// <param name="file">Claude Code's user file.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>Whether it does, or null when the file cannot be read, is not UTF-8 or is not JSON.</returns>
    /// <remarks>Called once the entry of the name is removed, so that entry no longer counts.</remarks>
    public static bool? HoldsAnywhere(string file, string name)
    {
        try
        {
            if (SettingsFile.Read(file) is not { } bytes)
            {
                return false;
            }

            var text = SettingsJson.WithoutMark(bytes);

            if (!Utf8.IsValid(text.Span))
            {
                return null;
            }

            using var document = JsonDocument.Parse(text, Json.Nested);
            var root = document.RootElement;

            if (root.ValueKind is not JsonValueKind.Object)
            {
                return null;
            }

            if (holds(root, name))
            {
                return true;
            }

            return root.TryGetProperty("projects", out var projects)
                && projects.ValueKind is JsonValueKind.Object
                && projects.EnumerateObject().Any(project => project.Value.ValueKind is JsonValueKind.Object && holds(project.Value, name));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // An escaped half of a surrogate pair is JSON, and no name can be made of it.
            return null;
        }

        static bool holds(JsonElement owner, string name) =>
            owner.TryGetProperty("mcpServers", out var servers)
            && servers.ValueKind is JsonValueKind.Object
            && servers.EnumerateObject().Any(server => ClaudeSettings.Names(server.Name, name));
    }

    /// <summary>How the server's tools are approved in every project: by the user's settings and the organisation's together.</summary>
    /// <param name="user">What the user's settings.json says.</param>
    /// <returns>The word, or null when the user's file could not be read and counts.</returns>
    public string? Word(ClaudeApproval user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _alone is not null ? _organisation?.Word ?? ApprovalWords.None
            : user.Word is not null && Rank(_organisation?.Word) > Rank(user.Word) ? _organisation!.Word
            : user.Word;
    }

    /// <summary>What wins over the user's settings, and what was not read and could, as sentences, or null when there is neither.</summary>
    /// <param name="user">What the user's settings.json says.</param>
    /// <returns>The text.</returns>
    public string? Advice(ClaudeApproval user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var word = Word(user);
        var told = new List<string>();

        if (_alone is not null && user.Word is ApprovalWords.Approve && word is not ApprovalWords.Approve)
        {
            told.Add($"An organisation's settings in '{_alone}' let only their own rules count, so the approval in the user's settings has no effect and Claude Code {Does(word)}.");
        }
        else if (_organisation is { } rule && word == rule.Word && word != user.Word && word is not ApprovalWords.Approve)
        {
            told.Add($"An organisation's {rule.Word} rule {rule.Rule} in '{rule.Where}' wins over the user's settings, so Claude Code {Does(word)}.");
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

    private static string Does(string? word) => word is ClaudeSettings.Deny ? "does not offer the server's tools" : "asks before each of the server's tools";

    private static int Rank(string? word) => word switch
    {
        ClaudeSettings.Deny => 3,
        ClaudeSettings.Ask => 2,
        ApprovalWords.Approve => 1,
        _ => 0,
    };

    private static ClaudeRule? Strongest(IEnumerable<ClaudeRule?> rules) => rules.OfType<ClaudeRule>().MaxBy(rule => Rank(rule.Word));

    /// <summary>The rule of one file that wins for the server; null for none, and for a file Claude Code would not read, whose rules do not count.</summary>
    private static ClaudeRule? Rule(byte[]? bytes, string where, string name) =>
        ClaudeSettings.Of(bytes, where, name) is { Word: { } word, Rule: { } rule } ? new ClaudeRule(word, rule, where) : null;

    /// <summary>Takes the organisation's rule from the places that count.</summary>
    private void ReadOrganisation(Machine machine, string name)
    {
        var first = true;
        var merge = false;
        var used = new List<ClaudeRule?>();

        take(Policy(machine, forMachine: true));
        take(Files(Path.Combine(machine.ProgramFiles, "ClaudeCode")));

        if (first && _unread.Count is 0)
        {
            take(Policy(machine, forMachine: false));
        }

        _organisation = Strongest(used);

        void take(List<Part> parts)
        {
            if (!first && !merge)
            {
                return;
            }

            _unread.AddRange(parts.Where(part => part.Top is null || (part.Bytes is { Length: > 0 } && ClaudeSettings.Of(part.Bytes, part.Where, name).Problem is not null)).Select(part => part.Where));

            if (!parts.Any(part => part.Sets))
            {
                return;
            }

            used.AddRange(parts.Select(part => Rule(part.Bytes, part.Where, name)));

            if (parts.LastOrDefault(part => part.Key(AloneKey) is not null) is { } last && last.Key(AloneKey)!.Value.ValueKind is JsonValueKind.True)
            {
                _alone = last.Where;
            }

            merge |= parts.Any(part => part.Key(MergeKey)?.GetRawText() is "\"merge\"");
            first = false;
        }
    }

    /// <summary>One text of an organisation's settings.</summary>
    /// <param name="Where">The file or registry key.</param>
    /// <param name="Bytes">What it holds, or null when it cannot be read.</param>
    private sealed record Part(string Where, byte[]? Bytes)
    {
        /// <summary>The object it holds, or null when it holds none that can be read.</summary>
        public JsonElement? Top { get; } = Object(Bytes);

        /// <summary>Whether it sets anything, beside the two keys that only say how places are read.</summary>
        public bool Sets => Top is { } top && top.EnumerateObject().Any(member => member.Name is not (MergeKey or "wslInheritsWindowsSettings"));

        /// <summary>The value of a key at the top, or null.</summary>
        public JsonElement? Key(string name) => Top is { } top && top.TryGetProperty(name, out var value) ? value : null;

        private static JsonElement? Object(byte[]? bytes)
        {
            try
            {
                // Claude Code reads an empty managed file as one that sets nothing.
                JsonElement? top = bytes is null ? null : SettingsJson.Read(bytes.Length is 0 ? null : bytes);

                // A name no text can be made of throws here, and nowhere later.
                return top?.EnumerateObject().All(member => member.Name is not null) is true ? top : null;
            }
            catch (Exception failure) when (failure is JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    private static List<Part> Policy(Machine machine, bool forMachine) =>
        machine.RegistryText(forMachine, PolicyKey, "Settings") is { } text
            ? [new((forMachine ? @"HKLM\" : @"HKCU\") + PolicyKey, Encoding.UTF8.GetBytes(text))]
            : [];

    /// <summary>The managed file and its parts, those in alphabetical order.</summary>
    private static List<Part> Files(string folder)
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

        return [.. files.Where(Path.Exists).Select(file => new Part(file, ClaudeSettings.Load(file).Bytes))];
    }

    /// <summary>Notes a place that is there and not read; false.</summary>
    private bool NotRead(string place)
    {
        _unread.Add(place);

        return false;
    }

    /// <summary>
    /// A project's settings file, or null when there is none, and when it is not read: it cannot
    /// be, that would fetch it from elsewhere, or it has more than a megabyte, which no
    /// settings need and which somebody else can have put in the project.
    /// </summary>
    private byte[]? Project(string file)
    {
        var left = new FileInfo(file) is { Exists: true } info && ((info.Attributes & Recalled) is not 0 || info.Length > 1 << 20);
        var loaded = left ? null : ClaudeSettings.Load(file);

        if (loaded is not { Problem: null })
        {
            _ = NotRead(file);
        }

        return loaded?.Bytes;
    }

    /// <summary>The project folders Claude Code's user file lists that are on a fixed drive of this machine, each once.</summary>
    private static List<string> Folders(string config)
    {
        try
        {
            if (SettingsFile.Read(config) is not { } bytes)
            {
                return [];
            }

            using var document = JsonDocument.Parse(SettingsJson.WithoutMark(bytes), Json.Nested);

            return document.RootElement.ValueKind is JsonValueKind.Object
                && document.RootElement.TryGetProperty("projects", out var projects)
                && projects.ValueKind is JsonValueKind.Object
                ? [.. projects.EnumerateObject()
                    .Select(project => project.Name)
                    .Where(key => key.Length > 3 && char.IsAsciiLetter(key[0]) && key[1] is ':' && key[2] is '/' or '\\')
                    .Select(Path.GetFullPath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(folder => new DriveInfo(folder[..1]).DriveType is DriveType.Fixed)]
                : [];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            // What the file holds of the entry itself is read, and reported, elsewhere.
            return [];
        }
    }
}
