// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>The winning rule, or "none". An unreadable file gives a problem and no word.</summary>
internal sealed record ClaudeApproval(string? Word, string? Problem, string? Rule = null);

/// <summary>A settings file as read: its bytes, null when it does not exist, or why it could not be read.</summary>
internal sealed record Loaded(byte[]? Bytes, string? Problem);

/// <summary>The rules in a settings file that cover all of a server's tools, and the edits of the user's. What was measured is in docs/harnesses/claude-code.md.</summary>
internal static class ClaudeSettings
{
    /// <summary>An <c>ask</c> rule covers every tool of the server: Claude Code asks each time.</summary>
    public const string Ask = "ask";

    /// <summary>A <c>deny</c> rule covers every tool of the server: Claude Code does not offer them.</summary>
    public const string Deny = "deny";

    private const string Allow = "allow";
    private const string Permissions = "permissions";

    /// <summary>Whether two names give the same names of tools, and so share a rule, as demo.x and demo_x do.</summary>
    public static bool Names(string entry, string name) => Normal(entry) == Normal(name);

    /// <summary>The rule register writes for a server.</summary>
    public static string Rule(string name) => "mcp__" + name + "__*";

    /// <summary>
    /// Why Claude Code reads the name's rule as another server's as well, or null: the one of
    /// demo__x also approves a tool x__ping of demo, and the one of demo_ its tool _ping.
    /// RegisterAI neither writes nor removes such a rule.
    /// </summary>
    public static string? ReadAsAnother(string name)
    {
        var tail = name + "__*";
        var end = tail.IndexOf("__", StringComparison.Ordinal);

        return end == name.Length ? null : $"Claude Code reads the rule {Rule(name)} as one for the tools of the server '{tail[..end]}' whose names match '{tail[(end + 2)..]}' as well";
    }

    /// <summary>A settings file's bytes, or why they could not be read.</summary>
    public static Loaded Load(string file)
    {
        try
        {
            return new Loaded(SettingsFile.Read(file), null);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new Loaded(null, $"'{file}' could not be read ({failure.Message})");
        }
    }

    /// <summary>How the user's settings, as read, approve a server's tools.</summary>
    public static ClaudeApproval View(string userFile, Loaded user, string name) =>
        user.Problem is { } unread ? new ClaudeApproval(null, unread) : Of(user.Bytes, userFile, name);

    /// <summary>How a file's bytes approve a server's tools. One with a list of the wrong kind is not read, as Claude Code does not read it.</summary>
    public static ClaudeApproval Of(byte[]? bytes, string file, string name)
    {
        try
        {
            return From(SettingsJson.Read(bytes), name);
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return new ClaudeApproval(null, Unreadable(file, failure));
        }
    }

    /// <summary>How a file that is parsed approves a server's tools.</summary>
    public static ClaudeApproval From(JsonElement root, string name)
    {
        var (allow, ask, deny) = ReadRules(root);

        return Winner(allow, ask, deny, name);
    }

    private static string Unreadable(string file, Exception failure) =>
        $"'{file}' cannot be read the way Claude Code reads it: {Json.Why(failure)}";

    /// <summary>A deny wins over an ask and an ask over an allow, also over one that says more.</summary>
    public static ClaudeApproval Winner(IReadOnlyList<string> allow, IReadOnlyList<string> ask, IReadOnlyList<string> deny, string name) =>
        deny.FirstOrDefault(rule => Covers(rule, name)) is { } denied ? new ClaudeApproval(Deny, null, denied)
            : ask.FirstOrDefault(rule => Covers(rule, name)) is { } asked ? new ClaudeApproval(Ask, null, asked)
            : allow.FirstOrDefault(rule => Approves(rule, name)) is { } approved ? new ClaudeApproval(ApprovalWords.Approve, null, approved)
            : new ClaudeApproval(ApprovalWords.None, null);

    /// <summary>The short form counts only for a name that Claude Code cannot read as another server's.</summary>
    private static bool Approves(string rule, string name) =>
        rule == Rule(name) || (rule == "mcp__" + name && !name.Contains("__", StringComparison.Ordinal) && !name.EndsWith('_'));

    /// <summary>
    /// Whether an ask or a deny covers all of the server's tools: one with stars that matches
    /// the start of their names and ends in a star, or one that names the server, or a shorter
    /// one up to a <c>__</c> in its name.
    /// </summary>
    private static bool Covers(string rule, string name)
    {
        if (rule.EndsWith('*'))
        {
            var tools = "mcp__" + name + "__";
            var parts = rule.Split('*');
            var at = tools.StartsWith(parts[0], StringComparison.Ordinal) ? parts[0].Length : -1;

            for (var index = 1; at >= 0 && index < parts.Length; index++)
            {
                var next = tools.IndexOf(parts[index], at, StringComparison.Ordinal);

                at = next < 0 ? -1 : next + parts[index].Length;
            }

            return at >= 0;
        }

        return rule.StartsWith("mcp__", StringComparison.Ordinal)
            && rule[5..] is { Length: > 0 } server
            && (name == server || name.StartsWith(server + "__", StringComparison.Ordinal));
    }

    /// <summary>What register makes of the file: without the option the rule where there is none for the server; with approve the rule, and the server's own asks out; with unset the rules that approve it out.</summary>
    public static Func<byte[]?, Planned> Register(string? option, string file, string name) =>
        current => Edited(current, file, name, option);

    /// <summary>What unregister makes of the file: only the rule as register writes it goes.</summary>
    public static Func<byte[]?, Planned> Unregister(string file, string name) =>
        current => Edited(current, file, name, ApprovalWords.Unset, ourSpellingOnly: true);

    /// <summary>A name as Claude Code puts it into the names of a server's tools.</summary>
    private static string Normal(string name) =>
        string.Create(name.Length, name, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                span[index] = char.IsAsciiLetterOrDigit(source[index]) || source[index] is '_' or '-' ? source[index] : '_';
            }
        });

    private static (List<string> Allow, List<string> Ask, List<string> Deny) ReadRules(JsonElement root)
    {
        if (!root.TryGetProperty(Permissions, out var permissions))
        {
            return ([], [], []);
        }

        if (permissions.ValueKind is not JsonValueKind.Object)
        {
            throw new JsonException($"'{Permissions}' is not an object");
        }

        return (list(Allow), list(Ask), list(Deny));

        List<string> list(string key) =>
            !permissions.TryGetProperty(key, out var rules) ? []
            : rules.ValueKind is JsonValueKind.Array ? [.. rules.EnumerateArray().Where(rule => rule.ValueKind is JsonValueKind.String).Select(rule => rule.GetString()!)]
            : throw new JsonException($"'{Permissions}.{key}' is not an array");
    }

    // Decided on the bytes of each try. A key named twice reads as its last value, and is refused
    // only when there is something to change.
    private static Planned Edited(byte[]? current, string file, string name, string? option, bool ourSpellingOnly = false)
    {
        var list = option is ApprovalWords.Approve ? Ask : Allow;

        bool remove(string rule) => option switch
        {
            ApprovalWords.Approve => rule == "mcp__" + name || rule == Rule(name),
            ApprovalWords.Unset => ourSpellingOnly ? rule == Rule(name) : Approves(rule, name),
            _ => false,
        };

        bool add;

        try
        {
            var (allow, ask, deny) = ReadRules(SettingsJson.Read(current));

            add = option switch
            {
                ApprovalWords.Approve => !allow.Exists(rule => Approves(rule, name)),
                ApprovalWords.Unset => false,
                _ => Winner(allow, ask, deny, name).Word is ApprovalWords.None,
            };

            var candidates = list is Ask ? ask : allow;

            if (!add && !candidates.Exists(remove))
            {
                return Planned.Unchanged;
            }
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return Planned.Refused(Unreadable(file, failure));
        }

        try
        {
            var root = SettingsJson.Open(current);
            var permissions = (root[Permissions] ??= new JsonObject()).AsObject();

            _ = permissions[list]?.AsArray().RemoveAll(rule => rule?.GetValueKind() is JsonValueKind.String && remove(rule.GetValue<string>()));

            if (add)
            {
                (permissions[Allow] ??= new JsonArray()).AsArray().Add((JsonNode)Rule(name));
            }

            return new Planned(SettingsJson.Write(root), null);
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return Planned.Refused($"'{file}' cannot be written without a loss: {Json.Why(failure)}");
        }
    }
}
