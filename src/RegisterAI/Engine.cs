// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI;

/// <summary>An entry as a result reports it.</summary>
/// <param name="State">Whose it is.</param>
/// <param name="Command">Its command.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="EnvironmentNames">Its environment variables' names.</param>
/// <param name="ResolvesTo">The file its command resolves to.</param>
/// <param name="Codex">The settings of a Codex entry that exists; null for Claude Code and where there is no entry.</param>
internal sealed record EntryView(State State, string? Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> EnvironmentNames, string? ResolvesTo, CodexSettings? Codex = null)
{
    /// <summary>
    /// How the entry's tools are approved, in one word for every client:
    /// <see cref="ApprovalWords.Approve"/>, another word the client has for it,
    /// <see cref="ApprovalWords.None"/> when the entry says nothing, or null when this
    /// version does not set it for that client or it is not known.
    /// </summary>
    public string? ToolApproval { get; init; }

    /// <summary>Whether the client has the entry switched on, or null where there is no entry or the client does not say.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Why the client has it switched off, in its own words, or null when it gives none.</summary>
    public string? DisabledReason { get; init; }
}

/// <summary>One client command that ran.</summary>
/// <param name="Argv">The client and its arguments, environment values redacted.</param>
/// <param name="ExitCode">Its exit code, or null.</param>
/// <param name="TimedOut">Whether it was stopped for running too long.</param>
internal sealed record Ran(IReadOnlyList<string> Argv, int? ExitCode, bool TimedOut);

/// <summary>A condition worth telling the caller, with a command that addresses it when there is one.</summary>
/// <param name="Code">The published code.</param>
/// <param name="Text">The sentence.</param>
/// <param name="Command">A command a person can run, or null.</param>
internal sealed record AdviceItem(string Code, string Text, string? Command);

/// <summary>What one verb found and did for one client.</summary>
internal sealed record ClientResult
{
    /// <summary>The client.</summary>
    public required ClientId Client { get; init; }

    /// <summary>The client executable used, or null when none was found.</summary>
    public string? ClientPath { get; init; }

    /// <summary>The file the entry lives in.</summary>
    public string? Config { get; init; }

    /// <summary>The entry before anything ran. For status, the answer.</summary>
    public required EntryView Before { get; init; }

    /// <summary>What was done.</summary>
    public Change Action { get; init; }

    /// <summary>The entry afterwards: read back after a write, predicted in a dry run.</summary>
    public required EntryView After { get; init; }

    /// <summary>The client commands that ran, reads and writes.</summary>
    public IReadOnlyList<Ran> Ran { get; init; } = [];

    /// <summary>What the client printed while writing.</summary>
    public string? Said { get; init; }

    /// <summary>Conditions worth telling the caller.</summary>
    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];

    /// <summary>The line that makes the same change by hand.</summary>
    public string? Manual { get; init; }

    /// <summary>Why the result is not what was asked for, or null.</summary>
    public string? Error { get; init; }
}

/// <summary>A whole run's results and exit code.</summary>
/// <param name="Results">One per client, in the fixed order.</param>
/// <param name="ExitCode">The exit code.</param>
internal sealed record EngineResult(IReadOnlyList<ClientResult> Results, int ExitCode);

/// <summary>
/// Reads each client's entry, decides, runs the client's own command, reads the entry
/// back, and reports. It writes an entry only through the client's own command and never
/// touches an entry that is not the caller's own. The one file it edits itself is Claude
/// Code's settings.json, for the approval of the caller's own server's tools, because
/// Claude Code has no command that writes a permission rule.
/// </summary>
/// <remarks>
/// <para>
/// Every write is followed by a read of the same configuration, and the write counts
/// as done only when that read shows the entry the caller asked for. A client's exit
/// code alone is not trusted: Claude Code exits 1 for every failure it has, a duplicate
/// included, and Codex exits 0 when it removes something that was not there.
/// </para>
/// <para>
/// A Codex entry's settings are read with <c>codex mcp get</c> and written through
/// <c>codex app-server</c>, only when one differs from what is asked, a rewrite of the
/// entry dropped one the caller's own entry had, or the entry does not say how its tools
/// are approved, which register then approves. A setting that does not read back as
/// written is reported with the <c>codex-settings-not-set</c> advice, never as a failed
/// registration: a Codex too old for a key, or one whose app-server cannot write it,
/// still gets its entry.
/// </para>
/// </remarks>
internal static partial class Engine
{
    /// <summary>Runs status, register or unregister for every client asked about.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The results and the exit code.</returns>
    public static async Task<EngineResult> RunAsync(Request request, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(machine);

        var started = machine.Clock.GetTimestamp();
        var results = new List<ClientResult>();

        foreach (var client in request.Clients)
        {
            var run = new ClientRun(client, request, machine, started);
            results.Add(await run.ExecuteAsync().ConfigureAwait(false));
        }

        return new EngineResult(results, ExitCode(request, results));
    }

    /// <summary>
    /// The exit code: the first of 1, 4, 3, 5 and 0 that any client's result calls for,
    /// except that with <c>--client all</c> a client that was not found counts only when
    /// none was found.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="results">The results.</param>
    /// <returns>The exit code.</returns>
    public static int ExitCode(Request request, IReadOnlyList<ClientResult> results)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(results);

        var codes = results.Select(result => CodeOf(request.Verb, result)).ToList();

        foreach (var code in Vocabulary.ExitCodeOrder)
        {
            var applies = code is 5
                ? codes.Contains(5) && (!request.AllClients || codes.All(each => each is 5))
                : code is 0 || codes.Contains(code);

            if (applies)
            {
                return code;
            }
        }

        return 0;
    }

    /// <summary>What one result calls for, alone.</summary>
    /// <param name="verb">The verb.</param>
    /// <param name="result">The result.</param>
    /// <returns>1, 3, 4, 5 or 0.</returns>
    public static int CodeOf(Verb verb, ClientResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (verb is Verb.Status)
        {
            return result.Before.State switch
            {
                State.Unreadable => 4,
                State.Unknown => 5,
                _ => 0,
            };
        }

        return result.Action switch
        {
            Change.Failed => 1,
            Change.RefusedUnreadable => 4,
            Change.RefusedForeign => 3,
            Change.ClientNotFound => 5,
            _ => 0,
        };
    }

    /// <summary>
    /// What a verb does about a state: the state-by-verb table, in one place. A write
    /// that needs a client which was not found becomes <see cref="Change.ClientNotFound"/>
    /// in the caller.
    /// </summary>
    /// <param name="request">The verb and its flags.</param>
    /// <param name="state">The entry's state.</param>
    /// <param name="namesCommand">Whether the entry names exactly the caller's command.</param>
    /// <returns>The action.</returns>
    public static Change Decide(Request request, State state, bool namesCommand)
    {
        ArgumentNullException.ThrowIfNull(request);

        return (request.Verb, state) switch
        {
            (_, State.Unknown) => Change.ClientNotFound,
            (_, State.Unreadable) => Change.RefusedUnreadable,
            (Verb.Register, State.Foreign) => request.TakeOver ? Change.Replaced : Change.RefusedForeign,
            (Verb.Register, State.Absent) => Change.Added,
            (Verb.Register, State.Ours) => request.Replace ? Change.Replaced : Change.None,

            // Own and stale: rewritten, unless it already names the command and only the
            // file is missing, which a rewrite would not change.
            (Verb.Register, State.OursStale) => namesCommand && !request.Replace ? Change.None : Change.Replaced,
            (Verb.Unregister, State.Foreign) => Change.RefusedForeign,
            (Verb.Unregister, State.Absent) => Change.None,
            (Verb.Unregister, State.Ours or State.OursStale) => Change.Removed,
            _ => Change.None,
        };
    }

    /// <summary>One client's part of a run.</summary>
    private sealed partial class ClientRun(ClientId client, Request request, Machine machine, long started)
    {
        private const string SettingsNotSet = "codex-settings-not-set";
        private const string ClaudeNotSet = "claude-settings-not-set";

        /// <summary>
        /// What a client command that writes needs left before it is started, 3 s, or half
        /// of --timeout when that is less. A write cut off half way can leave the client's
        /// own lock behind, and the next write then waits for it: measured 2026-12-15, a
        /// Claude Code add ended in the middle left it in 3 of 13 tries, and the next add
        /// took 10 to 13 s. A whole write took 0.47 to 2.4 s then. On 2026-12-21 a Claude
        /// Code write took 0.47 to 1.75 s in 90 tries and a Codex write 0.08 to 0.34 s in
        /// 45, and a conversation with app-server less than 3 s in 49 of 51 and 3.75 s and
        /// 10.36 s in the other two (docs/clients.md).
        /// </summary>
        private static readonly TimeSpan WriteNeeds = TimeSpan.FromSeconds(3);

        private readonly List<Ran> _ran = [];
        private readonly List<string> _said = [];
        private readonly string? _clientPath = ClientRules.Locate(client, request, machine);
        private readonly string _config = ClientRules.ConfigFile(client, machine);
        private readonly string _settings = ClaudeSettings.UserFile(machine);

        /// <summary>What is left of the run's budget.</summary>
        private TimeSpan Left => request.Timeout - machine.Clock.GetElapsedTime(started);

        /// <summary>What has to be left before client commands that write are started, one after the other: what one needs, for each.</summary>
        private TimeSpan Needed(int commands) => TimeSpan.FromTicks(Math.Min(WriteNeeds.Ticks, request.Timeout.Ticks / 2) * commands);

        public async Task<ClientResult> ExecuteAsync()
        {
            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var before = View(reading, unknown);

            before = Approved(Holding(before, await ReadSettingsAsync(before).ConfigureAwait(false)));

            if (request.Verb is Verb.Status)
            {
                return Result(before, Change.None, before) with
                {
                    Advice = [.. EntryAdvice(before), .. Overridden(before, ClaudeNow)],
                    Error = reading.Unreadable ?? (unknown ? ClientRules.NotFound(client, request, machine, forStatus: true) : null),
                };
            }

            var change = Decide(request, before.State, Ownership.NamesCommand(reading.Entry, request));

            if ((change is Change.Added or Change.Replaced or Change.Removed) && _clientPath is null)
            {
                change = Change.ClientNotFound;
            }

            var manual = ClientRules.Manual(client, request, add: request.Verb is Verb.Register);

            if (change is not (Change.Added or Change.Replaced or Change.Removed))
            {
                var kept = Result(before, change, before) with
                {
                    Manual = manual,
                    Advice = change is Change.None ? EntryAdvice(before) : [],
                    Error = change switch
                    {
                        Change.RefusedForeign => Foreign(before),
                        Change.RefusedUnreadable => reading.Unreadable + " Nothing was changed.",
                        Change.ClientNotFound => ClientRules.NotFound(client, request, machine),
                        _ => null,
                    },
                };

                return await SettleAsync(kept).ConfigureAwait(false);
            }

            if (request.DryRun)
            {
                var predicted = change is Change.Removed ? Empty(State.Absent) : Wanted(before);

                return await SettleAsync(Result(before, change, predicted) with { Manual = manual, Advice = ChangeAdvice(change, predicted) }).ConfigureAwait(false);
            }

            return await SettleAsync(await RewriteAsync(before, change, manual).ConfigureAwait(false)).ConfigureAwait(false);
        }

        /// <summary>
        /// Makes a registered Codex entry's settings read as wanted: what the caller named;
        /// for a rewrite of the caller's own entry that removed it and added it again, every
        /// setting the old entry had and the caller did not name, because <c>codex mcp add</c>
        /// writes none of them; and the approval of its tools where the entry says nothing
        /// about it. Only the settings that differ are written, all in one conversation with
        /// <c>codex app-server</c>, and each is read back before it counts.
        /// </summary>
        private async Task<ClientResult> SettleAsync(ClientResult result)
        {
            if (client is ClientId.ClaudeCode)
            {
                return request.Verb switch
                {
                    Verb.Register => await ApproveClaudeAsync(result).ConfigureAwait(false),
                    Verb.Unregister => await ForgetClaudeAsync(result).ConfigureAwait(false),
                    _ => result,
                };
            }

            if (request.Verb is not Verb.Register || client is not ClientId.Codex || result.Action is not (Change.None or Change.Added or Change.Replaced))
            {
                return result;
            }

            var current = result.After.Codex ?? CodexSettings.None;
            var (target, notes) = Target(result, current);
            var differing = CodexSetting.All
                .Where(setting => target.TryGetValue(setting.Key, out var wish) && (current.Error is not null || !setting.Same(current[setting], wish.Value)))
                .ToList();

            if (differing.Count is 0)
            {
                return Settled(result, result.After, updated: false, [], notes);
            }

            // What a write leaves beside settings that could not be read is not known, so a
            // dry run predicts the write and not the settings.
            if (request.DryRun)
            {
                var changes = differing.ToDictionary(setting => setting.Key, setting => target[setting.Key].Value, StringComparer.Ordinal);

                return Settled(result, Holding(result.After, current.Error is null ? current.With(changes) : current), updated: true, [], notes);
            }

            // Once the old entry is gone, this talk writes the settings it had and those the
            // call names with whatever is left, as the add does.
            var whateverIsLeft = result.Action is Change.Replaced && AfterTheRemove(result.Before) is not null;
            List<CodexAppServer.Edit> edits = [.. differing.SelectMany(setting => CodexAppServer.EditsFor(request.Name, setting, target[setting.Key].Value))];
            var talked = await TalkAsync(edits, whateverIsLeft).ConfigureAwait(false);
            var read = await GetSettingsAsync().ConfigureAwait(false);
            var missing = CodexSetting.All
                .Where(setting => target.TryGetValue(setting.Key, out var wish) && (read.Error is not null || !setting.Same(read[setting], wish.Value)))
                .Select(setting => new Missing(setting, target[setting.Key], Reads(read, setting), Why(setting, talked, read)))
                .ToList();

            // A setting counts as updated only when it was written and reads back as asked.
            var updated = differing.Any(setting => missing.All(item => item.Setting != setting));

            return Settled(result, Holding(result.After, read), updated, missing, notes) with
            {
                Said = Redact(string.Join('\n', _said)),
            };
        }

        /// <summary>
        /// The settings wanted for the entry: those the caller named; for a rewrite of the
        /// caller's own entry that removed it and added it again, those the old entry had that
        /// the caller did not name, where one written in place still has them; and how its
        /// tools are approved. A foreign entry taken over passes nothing on, because its
        /// settings were chosen for somebody else's server: it is approved as a new one is.
        /// </summary>
        /// <param name="result">What was found and done so far.</param>
        /// <param name="current">The settings the entry has now.</param>
        /// <returns>What each setting has to read, and the advice about what could not be told.</returns>
        private (Dictionary<string, Wish> Target, List<AdviceItem> Notes) Target(ClientResult result, CodexSettings current)
        {
            var target = request.CodexAsked.ToDictionary(asked => asked.Key, asked => new Wish(asked.Value), StringComparer.Ordinal);
            var notes = new List<AdviceItem>();
            var old = result.Action is Change.Replaced && result.Before.State is State.Ours or State.OursStale && !_inPlace ? result.Before.Codex : null;

            if (old?.Error is { } unread)
            {
                notes.Add(new(SettingsNotSet, $"The old entry's Codex settings could not be read before it was written again, so any it had that were not named are gone. {unread}", null));
            }
            else if (old is not null)
            {
                foreach (var setting in CodexSetting.All.Where(setting => !target.ContainsKey(setting.Key) && old[setting] is not null))
                {
                    target[setting.Key] = new(old[setting]);
                }
            }

            if (!request.CodexAsked.ContainsKey(CodexSetting.Approval.Key) && Approve(target, result, current) is { } untold)
            {
                notes.Add(untold);
            }

            return (target, notes);
        }

        /// <summary>
        /// The settings a rewrite of the caller's own Codex entry that removed it writes back
        /// after the add, which writes none of them: each that the old entry had and the call
        /// does not name, less an approval the call sets or takes away with
        /// <c>--tool-approval</c>. A rewrite in place removed nothing and
        /// writes nothing back, and nothing is written back when the old entry's settings
        /// could not be read.
        /// </summary>
        /// <param name="before">The entry as it was before the write, with its settings.</param>
        /// <returns>The settings, each with the old entry's value.</returns>
        private Dictionary<string, string> Carried(EntryView before)
        {
            var carried = new Dictionary<string, string>(StringComparer.Ordinal);

            if (_inPlace || client is not ClientId.Codex || before.State is not (State.Ours or State.OursStale) || before.Codex is not { Error: null } old)
            {
                return carried;
            }

            foreach (var setting in CodexSetting.All.Where(setting => !request.CodexAsked.ContainsKey(setting.Key)))
            {
                if (old[setting] is { } value)
                {
                    carried[setting.Key] = value;
                }
            }

            var approval = CodexSetting.Approval.Key;

            if (request.ToolApproval is ApprovalWords.Approve || (request.ToolApproval is ApprovalWords.Unset && carried.GetValueOrDefault(approval) is ApprovalWords.Approve))
            {
                _ = carried.Remove(approval);
            }

            return carried;
        }

        /// <summary>
        /// What the conversation after the add of a rewrite that removed the Codex entry
        /// writes, as the words of a refusal, or null when it writes nothing that counts: the
        /// settings of the caller's own old entry that are carried, and the settings the call
        /// names, the approval <c>--tool-approval approve</c> asks for among them where
        /// <c>--codex-tool-approval</c> does not take its place.
        /// <c>codex mcp add</c> writes none of them, so such a conversation starts with
        /// whatever is left, and its time is reserved before the remove. A setting the call
        /// takes away is not there after the add, so nothing writes it, and the approval a
        /// new entry gets by default counts only where the old entry had it, as a carried
        /// one. A rewrite in place removed nothing.
        /// </summary>
        /// <param name="before">The entry as it was before the write, with its settings.</param>
        /// <returns>The words, or null.</returns>
        private string? AfterTheRemove(EntryView before)
        {
            if (_inPlace || client is not ClientId.Codex)
            {
                return null;
            }

            if (Carried(before).Count > 0)
            {
                return "writing back its settings";
            }

            return request.CodexAsked.Values.Any(value => value is not null)
                || (request.ToolApproval is ApprovalWords.Approve && !request.CodexAsked.ContainsKey(CodexSetting.Approval.Key))
                ? "writing the settings asked for"
                : null;
        }

        /// <summary>
        /// Adds how the entry's tools are approved, where <c>--codex-tool-approval</c> does
        /// not say it. <c>--tool-approval approve</c> is wanted over whatever the entry says.
        /// Without the option the approval is wanted where the entry says nothing: a word it
        /// has is somebody's choice, and stays. <c>--tool-approval unset</c> takes an approval
        /// away and leaves every other word for the same reason.
        /// </summary>
        /// <param name="target">The settings wanted so far, which holds a word carried over from the old entry.</param>
        /// <param name="result">What was found and done so far.</param>
        /// <param name="current">The settings the entry has now.</param>
        /// <returns>The advice when the settings of an entry that was kept or written in place could not be read: it may hold such a word, so nothing is written over it.</returns>
        private AdviceItem? Approve(Dictionary<string, Wish> target, ClientResult result, CodexSettings current)
        {
            var approval = CodexSetting.Approval;
            var carried = target.GetValueOrDefault(approval.Key)?.Value;

            if (request.ToolApproval is ApprovalWords.Approve)
            {
                target[approval.Key] = new(ApprovalWords.Approve);
                return null;
            }

            if ((result.Action is Change.None || _inPlace) && current.Error is { } unread)
            {
                var untold = request.ToolApproval is ApprovalWords.Unset
                    ? $"is {ApprovalWords.Approve}, and it took nothing away"
                    : $"is set, and it did not write its default, {ApprovalWords.Approve}";

                return new(SettingsNotSet, $"The entry's Codex settings could not be read, so RegisterAI cannot tell whether {approval.Key} {untold}. {unread}", null);
            }

            var word = carried ?? current[approval];

            if (request.ToolApproval is ApprovalWords.Unset)
            {
                if (word is ApprovalWords.Approve)
                {
                    target[approval.Key] = new(null);
                }
            }
            else if (word is null)
            {
                target[approval.Key] = new(ApprovalWords.Approve, ByDefault: true);
            }

            return null;
        }

        /// <summary>An entry with its Codex settings, and from them how its tools are approved, once the settings were read.</summary>
        private static EntryView Holding(EntryView view, CodexSettings? settings) => view with
        {
            Codex = settings,
            ToolApproval = settings is { Error: null }
                ? settings[CodexSetting.Approval] ?? ApprovalWords.None
                : null,
        };

        /// <summary>
        /// The caller's own Claude Code entry with how its tools are approved, by the rules in
        /// the user's settings.json and in an organisation's settings. A foreign entry's approval is not the caller's to report,
        /// and unregister reports none.
        /// </summary>
        private EntryView Approved(EntryView view) =>
            client is ClientId.ClaudeCode && request.Verb is not Verb.Unregister && view.State is State.Ours or State.OursStale
                ? view with { ToolApproval = Elsewhere.Word(ClaudeNow()) }
                : view;

        /// <summary>Claude Code's rules outside the user's settings.json, read once in a run: RegisterAI changes none of them.</summary>
        private ClaudeElsewhere Elsewhere =>
            field ??= ClaudeElsewhere.Read(machine, _config, _settings, request.Name, () => Left > TimeSpan.Zero);

        /// <summary>The advice that names each rule outside the user's settings.json that wins over it, for the caller's own Claude Code entry.</summary>
        private List<AdviceItem> Overridden(EntryView entry, Func<ClaudeApproval> user) =>
            client is ClientId.ClaudeCode && entry.State is State.Ours or State.OursStale && Elsewhere.Advice(user()) is { } text
                ? [new("approval-overridden", text, null)]
                : [];

        /// <summary>How the user's settings.json approves the caller's server's tools now.</summary>
        private ClaudeApproval ClaudeNow() =>
            ClaudeSettings.View(_settings, ClaudeSettings.Load(_settings), request.Name);

        /// <summary>
        /// Makes Claude Code approve the tools of the caller's own server as asked: the rule
        /// <c>mcp__&lt;name&gt;__*</c> in the user's settings.json, added where the files say
        /// nothing about the server, over a word of its own with <c>--tool-approval approve</c>,
        /// and taken out with <c>unset</c>. The file is edited as text and read back before it
        /// counts. A running session picks the rule up on its next turn, so a kept entry whose
        /// rule was written is updated and needs no restart.
        /// </summary>
        private async Task<ClientResult> ApproveClaudeAsync(ClientResult result)
        {
            if (result.Action is not (Change.None or Change.Added or Change.Replaced) || result.After.State is not (State.Ours or State.OursStale))
            {
                return result;
            }

            // Without the option, a word the files have, the server's or its tools', stays.
            var byDefault = request.ToolApproval is not (ApprovalWords.Approve or ApprovalWords.Unset);
            var before = ClaudeNow();
            var quiet = byDefault && before.Word is not ApprovalWords.None;

            // A rule Claude Code reads as another server's as well is neither written nor taken out.
            var another = ClaudeSettings.ReadAsAnother(request.Name);
            var rule = quiet || another is not null ? null : ClaudeSettings.Register(request.ToolApproval, _settings, request.Name);
            ClaudeApproval read;
            bool written;
            string? failed;

            if (request.DryRun)
            {
                var user = Predicted(rule, ClaudeSettings.Load(_settings));

                read = ClaudeSettings.View(_settings, user.After, request.Name);
                written = user.Written;
                failed = user.Failed;
            }
            else
            {
                var user = rule is null ? new Wrote(false, null) : await WriteSettingsAsync(_settings, rule).ConfigureAwait(false);

                read = ClaudeNow();
                written = user.Written;
                failed = user.Problem;
            }

            var taken = request.ToolApproval switch
            {
                ApprovalWords.Approve => read.Word is ApprovalWords.Approve,
                ApprovalWords.Unset => read.Word is not (null or ApprovalWords.Approve),
                _ => read.Word is not (null or ApprovalWords.None),
            };
            var advice = new List<AdviceItem>(result.Advice);

            if (another is not null && !quiet)
            {
                advice.Add(new(ClaudeNotSet, request.ToolApproval is ApprovalWords.Unset
                    ? $"RegisterAI took no rule out of '{_settings}': {another}, so a rule of that form may be that server's. A server whose name holds '__' or ends in '_' gets no rule from RegisterAI."
                    : $"RegisterAI wrote no approval of this server's tools into '{_settings}': {another}, and would approve them too. A server whose name holds '__' or ends in '_' gets no rule; with a name without them it gets one.", null));
            }

            if (failed is not null || (!taken && (another is null || quiet)))
            {
                advice.Add(new(ClaudeNotSet, ClaudeNotTaken(read, failed, written && !request.DryRun), null));
            }

            advice.AddRange(Overridden(result.After, () => read));

            // What was written counts, also beside a rule that wins over it: the advice says so.
            return result with
            {
                Action = result.Action is Change.None && written ? Change.Updated : result.Action,
                After = result.After with { ToolApproval = Elsewhere.Word(read) },
                Advice = advice,
            };
        }

        /// <summary>What a plan would make of a file in a dry run, without writing it.</summary>
        private static Prediction Predicted(Func<byte[]?, Planned>? plan, Loaded loaded)
        {
            if (plan is null)
            {
                return new Prediction(loaded, false, null);
            }

            if (loaded.Problem is { } unread)
            {
                return new Prediction(loaded, false, unread);
            }

            var planned = plan(loaded.Bytes);

            return planned.Problem is { } refused ? new Prediction(loaded, false, refused)
                : planned.Bytes is { } bytes ? new Prediction(new Loaded(bytes, null), true, null)
                : new Prediction(loaded, false, null);
        }

        /// <summary>
        /// Writes the user's settings.json with the time that is left: the one place every
        /// settings write of a run goes through. It is started only with what a
        /// client command that writes needs, because a write cut off half way leaves Claude
        /// Code's lock folder behind as well; too late, it is not started, and the reason is
        /// the problem an advice names. After the entry was removed it is started with
        /// whatever is left, also with nothing: a later status reads the entry absent, so no
        /// later call would take the approval out.
        /// </summary>
        private async Task<Wrote> WriteSettingsAsync(string file, Func<byte[]?, Planned> plan, bool afterRemove = false)
        {
            var left = Left;
            var needed = Needed(1);

            return left < needed && !afterRemove
                ? new Wrote(false, TooLate($"writing '{file}'", needed, left))
                : await SettingsFile.WriteAsync(file, plan, left).ConfigureAwait(false);
        }

        /// <summary>
        /// Takes out what register wrote once the entry is gone, so that no later server of
        /// that name is approved in advance: the rule in the user's settings.json. The rule
        /// stays while Claude Code's user file still holds an entry of
        /// that name, at user scope or at local scope in a project, because that entry uses
        /// it; a project's .mcp.json elsewhere cannot be seen from here. A rule a person wrote
        /// in another form is not register's, and stays.
        /// </summary>
        private async Task<ClientResult> ForgetClaudeAsync(ClientResult result)
        {
            if (result.Action is not Change.Removed && !(result.Action is Change.None && result.Before.State is State.Absent))
            {
                return result;
            }

            var advice = new List<AdviceItem>(result.Advice);
            var removed = result.Action is Change.Removed;

            // RegisterAI writes no rule for a name Claude Code reads as another server's as
            // well, and a rule of that form may be that server's: it stays.
            if (ClaudeSettings.ReadAsAnother(request.Name) is not null)
            {
                return result;
            }

            var user = _config;
            var used = Entries.ClaudeHoldsAnywhere(user, request.Name);
            var rule = ClaudeSettings.Rule(request.Name);

            if (used is null)
            {
                advice.Add(new(ClaudeNotSet, $"'{user}' could not be read, so RegisterAI cannot tell whether another entry named '{request.Name}' still uses the approval {rule}, and left it in '{_settings}'.", null));
            }
            else if (used is false && !request.DryRun)
            {
                var wrote = await WriteSettingsAsync(_settings, ClaudeSettings.Unregister(_settings, request.Name), afterRemove: removed).ConfigureAwait(false);

                if (wrote.Problem is { } problem && !wrote.Written)
                {
                    advice.Add(new(ClaudeNotSet, $"The approval {rule} could not be taken out of '{_settings}': {problem}. Claude Code runs the tools of a server named '{request.Name}' without asking until it goes.", null));
                }
            }

            return result with { Advice = advice };
        }

        /// <summary>What a dry run predicts of one settings file.</summary>
        /// <param name="After">What the file would hold.</param>
        /// <param name="Written">Whether it would be written.</param>
        /// <param name="Failed">Why it could not be, or null.</param>
        private sealed record Prediction(Loaded After, bool Written, string? Failed);

        /// <summary>Why Claude Code's approval does not read as asked, as a sentence.</summary>
        /// <param name="read">How the user's settings.json approves the server's tools now.</param>
        /// <param name="failed">Why a write failed, or null.</param>
        /// <param name="ruleWritten">Whether the rule was written into the user's settings.json in this run.</param>
        private string ClaudeNotTaken(ClaudeApproval read, string? failed, bool ruleWritten)
        {
            if (failed is not null)
            {
                return $"Claude Code's approval of this server's tools was not written: {failed}. The entry is registered as it reads.";
            }

            if (read.Problem is { } unread)
            {
                return $"RegisterAI cannot tell how Claude Code approves this server's tools, and wrote nothing: {unread}. The entry is registered as it reads.";
            }

            var wrote = $"RegisterAI wrote the rule {ClaudeSettings.Rule(request.Name)} into '{_settings}'";

            return read.Word switch
            {
                ClaudeSettings.Deny when ruleWritten => $"{wrote}, and a deny rule there that covers this server wins over it, so Claude Code does not offer its tools. A deny rule is a person's, and RegisterAI leaves it.",
                ClaudeSettings.Ask when ruleWritten => $"{wrote}, and an ask rule there that covers other servers as well covers this one and wins over it, so Claude Code asks before each of its tools. RegisterAI takes out only the server's own ask rules, {"mcp__" + request.Name} and {ClaudeSettings.Rule(request.Name)}.",
                ClaudeSettings.Deny => $"A deny rule in '{_settings}' covers this server, so Claude Code does not offer its tools. A deny rule is a person's, and RegisterAI leaves it.",
                ClaudeSettings.Ask => $"An ask rule in '{_settings}' that covers other servers as well covers this one, so Claude Code asks before each of its tools. RegisterAI takes out only the server's own ask rules, {"mcp__" + request.Name} and {ClaudeSettings.Rule(request.Name)}.",
                ApprovalWords.Approve => $"'{_settings}' still approves this server's tools: the rule did not go.",
                _ => $"'{_settings}' does not approve this server's tools: the rule {ClaudeSettings.Rule(request.Name)} does not read back.",
            };
        }

        /// <summary>
        /// The result with its entry's settings as they now read, the action that follows
        /// from them, and the advice about any that did not take or could not be told. A kept
        /// entry becomes <see cref="Change.Updated"/> only when a setting was written and
        /// reads back.
        /// </summary>
        private ClientResult Settled(ClientResult result, EntryView after, bool updated, List<Missing> missing, List<AdviceItem> notes)
        {
            var action = result.Action is Change.None && updated ? Change.Updated : result.Action;
            var advice = action is Change.Updated && result.Action is Change.None ? ChangeAdvice(action, after) : [.. result.Advice];

            if (missing.Count > 0)
            {
                advice.Add(NotSet(missing));
            }

            advice.AddRange(notes);

            return result with { Action = action, After = after, Advice = advice };
        }

        /// <summary>Why one setting does not read as it was written.</summary>
        private string Why(CodexSetting setting, Talked talked, CodexSettings read)
        {
            var answers = talked.Talk.Answers.Where(answer => answer.Edit.Setting == setting).ToList();

            if (answers.FirstOrDefault(answer => !answer.Written) is { } refused)
            {
                return "Codex refused the write: " + refused.Refusal;
            }

            if (!answers.Any(answer => answer.Edit.KeyPath.EndsWith("." + setting.Key, StringComparison.Ordinal)))
            {
                return Stopped(talked.Talk, talked.Outcome);
            }

            if (read.Error is { } unread)
            {
                return "it could not be read back: " + unread;
            }

            return answers.Any(answer => answer.Status is "okOverridden")
                ? "Codex took the write and reports that a layer above the user configuration overrides it"
                : "Codex took the write, and 'codex mcp get' does not show it back, which is how a Codex that does not know the key answers";
        }

        /// <summary>How a conversation ended before it answered a write.</summary>
        private string Stopped(CodexAppServer talk, RunOutcome outcome)
        {
            if (outcome.Failure is { } failure)
            {
                return "'codex app-server' could not be started: " + failure;
            }

            // Redacted before it is cut, so that a cut in the middle of a value leaves no part of it.
            var said = outcome.Output.Length > 0 ? ", saying: " + Clip(Redact(outcome.Output)) : string.Empty;

            // The talk stops at the first line of its output that is not UTF-8, so this is
            // why nothing after it was answered.
            if (outcome.NotUtf8)
            {
                return "'codex app-server' printed output that is not UTF-8" + said;
            }

            return outcome.TimedOut
                ? $"'codex app-server' did not answer in time and was stopped{(talk.Failure is { } how ? " (" + how + ")" : string.Empty)}{said}"
                : $"'codex app-server' exited {outcome.ExitCode}{(talk.Failure is { } why ? ", and " + why : string.Empty)}{said}";
        }

        /// <summary>What a setting reads as, for a sentence: its value, <c>not set</c>, or <c>not known</c> when the read failed.</summary>
        private static string Reads(CodexSettings settings, CodexSetting setting) =>
            settings.Error is not null ? "not known" : settings[setting] ?? "not set";

        private static AdviceItem NotSet(List<Missing> missing)
        {
            var items = missing.Select(item => $"{item.Setting.Key} {(item.Wanted.ByDefault ? "by default" : "asked")} {item.Wanted.Value ?? "not set"}, reads {item.Reads}: {item.Why.TrimEnd('.')}");

            return new(
                SettingsNotSet,
                $"Codex did not take {(missing.Count is 1 ? "this setting" : "these settings")} for the entry, which is registered as it reads: {string.Join("; ", items)}.",
                null);
        }

        /// <summary>
        /// Writes settings through one conversation with <c>codex app-server</c>, within what
        /// is left of the budget: with what a write needs left, or, when it writes settings
        /// after a rewrite removed the entry, with whatever is left. It runs in the user's
        /// Codex home, started in the profile folder as every other Codex call is. With
        /// <paramref name="entry"/> it writes the entry again in place first.
        /// </summary>
        private async Task<Talked> TalkAsync(List<CodexAppServer.Edit> edits, bool whateverIsLeft, CodexAppServer.Entry? entry = null)
        {
            var talk = new CodexAppServer(edits, entry);
            var remaining = Left;
            var needed = Needed(1);
            RunOutcome outcome;

            if (whateverIsLeft ? remaining <= TimeSpan.Zero : remaining < needed)
            {
                outcome = RunOutcome.NotStarted(whateverIsLeft ? Spent() : TooLate(entry is null ? "writing the settings" : "writing the entry again", needed, remaining));
            }
            else
            {
                try
                {
                    outcome = await machine.Converser.ConverseAsync(
                        _clientPath!,
                        CodexAppServer.Arguments,
                        machine.Profile,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        remaining,
                        talk.TalkAsync).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    outcome = RunOutcome.NotStarted(failure.Message);
                }
            }

            _ran.Add(new Ran([_clientPath!, .. CodexAppServer.Arguments], outcome.ExitCode, outcome.TimedOut));
            _said.AddRange(talk.Transcript);

            if (outcome.Output.Length > 0)
            {
                _said.Add(outcome.Output);
            }

            return new Talked(talk, outcome);
        }

        /// <summary>
        /// A Codex entry's settings, read where they are compared or reported: for the
        /// caller's own entry, by status and by register. A foreign entry's settings are not
        /// the caller's to compare, and unregister has nothing to compare them with, so
        /// neither costs a read.
        /// </summary>
        private async Task<CodexSettings?> ReadSettingsAsync(EntryView view) =>
            client is ClientId.Codex && request.Verb is not Verb.Unregister && view.State is State.Ours or State.OursStale
                ? await GetSettingsAsync().ConfigureAwait(false)
                : null;

        private async Task<CodexSettings> GetSettingsAsync()
        {
            var got = await RunAsync(ClientRules.SettingsArguments(request.Name), write: false).ConfigureAwait(false);

            return got.Succeeded
                ? CodexSettings.FromGet(got.Printed, request.Name)
                : CodexSettings.Unread($"'codex mcp get {request.Name}' {got.Ending}{(got.Output.Length > 0 ? ", saying: " + Clip(Redact(got.Output)) : string.Empty)}.");
        }

        private string Spent() =>
            string.Create(CultureInfo.InvariantCulture, $"the run's --timeout of {request.Timeout.TotalSeconds} s was spent before it started");

        /// <summary>Why a write was not started, with what was left rounded down, so that it never reads as enough.</summary>
        private string TooLate(string what, TimeSpan needed, TimeSpan left) =>
            string.Create(CultureInfo.InvariantCulture, $"{what} needs {needed.TotalSeconds:0.#} s, and {Math.Floor(Math.Max(left.TotalSeconds, 0) * 10) / 10:0.#} s of the run's --timeout of {request.Timeout.TotalSeconds} s was left");

        private async Task<ClientResult> WriteAsync(EntryView before, Change change, string manual)
        {
            // A rewrite is two commands, and three when the conversation after the add writes
            // settings, the old entry's or those the call names, of which the add writes none.
            // It is started only with what one needs left for each. Once the old entry is gone
            // the new one is written with whatever is left, because without it there is no
            // entry at all, and so are those settings.
            var alsoWrites = change is Change.Replaced ? AfterTheRemove(before) : null;
            var left = Left;
            var needed = Needed(change is Change.Replaced ? (alsoWrites is null ? 2 : 3) : 1);

            if (left < needed)
            {
                var what = change switch
                {
                    Change.Added => "writing the entry",
                    Change.Removed => "removing the entry",
                    _ when alsoWrites is not null => "removing the entry, writing it again and " + alsoWrites,
                    _ => "removing the entry and writing it again",
                };

                _ran.Add(new Ran(Argv(change is Change.Added ? ClientRules.AddArguments(client, request) : ClientRules.RemoveArguments(client, request.Name)), null, false));

                // After a write that failed the settings are not known, and with them how the
                // tools are approved, as after a write that was started and failed.
                return Result(before, Change.Failed, Holding(before, null)) with
                {
                    Manual = manual,
                    Error = $"{client.Info().Executable} was not started: {TooLate(what, needed, left)}. Nothing was changed. Run it again with a larger --timeout.",
                };
            }

            RunOutcome? last = null;

            if (change is Change.Replaced or Change.Removed)
            {
                last = await RunAsync(ClientRules.RemoveArguments(client, request.Name), write: true).ConfigureAwait(false);
            }

            if (change is Change.Added or Change.Replaced)
            {
                last = await RunAsync(ClientRules.AddArguments(client, request), write: true).ConfigureAwait(false);
            }

            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var after = View(reading, unknown);
            var error = Confirm(change, last!, reading, after);

            if (error is null)
            {
                after = Approved(Holding(after, await ReadSettingsAsync(after).ConfigureAwait(false)));
            }

            return Result(before, error is null ? change : Change.Failed, after) with
            {
                Said = _said.Count > 0 ? Redact(string.Join('\n', _said)) : null,
                Manual = manual,
                Advice = error is null ? ChangeAdvice(change, after) : [],
                Error = error,
            };
        }

        /// <summary>Why a write is not confirmed, or null when the entry reads as asked.</summary>
        private string? Confirm(Change change, RunOutcome last, Reading reading, EntryView after)
        {
            var executable = client.Info().Executable;

            if (!last.Succeeded)
            {
                return $"{executable} {last.Ending} while {(change is Change.Removed ? "removing" : "writing")} the entry. What it printed is in 'said'.";
            }

            if (change is Change.Removed)
            {
                return after.State is State.Absent
                    ? null
                    : $"{executable} exited 0, but the entry still reads as {after.State.Word()}{(after.Command is { } left ? " naming '" + left + "'" : string.Empty)}.";
            }

            var entry = reading.Entry;
            var asked = request.Environment.Select(pair => pair.Key).Order(StringComparer.OrdinalIgnoreCase);

            if (reading.Unreadable is { } unreadable)
            {
                return $"{executable} exited 0, but the entry could not be read back: {unreadable}";
            }

            if (entry is null
                || !string.Equals(entry.Command, request.Command, StringComparison.Ordinal)
                || !entry.Arguments.SequenceEqual(request.Arguments, StringComparer.Ordinal)
                || !entry.EnvironmentNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(asked, StringComparer.OrdinalIgnoreCase))
            {
                return entry is null
                    ? $"{executable} exited 0, but no entry named '{request.Name}' reads back."
                    : $"{executable} exited 0, but the entry reads back as '{entry.Command}' with {entry.Arguments.Count} argument(s) and {entry.EnvironmentNames.Count} variable(s), not as written.";
            }

            return null;
        }

        private async Task<(Reading Reading, bool Unknown)> ReadAsync()
        {
            if (client is ClientId.ClaudeCode)
            {
                return (Entries.FromClaudeFile(_config, request.Name), false);
            }

            if (_clientPath is null)
            {
                return (Reading.Nothing, true);
            }

            var listed = await RunAsync(ClientRules.ListArguments(), write: false).ConfigureAwait(false);

            return listed.Succeeded
                ? (Entries.FromCodexList(listed.Printed, request.Name), false)
                : (new Reading(null, $"'codex mcp list --json' {listed.Ending}{(listed.Output.Length > 0 ? ", saying: " + Clip(Redact(listed.Output)) : string.Empty)}, so what Codex has registered is not known."), false);
        }

        /// <summary>The client and its arguments as a result shows them: the value after each --env by its name alone.</summary>
        private List<string> Argv(List<string> arguments)
        {
            var argv = new List<string> { _clientPath! };

            for (var index = 0; index < arguments.Count; index++)
            {
                argv.Add(index > 0 && arguments[index - 1] is "--env" && arguments[index].IndexOf('=', StringComparison.Ordinal) is > 0 and var equals
                    ? arguments[index][..equals] + "=<redacted>"
                    : arguments[index]);
            }

            return argv;
        }

        private async Task<RunOutcome> RunAsync(List<string> arguments, bool write)
        {
            var remaining = Left;
            var argv = Argv(arguments);
            RunOutcome outcome;

            if (remaining <= TimeSpan.Zero)
            {
                outcome = RunOutcome.NotStarted(Spent());
            }
            else
            {
                try
                {
                    outcome = await machine.Runner.RunAsync(
                        _clientPath!,
                        arguments,
                        machine.Profile,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        remaining).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    outcome = RunOutcome.NotStarted(failure.Message);
                }
            }

            _ran.Add(new Ran(argv, outcome.ExitCode, outcome.TimedOut));

            if (write && outcome.Output.Length > 0)
            {
                _said.Add(outcome.Output);
            }

            return outcome;
        }

        private EntryView View(Reading reading, bool unknown)
        {
            if (unknown)
            {
                return Empty(State.Unknown);
            }

            if (reading.Unreadable is not null)
            {
                return Empty(State.Unreadable);
            }

            var entry = reading.Entry;
            var resolved = Ownership.Resolve(entry?.Command, client, machine);

            return new EntryView(
                Ownership.Classify(entry, request, resolved),
                entry?.Command,
                entry?.Arguments ?? [],
                entry?.EnvironmentNames ?? [],
                resolved)
            {
                Enabled = entry?.Enabled,
                DisabledReason = entry?.DisabledReason,
            };
        }

        /// <summary>
        /// The entry the caller asked for, as a dry run predicts it. A Codex entry written by
        /// <c>codex mcp add</c> has none of the settings and is switched on; the caller's own,
        /// which is written again in place, stays switched off where it was.
        /// </summary>
        private EntryView Wanted(EntryView before)
        {
            var kept = before.State is State.Ours or State.OursStale;
            var wanted = new Entry(request.Command, request.Arguments, [.. request.Environment.Select(pair => pair.Key)], IsStdio: true);
            var resolved = Ownership.Resolve(request.Command, client, machine);

            return Holding(
                new EntryView(
                    Ownership.Classify(wanted, request, resolved),
                    wanted.Command,
                    wanted.Arguments,
                    wanted.EnvironmentNames,
                    resolved)
                {
                    Enabled = client is ClientId.Codex ? !kept || before.Enabled is not false : null,
                    DisabledReason = kept ? before.DisabledReason : null,
                },
                client is ClientId.Codex ? CodexSettings.None : null);
        }

        private static EntryView Empty(State state) => new(state, null, [], [], null);

        private ClientResult Result(EntryView before, Change change, EntryView after) => new()
        {
            Client = client,
            ClientPath = _clientPath,
            Config = _config,
            Before = before,
            Action = change,
            After = after,
            Ran = _ran,
        };

        private string Foreign(EntryView before) =>
            before.Command is null
                ? $"The entry named '{request.Name}' is not a local command (it has a URL, another transport or no command), so it is not the caller's. Nothing was changed."
                : $"The entry names '{before.Command}', which is not under an owned root and is not the command given. Nothing was changed.";

        private List<AdviceItem> ChangeAdvice(Change change, EntryView after)
        {
            var advice = new List<AdviceItem>();
            var written = change is not Change.Removed;

            if (client is ClientId.ClaudeCode)
            {
                advice.Add(new("claude-restart-session", "Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.", null));
            }
            else
            {
                advice.Add(new("codex-new-thread", "Codex does not pick up this change in a thread that is already open. Start a new thread to use it.", null));
            }

            if (written)
            {
                advice.AddRange(EntryAdvice(after));
            }

            return advice;
        }

        /// <summary>
        /// What a person should know about the entry as it stands. The caller's own entry that
        /// Codex has switched off: Codex does not start its server, and RegisterAI leaves that
        /// as somebody chose it. And for a bare command Codex finds on the PATH a new program
        /// gets: a Codex started before that folder was on it does not find the command until
        /// it is restarted. RegisterAI changes no PATH; a bare command found nowhere shows as a
        /// null <c>resolvesTo</c>.
        /// </summary>
        private List<AdviceItem> EntryAdvice(EntryView entry)
        {
            var advice = new List<AdviceItem>();

            if (entry is { Enabled: false, State: State.Ours or State.OursStale })
            {
                var remedy = entry.DisabledReason is { } reason
                    ? $"Codex gives as the reason: {reason}."
                    : $"RegisterAI leaves it off; to switch it on, set enabled = true for it in '{_config}'.";

                advice.Add(new("entry-disabled", $"The entry is switched off in Codex, so Codex does not start the server. {remedy}", null));
            }

            if (client is ClientId.Codex && entry.Command is { } command && Ownership.IsBareName(command) && entry.ResolvesTo is not null)
            {
                advice.Add(new("codex-restart-for-path", $"'{command}' is found on PATH at '{entry.ResolvesTo}'. A Codex started before that folder was on PATH does not find it until Codex is restarted.", null));
            }

            return advice;
        }

        /// <summary>Removes every value given with --env from a client's words, also where a message quotes it escaped, and what the message repeats of a file it cannot read. Values shorter than three characters are left, because they would match too much.</summary>
        private string Redact(string text) =>
            Redaction.Apply(text, request.Environment.Select(pair => pair.Value));

        private static string Clip(string text) => text.Length <= 300 ? text : text[..300] + " (cut)";

        /// <summary>What a setting has to read.</summary>
        /// <param name="Value">The value, or null for not set.</param>
        /// <param name="ByDefault">Whether RegisterAI wants it on its own, and neither the call nor the old entry named it.</param>
        private sealed record Wish(string? Value, bool ByDefault = false);

        /// <summary>A setting that does not read as it was wanted, and why.</summary>
        /// <param name="Setting">The setting.</param>
        /// <param name="Wanted">What it had to read.</param>
        /// <param name="Reads">What it reads as: its value, <c>not set</c> or <c>not known</c>.</param>
        /// <param name="Why">Why, as a clause.</param>
        private sealed record Missing(CodexSetting Setting, Wish Wanted, string Reads, string Why);

        /// <summary>How a conversation with <c>codex app-server</c> went.</summary>
        /// <param name="Talk">What was asked and answered.</param>
        /// <param name="Outcome">How the process ended.</param>
        private sealed record Talked(CodexAppServer Talk, RunOutcome Outcome);
    }
}
