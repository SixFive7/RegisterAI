// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>How Claude Code's settings say a server's tools are approved.</summary>
/// <param name="Word">
/// <see cref="ApprovalWords.Approve"/>, <see cref="ClaudeSettings.Ask"/>,
/// <see cref="ClaudeSettings.Deny"/> or <see cref="ApprovalWords.None"/>; null when it is not known.
/// </param>
/// <param name="Problem">Why it is not known, or null.</param>
/// <param name="Rule">The rule the word comes from, or null when no rule covers the server.</param>
internal sealed record ClaudeApproval(string? Word, string? Problem, string? Rule = null);

/// <summary>A settings file as read: its bytes, null when it does not exist, or why it could not be read.</summary>
/// <param name="Bytes">The bytes, or null.</param>
/// <param name="Problem">Why it could not be read, or null.</param>
internal sealed record Loaded(byte[]? Bytes, string? Problem);

/// <summary>
/// Claude Code's approval of a server's tools: one rule, <c>mcp__&lt;name&gt;__*</c>, in
/// <c>permissions.allow</c> of the user's own <c>settings.json</c>. Claude Code has no
/// command that writes a permission rule, so RegisterAI writes that one element itself, and
/// keeps every other key and value (<see cref="SettingsJson"/>).
/// </summary>
/// <remarks>
/// <para>
/// The file is the user's, in <c>CLAUDE_CONFIG_DIR</c> when it is set and in
/// <c>.claude</c> in the profile otherwise. A rule there covers a server of that name in
/// every project of that person, and stays out of the files a repository shares.
/// </para>
/// <para>
/// Measured 2026-12-21 at Claude Code 2.1.353, with <c>claude -p</c> against a stand-in
/// for the API in a scratch configuration folder: without the rule the call of a server's
/// tool is refused for want of permission, and with it the tool runs, for a server at user
/// and at project scope, and for the names <c>demo__x</c> and <c>demo_</c>. The rule for
/// <c>demo</c> does not approve <c>demo__x</c>, and a rule spelled in another case does not
/// match. An <c>ask</c> or <c>deny</c> rule for the server or for its tool wins over the
/// rule, in the user's file and in a project's settings alike, and a tool that its server
/// marks <c>anthropic/requiresUserInteraction</c> is refused all the same. This class reads
/// the user's file; <see cref="ClaudeElsewhere"/> reads an organisation's and a project's.
/// A session that is running picks up the rule, and its removal, on its next turn.
/// </para>
/// <para>
/// The rule for <c>demo__x</c> approves the tools of the server <c>demo</c> whose names
/// begin with <c>x__</c> as well, and the rule for <c>demo_</c> those of <c>demo</c> that
/// begin with <c>_</c>, so a name that holds <c>__</c> or ends in <c>_</c> gets no rule, and
/// no rule of that form is taken out (<see cref="ReadAsAnother"/>).
/// </para>
/// <para>
/// Claude Code's own writes of the file, measured 2026-12-21 at 2.1.353 in a scratch
/// configuration folder: it creates a folder <c>settings.json.lock</c> beside the file, writes
/// <c>settings.json.tmp.&lt;pid&gt;.&lt;12 hex&gt;</c>, renames it over the file, which breaks a
/// hard link to it, and removes the folder, the lock taken about 7 ms before the temporary
/// file appears. With the folder already there and its time kept fresh, it waited about half a
/// second and then wrote without the lock; a folder 3 or 8 seconds old was left in place and
/// written past, and one 12, 20 or 40 seconds old was removed and taken over.
/// <see cref="SettingsFile"/> does the same, and waits a little longer.
/// </para>
/// </remarks>
internal static class ClaudeSettings
{
    /// <summary>An <c>ask</c> rule covers every tool of the server: Claude Code asks each time.</summary>
    public const string Ask = "ask";

    /// <summary>A <c>deny</c> rule covers every tool of the server: Claude Code does not offer them.</summary>
    public const string Deny = "deny";

    private const string Allow = "allow";
    private const string Permissions = "permissions";

    /// <summary>
    /// Whether a server's name in Claude Code's files gives the server the same tool names,
    /// which Claude Code makes of it by reading every character other than an ASCII letter,
    /// a digit, <c>_</c> or <c>-</c> as <c>_</c>, so that one rule covers both.
    /// </summary>
    /// <param name="entry">The name in the file.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>Whether it names it.</returns>
    public static bool Names(string entry, string name)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(name);

        return Normal(entry) == Normal(name);
    }

    /// <summary>The rule register writes for a server.</summary>
    /// <param name="name">The server's name.</param>
    /// <returns>The rule.</returns>
    public static string Rule(string name) => "mcp__" + name + "__*";

    /// <summary>
    /// How Claude Code reads the rule for a server whose name holds <c>__</c> or ends in
    /// <c>_</c>: as one for the tools of a shorter server as well, as a clause; null for any
    /// other name. Claude Code takes the server's name in a rule to end at the first
    /// <c>__</c> after <c>mcp__</c>.
    /// </summary>
    /// <param name="name">The server's name.</param>
    /// <returns>The clause, or null.</returns>
    /// <remarks>
    /// Measured 2026-12-21 at Claude Code 2.1.353 with <c>claude -p</c> in a scratch
    /// configuration folder: the allow rule <c>mcp__demo__x__*</c> approved the tool
    /// <c>x__ping</c> of the server <c>demo</c>, <c>mcp__demo___*</c> approved its tool
    /// <c>_ping</c>, and an ask rule <c>mcp__a__b</c> held back the tool <c>b</c> of the server
    /// <c>a</c> as well as every tool of the server <c>a__b</c>.
    /// </remarks>
    public static string? ReadAsAnother(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var tail = name + "__*";
        var end = tail.IndexOf("__", StringComparison.Ordinal);

        return end == name.Length ? null : $"Claude Code reads the rule {Rule(name)} as one for the tools of the server '{tail[..end]}' whose names match '{tail[(end + 2)..]}' as well";
    }

    /// <summary>A settings file's bytes, or why they could not be read.</summary>
    /// <param name="file">The file.</param>
    /// <returns>What was read.</returns>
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
    /// <param name="userFile">The user's settings.json.</param>
    /// <param name="user">What it holds.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word, or why it is not known.</returns>
    public static ClaudeApproval View(string userFile, Loaded user, string name)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.Problem is { } unread ? new ClaudeApproval(null, unread) : Of(user.Bytes, userFile, name);
    }

    /// <summary>How a settings file's bytes say the server's tools are approved; a file that does not exist says nothing.</summary>
    /// <param name="bytes">The bytes, or null when there is no file.</param>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word, or why it is not known.</returns>
    public static ClaudeApproval Of(byte[]? bytes, string file, string name)
    {
        try
        {
            var root = SettingsJson.Read(bytes);

            return Winner(Rules(root, Allow), Rules(root, Ask), Rules(root, Deny), name);
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return new ClaudeApproval(null, $"'{file}' cannot be read the way Claude Code reads it: {failure.Message.TrimEnd('.')}");
        }
    }

    /// <summary>The word for a server from the three lists, and its rule: a <c>deny</c> rule wins, then an <c>ask</c> rule, then an <c>allow</c> rule, as Claude Code weighs them.</summary>
    /// <param name="allow">The allow rules.</param>
    /// <param name="ask">The ask rules.</param>
    /// <param name="deny">The deny rules.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word and the rule.</returns>
    public static ClaudeApproval Winner(IReadOnlyList<string> allow, IReadOnlyList<string> ask, IReadOnlyList<string> deny, string name)
    {
        ArgumentNullException.ThrowIfNull(allow);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(deny);

        return deny.FirstOrDefault(rule => Covers(rule, name)) is { } denied ? new ClaudeApproval(Deny, null, denied)
            : ask.FirstOrDefault(rule => Covers(rule, name)) is { } asked ? new ClaudeApproval(Ask, null, asked)
            : allow.FirstOrDefault(rule => Approves(rule, name)) is { } approved ? new ClaudeApproval(ApprovalWords.Approve, null, approved)
            : new ClaudeApproval(ApprovalWords.None, null);
    }

    /// <summary>
    /// Whether an <c>allow</c> rule approves every tool of the server: <c>mcp__&lt;name&gt;__*</c>,
    /// or <c>mcp__&lt;name&gt;</c> for a name without <c>__</c> that does not end in <c>_</c>,
    /// because Claude Code reads the bare form of such a name as a rule for a shorter one.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>Whether it does.</returns>
    public static bool Approves(string rule, string name) =>
        rule == Rule(name) || (rule == "mcp__" + name && !name.Contains("__", StringComparison.Ordinal) && !name.EndsWith('_'));

    /// <summary>
    /// Whether a <c>deny</c> or <c>ask</c> rule covers every tool of the server: one that ends
    /// in <c>*</c> and matches what the names of its tools begin with, such as <c>*</c>,
    /// <c>mcp__*</c>, <c>mcp__&lt;name&gt;__*</c> or <c>mcp__de*</c>, and
    /// <c>mcp__&lt;server&gt;</c> for the name or for any part of it that ends at a <c>__</c>,
    /// which Claude Code's documentation says such a rule also covers.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>Whether it does.</returns>
    /// <remarks>
    /// <c>*</c> stands for any text, anywhere in a rule, and nothing else does; the case
    /// counts. Measured 2026-12-25 at Claude Code 2.1.358 with 12 rules, each as an ask and
    /// as a deny: <c>mcp__*__ping</c> and <c>mcp__demo__p*</c> hold for some tools of the
    /// server, and <c>mcp__demo(*)</c>, <c>mcp__d?mo__*</c> and <c>mcp__demo__</c> for none.
    /// </remarks>
    public static bool Covers(string rule, string name)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(name);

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

    /// <summary>
    /// What register does to the file: without the option, the rule is added where the file
    /// says nothing about the server; <c>approve</c> adds it whatever was there, and takes out
    /// the server's own <c>ask</c> rules, <c>mcp__&lt;name&gt;</c> and <c>mcp__&lt;name&gt;__*</c>;
    /// <c>unset</c> takes out every <c>allow</c> rule that approves the whole server. A
    /// <c>deny</c> rule, a rule for one tool and a rule that covers other servers too are a
    /// person's, and stay.
    /// </summary>
    /// <param name="option">The <c>--tool-approval</c> word, or null.</param>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The plan.</returns>
    public static Func<byte[]?, Planned> Register(string? option, string file, string name) => option switch
    {
        ApprovalWords.Approve => current => Edited(current, file, name, approve: true, Ask, rule => rule == "mcp__" + name || rule == Rule(name)),
        ApprovalWords.Unset => current => Edited(current, file, name, approve: false, Allow, rule => Approves(rule, name)),
        _ => current => Of(current, file, name).Word is ApprovalWords.Approve or Ask or Deny
            ? Planned.Unchanged
            : Edited(current, file, name, approve: true, Ask, _ => false),
    };

    /// <summary>What unregister does to the file: it takes out the rule register writes, and nothing a person wrote in another form.</summary>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The plan.</returns>
    public static Func<byte[]?, Planned> Unregister(string file, string name) =>
        current => Edited(current, file, name, approve: false, Allow, rule => rule == Rule(name));

    /// <summary>A name as Claude Code puts it into the names of a server's tools.</summary>
    private static string Normal(string name) =>
        string.Create(name.Length, name, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                span[index] = char.IsAsciiLetterOrDigit(source[index]) || source[index] is '_' or '-' ? source[index] : '_';
            }
        });

    /// <summary>The rules of one list, empty when it is not there: Claude Code ignores a file whose permissions, or a list in them, is of another kind.</summary>
    private static List<string> Rules(JsonElement root, string list)
    {
        if (!root.TryGetProperty(Permissions, out var permissions))
        {
            return [];
        }

        if (permissions.ValueKind is not JsonValueKind.Object)
        {
            throw new JsonException($"'{Permissions}' is not an object");
        }

        return !permissions.TryGetProperty(list, out var rules) ? []
            : rules.ValueKind is JsonValueKind.Array ? [.. rules.EnumerateArray().Where(rule => rule.ValueKind is JsonValueKind.String).Select(rule => rule.GetString()!)]
            : throw new JsonException($"'{Permissions}.{list}' is not an array");
    }

    /// <summary>The file with rules taken out of a list and, to approve the server, its rule added where no allow rule approves it; unchanged when neither is needed.</summary>
    private static Planned Edited(byte[]? current, string file, string name, bool approve, string list, Func<string, bool> goes)
    {
        if (Of(current, file, name).Problem is { } unreadable)
        {
            return Planned.Refused(unreadable);
        }

        var read = SettingsJson.Read(current);
        var add = approve && !Rules(read, Allow).Any(rule => Approves(rule, name));

        if (!add && !Rules(read, list).Any(goes))
        {
            return Planned.Unchanged;
        }

        try
        {
            var root = SettingsJson.Open(current);
            var permissions = (root[Permissions] ??= new JsonObject()).AsObject();

            _ = permissions[list]?.AsArray().RemoveAll(rule => rule?.GetValueKind() is JsonValueKind.String && goes(rule.GetValue<string>()));

            if (add)
            {
                (permissions[Allow] ??= new JsonArray()).AsArray().Add((JsonNode)Rule(name));
            }

            return new Planned(SettingsJson.Write(root), null);
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return Planned.Refused($"'{file}' cannot be written without a loss: {failure.Message.TrimEnd('.')}");
        }
    }
}
