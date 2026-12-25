// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>How Claude Code's settings say a server's tools are approved.</summary>
/// <param name="Word">
/// <see cref="ApprovalWords.Approve"/>, <see cref="ClaudeSettings.Ask"/>,
/// <see cref="ClaudeSettings.Deny"/> or <see cref="ApprovalWords.None"/>; null when it is not known.
/// </param>
/// <param name="Problem">Why it is not known, or null.</param>
internal sealed record ClaudeApproval(string? Word, string? Problem);

/// <summary>How Claude Code's files approve a server, part by part.</summary>
/// <param name="Tools">The word for its tools, from the user's settings.json.</param>
/// <param name="UserServer">At project scope, the answer about the server in the user's file; null at user scope.</param>
/// <param name="LocalServer">At project scope, the answer in the project's local file; null at user scope.</param>
/// <param name="Word">The word that counts: <paramref name="Tools"/> at user scope, both parts at project scope.</param>
internal sealed record ClaudeView(ClaudeApproval Tools, ClaudeApproval? UserServer, ClaudeApproval? LocalServer, ClaudeApproval Word);

/// <summary>A settings file as read: its bytes, null when it does not exist, or why it could not be read.</summary>
/// <param name="Bytes">The bytes, or null.</param>
/// <param name="Problem">Why it could not be read, or null.</param>
internal sealed record Loaded(byte[]? Bytes, string? Problem);

/// <summary>
/// Claude Code's approval of a server's tools: one rule, <c>mcp__&lt;name&gt;__*</c>, in
/// <c>permissions.allow</c> of the user's own <c>settings.json</c>. Claude Code has no
/// command that writes a permission rule, so RegisterAI writes that one element as text
/// and leaves every other byte of the file as it was.
/// </summary>
/// <remarks>
/// <para>
/// The file is the user's, in <c>CLAUDE_CONFIG_DIR</c> when it is set and in
/// <c>.claude</c> in the profile otherwise. A rule there covers a server of that name in
/// every scope and every project of that person, and stays out of the files a repository
/// shares.
/// </para>
/// <para>
/// Measured 2026-12-21 at Claude Code 2.1.353, with <c>claude -p</c> against a stand-in
/// for the API in a scratch configuration folder: without the rule the call of a server's
/// tool is refused for want of permission, and with it the tool runs, for a server at user
/// and at project scope, and for the names <c>demo__x</c> and <c>demo_</c>. The rule for
/// <c>demo</c> does not approve <c>demo__x</c>, and a rule spelled in another case does not
/// match. An <c>ask</c> or <c>deny</c> rule for the server or for its tool wins over the
/// rule, in the user's file and in a project's <c>settings.local.json</c> alike, and a tool
/// that its server marks <c>anthropic/requiresUserInteraction</c> is refused all the same.
/// A session that is running picks up the rule, and its removal, on its next turn.
/// </para>
/// <para>
/// The rule for <c>demo__x</c> approves the tools of the server <c>demo</c> whose names
/// begin with <c>x__</c> as well, and the rule for <c>demo_</c> those of <c>demo</c> that
/// begin with <c>_</c>, so a name that holds <c>__</c> or ends in <c>_</c> gets no rule, and
/// no rule of that form is taken out (<see cref="ReadAsAnother"/>).
/// </para>
/// </remarks>
internal static class ClaudeSettings
{
    /// <summary>An <c>ask</c> rule covers every tool of the server: Claude Code asks each time.</summary>
    public const string Ask = "ask";

    /// <summary>A <c>deny</c> rule covers every tool of the server: Claude Code does not offer them.</summary>
    public const string Deny = "deny";

    private static readonly string[] AllowList = ["permissions", "allow"];
    private static readonly string[] AskList = ["permissions", "ask"];
    private static readonly string[] DenyList = ["permissions", "deny"];
    private static readonly string[] EnabledServers = ["enabledMcpjsonServers"];
    private static readonly string[] DisabledServers = ["disabledMcpjsonServers"];
    private static readonly string[] EveryServer = ["enableAllProjectMcpServers"];

    /// <summary>The user's settings file.</summary>
    /// <param name="machine">The machine.</param>
    /// <returns>The path.</returns>
    public static string UserFile(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var folder = machine.Variable(ClientRules.ClaudeConfigDir) is { Length: > 0 } overridden ? overridden : Path.Combine(machine.Profile, ".claude");

        return Path.Combine(folder, "settings.json");
    }

    /// <summary>
    /// The person's own settings file in a project, where Claude Code's dialog writes its
    /// answer about a server of the project's .mcp.json.
    /// </summary>
    /// <param name="project">The project folder.</param>
    /// <returns>The path.</returns>
    public static string LocalFile(string project) => Path.Combine(project, ".claude", "settings.local.json");

    /// <summary>
    /// Whether an entry of a list of a project's servers names the server, compared as
    /// Claude Code compares them: every character other than an ASCII letter, a digit,
    /// <c>_</c> or <c>-</c> reads as <c>_</c>.
    /// </summary>
    /// <param name="entry">The entry.</param>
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

    /// <summary>How a settings file says the server's tools are approved.</summary>
    /// <param name="file">The file.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word, or why it is not known.</returns>
    public static ClaudeApproval Read(string file, string name)
    {
        try
        {
            return Of(SettingsFile.Read(file), file, name);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new ClaudeApproval(null, $"'{file}' could not be read ({failure.Message})");
        }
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

    /// <summary>
    /// How the user's settings and, at project scope, the project's local settings approve
    /// a server.
    /// </summary>
    /// <param name="userFile">The user's settings.json.</param>
    /// <param name="user">What it holds.</param>
    /// <param name="localFile">The project's settings.local.json, or null at user scope.</param>
    /// <param name="local">What it holds; ignored at user scope.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The view.</returns>
    public static ClaudeView View(string userFile, Loaded user, string? localFile, Loaded? local, string name)
    {
        ArgumentNullException.ThrowIfNull(user);

        var tools = user.Problem is { } unread ? new ClaudeApproval(null, unread) : Of(user.Bytes, userFile, name);

        if (localFile is null || local is null)
        {
            return new ClaudeView(tools, null, null, tools);
        }

        var userServer = user.Problem is { } again ? new ClaudeApproval(null, again) : ServerOf(user.Bytes, userFile, name);
        var localServer = local.Problem is { } other ? new ClaudeApproval(null, other) : ServerOf(local.Bytes, localFile, name);

        return new ClaudeView(tools, userServer, localServer, AtProject(tools, Server(userServer, localServer)));
    }

    /// <summary>How a settings file's bytes say the server's tools are approved; a file that does not exist says nothing.</summary>
    /// <param name="bytes">The bytes, or null when there is no file.</param>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word, or why it is not known.</returns>
    public static ClaudeApproval Of(byte[]? bytes, string file, string name)
    {
        if (bytes is null)
        {
            return new ClaudeApproval(ApprovalWords.None, null);
        }

        if (JsonText.Parse(bytes, out var problem) is not { } text)
        {
            return new ClaudeApproval(null, $"'{file}' cannot be read the way Claude Code reads it: {problem}");
        }

        var allow = text.Strings(AllowList, out problem);
        var ask = problem is null ? text.Strings(AskList, out problem) : null;
        var deny = problem is null ? text.Strings(DenyList, out problem) : null;

        return allow is null || ask is null || deny is null
            ? new ClaudeApproval(null, $"in '{file}', {problem}, so Claude Code's rules there are not read")
            : new ClaudeApproval(Word(allow, ask, deny, name), null);
    }

    /// <summary>
    /// How a settings file's bytes answer whether a server of a project's .mcp.json may
    /// start: <see cref="Deny"/> where <c>disabledMcpjsonServers</c> names it, approve where
    /// <c>enabledMcpjsonServers</c> names it or <c>enableAllProjectMcpServers</c> is true, and
    /// none otherwise. A file that does not exist says nothing.
    /// </summary>
    /// <param name="bytes">The bytes, or null when there is no file.</param>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The answer, or why it is not known.</returns>
    public static ClaudeApproval ServerOf(byte[]? bytes, string file, string name)
    {
        if (bytes is null)
        {
            return new ClaudeApproval(ApprovalWords.None, null);
        }

        if (JsonText.Parse(bytes, out var problem) is not { } text)
        {
            return new ClaudeApproval(null, $"'{file}' cannot be read the way Claude Code reads it: {problem}");
        }

        var enabled = text.Strings(EnabledServers, out problem);
        var disabled = problem is null ? text.Strings(DisabledServers, out problem) : null;

        if (enabled is null || disabled is null)
        {
            return new ClaudeApproval(null, $"in '{file}', {problem}, so Claude Code's answers about a project's servers there are not read");
        }

        return new ClaudeApproval(
            disabled.Any(entry => Names(entry, name)) ? Deny
                : enabled.Any(entry => Names(entry, name)) || text.IsTrue(EveryServer) ? ApprovalWords.Approve
                : ApprovalWords.None,
            null);
    }

    /// <summary>
    /// The answer about a project's server from the user's file and the project's local
    /// file, as Claude Code weighs them: a rejection in either wins, then an approval in
    /// either.
    /// </summary>
    /// <param name="user">The answer in the user's file.</param>
    /// <param name="local">The answer in the project's local file.</param>
    /// <returns>The answer, or why it is not known.</returns>
    public static ClaudeApproval Server(ClaudeApproval user, ClaudeApproval local)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(local);

        if ((user.Problem ?? local.Problem) is { } problem)
        {
            return new ClaudeApproval(null, problem);
        }

        return new ClaudeApproval(
            user.Word is Deny || local.Word is Deny ? Deny
                : user.Word is ApprovalWords.Approve || local.Word is ApprovalWords.Approve ? ApprovalWords.Approve
                : ApprovalWords.None,
            null);
    }

    /// <summary>
    /// The word for a server at project scope, from the word for its tools and the answer
    /// about the server: a <c>deny</c> rule or a rejection wins, then an <c>ask</c> rule, and
    /// it is approve only when both approve, because Claude Code asks about a server of a
    /// project's .mcp.json before it starts it.
    /// </summary>
    /// <param name="tools">The word for the server's tools.</param>
    /// <param name="server">The answer about the server.</param>
    /// <returns>The word, or why it is not known.</returns>
    public static ClaudeApproval AtProject(ClaudeApproval tools, ClaudeApproval server)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(server);

        if ((tools.Problem ?? server.Problem) is { } problem)
        {
            return new ClaudeApproval(null, problem);
        }

        return new ClaudeApproval(
            tools.Word is Deny || server.Word is Deny ? Deny
                : tools.Word is Ask ? Ask
                : tools.Word is ApprovalWords.Approve && server.Word is ApprovalWords.Approve ? ApprovalWords.Approve
                : ApprovalWords.None,
            null);
    }

    /// <summary>The word for a server from the three lists: a <c>deny</c> rule wins, then an <c>ask</c> rule, then an <c>allow</c> rule, as Claude Code weighs them.</summary>
    /// <param name="allow">The allow rules.</param>
    /// <param name="ask">The ask rules.</param>
    /// <param name="deny">The deny rules.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The word.</returns>
    public static string Word(IReadOnlyList<string> allow, IReadOnlyList<string> ask, IReadOnlyList<string> deny, string name)
    {
        ArgumentNullException.ThrowIfNull(allow);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(deny);

        return deny.Any(rule => Covers(rule, name)) ? Deny
            : ask.Any(rule => Covers(rule, name)) ? Ask
            : allow.Any(rule => Approves(rule, name)) ? ApprovalWords.Approve
            : ApprovalWords.None;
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
    /// Whether a <c>deny</c> or <c>ask</c> rule covers every tool of the server: <c>*</c>,
    /// <c>mcp__*</c>, and <c>mcp__&lt;server&gt;</c> or <c>mcp__&lt;server&gt;__*</c> for the
    /// name or for any part of it that ends at a <c>__</c>, which Claude Code's documentation
    /// says such a rule also covers.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>Whether it does.</returns>
    public static bool Covers(string rule, string name)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(name);

        if (rule is "*" or "mcp__*")
        {
            return true;
        }

        if (!rule.StartsWith("mcp__", StringComparison.Ordinal))
        {
            return false;
        }

        var server = rule.EndsWith("__*", StringComparison.Ordinal) ? rule[5..^3] : rule[5..];

        return server.Length > 0 && (name == server || name.StartsWith(server + "__", StringComparison.Ordinal));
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
        ApprovalWords.Approve => current => Approve(current, file, name),
        ApprovalWords.Unset => current => current is null
            ? Planned.Unchanged
            : Edited(current, file, JsonText.RemoveAll(current, AllowList, rule => Approves(rule, name), out var problem), problem),
        _ => current => ByDefault(current, file, name),
    };

    /// <summary>What unregister does to the file: it takes out the rule register writes, and nothing a person wrote in another form.</summary>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The plan.</returns>
    public static Func<byte[]?, Planned> Unregister(string file, string name) =>
        current => current is null
            ? Planned.Unchanged
            : Edited(current, file, JsonText.RemoveAll(current, AllowList, rule => rule == Rule(name), out var problem), problem);

    /// <summary>
    /// What register does to a project's local file: what the answer yes in Claude Code's
    /// own dialog writes, the server's name added to <c>enabledMcpjsonServers</c>, where the
    /// file has no answer about the server. A rejection there is a person's, and stays.
    /// </summary>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The plan.</returns>
    public static Func<byte[]?, Planned> ApproveServer(string file, string name) =>
        current =>
        {
            var read = ServerOf(current, file, name);

            if (read.Problem is { } unreadable)
            {
                return Planned.Refused(unreadable);
            }

            if (read.Word is not ApprovalWords.None)
            {
                return Planned.Unchanged;
            }

            var start = current ?? JsonText.Empty;
            var text = JsonText.Parse(start, out var problem)!;

            return Edited(start, file, text.Add(EnabledServers, name, out problem), problem);
        };

    /// <summary>What unregister does to a project's local file: every entry of <c>enabledMcpjsonServers</c> that names the server goes, and a rejection stays.</summary>
    /// <param name="file">The file, for the reason.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The plan.</returns>
    public static Func<byte[]?, Planned> ForgetServer(string file, string name) =>
        current => current is null
            ? Planned.Unchanged
            : Edited(current, file, JsonText.RemoveAll(current, EnabledServers, entry => Names(entry, name), out var problem), problem);

    /// <summary>A name as Claude Code compares names of a project's servers.</summary>
    private static string Normal(string name) =>
        string.Create(name.Length, name, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                span[index] = char.IsAsciiLetterOrDigit(source[index]) || source[index] is '_' or '-' ? source[index] : '_';
            }
        });

    private static Planned ByDefault(byte[]? current, string file, string name)
    {
        var read = Of(current, file, name);

        if (read.Problem is { } unreadable)
        {
            return Planned.Refused(unreadable);
        }

        if (read.Word is not ApprovalWords.None)
        {
            return Planned.Unchanged;
        }

        var start = current ?? JsonText.Empty;

        return Edited(start, file, Add(start, name, out var problem), problem);
    }

    private static Planned Approve(byte[]? current, string file, string name)
    {
        if (Of(current, file, name).Problem is { } unreadable)
        {
            return Planned.Refused(unreadable);
        }

        var start = current ?? JsonText.Empty;

        if (JsonText.RemoveAll(start, AskList, rule => rule == "mcp__" + name || rule == Rule(name), out var problem) is not { } asked)
        {
            return Planned.Refused($"in '{file}', {problem}");
        }

        return Edited(start, file, Add(asked, name, out problem), problem);
    }

    /// <summary>The bytes with the rule added, unless an allow rule approves the server already; null with the reason when it cannot be added.</summary>
    private static byte[]? Add(byte[] bytes, string name, out string? problem)
    {
        if (JsonText.Parse(bytes, out problem) is not { } text)
        {
            return null;
        }

        if (text.Strings(AllowList, out problem) is not { } allow)
        {
            return null;
        }

        return allow.Any(rule => Approves(rule, name)) ? bytes : text.Add(AllowList, Rule(name), out problem);
    }

    /// <summary>What an edit of the bytes comes to: nothing when it changed no byte, a refusal with its reason when it failed.</summary>
    private static Planned Edited(byte[] start, string file, byte[]? edited, string? problem) =>
        edited is null
            ? Planned.Refused($"in '{file}', {problem}")
            : edited.AsSpan().SequenceEqual(start) ? Planned.Unchanged : new Planned(edited, null);
}
