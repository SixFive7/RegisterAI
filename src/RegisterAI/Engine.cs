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
    /// How the entry's tools are approved, in one word for every harness:
    /// <see cref="ApprovalWords.Approve"/>, another word the harness has for it,
    /// <see cref="ApprovalWords.None"/> when the entry says nothing, or null when this
    /// version does not set it for that harness or it is not known.
    /// </summary>
    public string? ToolApproval { get; init; }

    /// <summary>Whether the harness has the entry switched on, or null where there is no entry or the harness does not say.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Why the harness has it switched off, in its own words, or null when it gives none.</summary>
    public string? DisabledReason { get; init; }
}

/// <summary>One harness command that ran.</summary>
/// <param name="Argv">The harness and its arguments, environment values redacted.</param>
/// <param name="ExitCode">Its exit code, or null.</param>
/// <param name="TimedOut">Whether it was stopped for running too long.</param>
internal sealed record Ran(IReadOnlyList<string> Argv, int? ExitCode, bool TimedOut);

/// <summary>A condition worth telling the caller, with a command that addresses it when there is one.</summary>
/// <param name="Code">The published code.</param>
/// <param name="Text">The sentence.</param>
/// <param name="Command">A command a person can run, or null.</param>
internal sealed record AdviceItem(string Code, string Text, string? Command);

/// <summary>What one verb found and did for one harness.</summary>
internal sealed record HarnessResult
{
    /// <summary>The harness.</summary>
    public required HarnessId Harness { get; init; }

    /// <summary>The harness executable used, or null when none was found.</summary>
    public string? HarnessPath { get; init; }

    /// <summary>The file the entry lives in.</summary>
    public string? Config { get; init; }

    /// <summary>The entry before anything ran. For status, the answer.</summary>
    public required EntryView Before { get; init; }

    /// <summary>What was done.</summary>
    public Change Action { get; init; }

    /// <summary>The entry afterwards: read back after a write, predicted in a dry run.</summary>
    public required EntryView After { get; init; }

    /// <summary>The harness commands that ran, reads and writes.</summary>
    public IReadOnlyList<Ran> Ran { get; init; } = [];

    /// <summary>What the harness printed while writing.</summary>
    public string? Said { get; init; }

    /// <summary>Conditions worth telling the caller.</summary>
    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];

    /// <summary>The line that makes the same change by hand.</summary>
    public string? Manual { get; init; }

    /// <summary>Why the result is not what was asked for, or null.</summary>
    public string? Error { get; init; }
}

/// <summary>A whole run's results and exit code.</summary>
/// <param name="Results">One per harness, in the fixed order.</param>
/// <param name="ExitCode">The exit code.</param>
internal sealed record EngineResult(IReadOnlyList<HarnessResult> Results, int ExitCode);

/// <summary>
/// Reads each harness's entry, decides, runs the harness's own command, reads the entry
/// back, and reports. It writes an entry only through the harness's own command and never
/// touches an entry that is not the caller's own. The one file it edits itself is Claude
/// Code's settings.json, for the approval of the caller's own server's tools, because
/// Claude Code has no command that writes a permission rule.
/// </summary>
/// <remarks>
/// <para>
/// Every write is followed by a read of the same configuration, and the write counts
/// as done only when that read shows the entry the caller asked for. A harness's exit
/// code alone is not trusted: Claude Code exits 1 for every failure it has, a duplicate
/// included, and Codex exits 0 when it removes something that was not there.
/// </para>
/// <para>
/// A Codex entry's settings are read with <c>codex mcp get</c> and written through
/// <c>codex app-server</c>, only when one differs from what is asked or the entry does not
/// say how its tools are approved, which register then approves. A Codex too old for a
/// key, or one whose app-server cannot write it, still gets its entry.
/// </para>
/// <para>
/// A result whose entry is as asked and whose <see cref="HarnessResult.Error"/> is not null
/// lacks a setting that goes with it, and makes the exit code 6. What a person or their
/// organisation chose, an ask rule that wins over an approval, is advice and no error.
/// </para>
/// </remarks>
internal static partial class Engine
{
    /// <summary>Runs status, register or unregister for every harness asked about.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The results and the exit code.</returns>
    public static async Task<EngineResult> RunAsync(Request request, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(machine);

        var started = machine.Clock.GetTimestamp();
        var results = new List<HarnessResult>();

        foreach (var harness in request.Harnesses)
        {
            var run = new HarnessRun(harness, request, machine, started);
            results.Add(await run.ExecuteAsync().ConfigureAwait(false));
        }

        return new EngineResult(results, ExitCode(request, results));
    }

    /// <summary>
    /// The exit code: the first of 1, 4, 3, 5, 6 and 0 that any harness's result calls for,
    /// except that with <c>--harness all</c> a harness that was not found counts only when
    /// none was found.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="results">The results.</param>
    /// <returns>The exit code.</returns>
    public static int ExitCode(Request request, IReadOnlyList<HarnessResult> results)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(results);

        var codes = results.Select(result => CodeOf(request.Verb, result)).ToList();

        foreach (var code in Vocabulary.ExitCodeOrder)
        {
            var applies = code is 5
                ? codes.Contains(5) && (!request.AllHarnesses || codes.All(each => each is 5))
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
    /// <returns>1, 3, 4, 5, 6 or 0.</returns>
    public static int CodeOf(Verb verb, HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var settings = result.Error is null ? 0 : 6;

        if (verb is Verb.Status)
        {
            return result.Before.State switch
            {
                State.Unreadable => 4,
                State.Unknown => 5,
                _ => settings,
            };
        }

        return result.Action switch
        {
            Change.Failed => 1,
            Change.RefusedUnreadable => 4,
            Change.RefusedForeign => 3,
            Change.HarnessNotFound => 5,
            _ => settings,
        };
    }

    /// <summary>
    /// What a verb does about a state: the state-by-verb table, in one place. A write
    /// that needs a harness which was not found becomes <see cref="Change.HarnessNotFound"/>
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
            (_, State.Unknown) => Change.HarnessNotFound,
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

    /// <summary>One harness's part of a run.</summary>
    private sealed partial class HarnessRun(HarnessId harness, Request request, Machine machine, long started)
    {
        private const string SettingsNotSet = "settings-not-set";
        private const string ClaudeNotSet = "settings-not-set";
        private const string Overriding = "Codex took the write and reports that a layer above the user configuration overrides it";

        /// <summary>
        /// What a harness command that writes needs left before it is started, 3 s, or half
        /// of --timeout when that is less. A write cut off half way can leave the harness's
        /// own lock behind, and the next write then waits for it: measured 2026-12-15, a
        /// Claude Code add ended in the middle left it in 3 of 13 tries, and the next add
        /// took 10 to 13 s. A whole write took 0.47 to 2.4 s then. On 2026-12-21 a Claude
        /// Code write took 0.47 to 1.75 s in 90 tries and a Codex write 0.08 to 0.34 s in
        /// 45, and a conversation with app-server less than 3 s in 49 of 51 and 3.75 s and
        /// 10.36 s in the other two (docs/harnesses/codex.md).
        /// </summary>
        private static readonly TimeSpan WriteNeeds = TimeSpan.FromSeconds(3);

        private readonly List<Ran> _ran = [];
        private readonly List<string> _said = [];
        private readonly string? _harnessPath = HarnessRules.Locate(harness, request, machine);
        private readonly string _config = HarnessRules.ConfigFile(harness, machine);
        private readonly string _settings = ClaudeSettings.UserFile(machine);

        /// <summary>What is left of the run's budget.</summary>
        private TimeSpan Left => request.Timeout - machine.Clock.GetElapsedTime(started);

        /// <summary>What has to be left before harness commands that write are started, one after the other: what one needs, for each.</summary>
        private TimeSpan Needed(int commands) => TimeSpan.FromTicks(Math.Min(WriteNeeds.Ticks, request.Timeout.Ticks / 2) * commands);

        public async Task<HarnessResult> ExecuteAsync()
        {
            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var before = View(reading, unknown);

            before = Approved(Holding(before, await ReadSettingsAsync(before).ConfigureAwait(false)));

            if (request.Verb is Verb.Status)
            {
                return Result(before, Change.None, before) with
                {
                    Advice = [.. EntryAdvice(before), .. Overridden(before, ClaudeNow)],
                    Error = reading.Unreadable ?? (unknown ? HarnessRules.NotFound(harness, request, machine, forStatus: true) : Unread(before)),
                };
            }

            var change = Decide(request, before.State, Ownership.NamesCommand(reading.Entry, request));

            if ((change is Change.Added or Change.Replaced or Change.Removed) && _harnessPath is null)
            {
                change = Change.HarnessNotFound;
            }

            var manual = HarnessRules.Manual(harness, request, add: request.Verb is Verb.Register);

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
                        Change.HarnessNotFound => HarnessRules.NotFound(harness, request, machine),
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

            // The caller's own Codex entry is written again in place; every other write is the harness's own command.
            var written = harness is HarnessId.Codex && change is Change.Replaced && before.State is State.Ours or State.OursStale
                ? WriteInPlaceAsync(before, manual)
                : WriteAsync(before, change, manual);

            return await SettleAsync(await written.ConfigureAwait(false)).ConfigureAwait(false);
        }

        /// <summary>
        /// Makes a registered Codex entry's settings read as wanted: what the caller named, and
        /// the approval of its tools where the entry says nothing about it. Only the settings
        /// that differ are written, all in one conversation with <c>codex app-server</c>, and
        /// each is read back before it counts.
        /// </summary>
        private async Task<HarnessResult> SettleAsync(HarnessResult result)
        {
            if (harness is HarnessId.ClaudeCode)
            {
                return request.Verb switch
                {
                    Verb.Register => await ApproveClaudeAsync(result).ConfigureAwait(false),
                    Verb.Unregister => await ForgetClaudeAsync(result).ConfigureAwait(false),
                    _ => result,
                };
            }

            if (request.Verb is not Verb.Register || harness is not HarnessId.Codex || result.Action is not (Change.None or Change.Added or Change.Replaced))
            {
                return result;
            }

            var current = result.After.Codex ?? CodexSettings.None;
            var target = CodexSetting.All
                .Where(setting => setting.Limit is { } limit && request.Settings.ContainsKey(limit))
                .ToDictionary(setting => setting.Key, setting => new Wish(request.Settings[setting.Limit!.Value]?.ToString(CultureInfo.InvariantCulture)), StringComparer.Ordinal);
            var untold = Approve(target, result, current);
            var differing = CodexSetting.All
                .Where(setting => target.TryGetValue(setting.Key, out var wish) && (current.Error is not null || !setting.Same(current[setting], wish.Value)))
                .ToList();

            if (differing.Count is 0)
            {
                return Settled(result, result.After, updated: false, [], untold);
            }

            // What a write leaves beside settings that could not be read is not known, so a
            // dry run predicts the write and not the settings.
            if (request.DryRun)
            {
                var changes = differing.ToDictionary(setting => setting.Key, setting => target[setting.Key].Value, StringComparer.Ordinal);

                return Settled(result, Holding(result.After, current.Error is null ? current.With(changes) : current), updated: true, [], untold);
            }

            List<CodexAppServer.Edit> edits = [.. differing.SelectMany(setting => CodexAppServer.EditsFor(request.Name, setting, target[setting.Key].Value))];
            var talked = await TalkAsync(edits).ConfigureAwait(false);
            var read = await GetSettingsAsync().ConfigureAwait(false);
            var missing = CodexSetting.All
                .Where(setting => target.TryGetValue(setting.Key, out var wish) && (read.Error is not null || !setting.Same(read[setting], wish.Value)))
                .Select(setting => new Missing(setting, target[setting.Key], Reads(read, setting), Why(setting, talked, read)))
                .ToList();

            // A setting counts as updated only when it was written and reads back as asked.
            var updated = differing.Any(setting => missing.All(item => item.Setting != setting));

            return Settled(result, Holding(result.After, read), updated, missing, untold) with
            {
                Said = Redact(string.Join('\n', _said)),
            };
        }

        /// <summary>
        /// Adds how the entry's tools are approved. <c>--tool-approval approve</c>, or a word
        /// of Codex's own, is wanted over whatever the entry says.
        /// Without the option the approval is wanted where the entry says nothing: a word it
        /// has is somebody's choice, and stays. <c>--tool-approval unset</c> takes an approval
        /// away and leaves every other word for the same reason.
        /// </summary>
        /// <param name="target">The settings the caller named.</param>
        /// <param name="result">What was found and done so far.</param>
        /// <param name="current">The settings the entry has now.</param>
        /// <returns>The advice when the settings of the caller's own entry, kept or written in place, could not be read: it may hold such a word, so nothing is written over it.</returns>
        private AdviceItem? Approve(Dictionary<string, Wish> target, HarnessResult result, CodexSettings current)
        {
            var approval = CodexSetting.Approval;

            if (request.ToolApproval is { } asked and not ApprovalWords.Unset)
            {
                target[approval.Key] = new(asked);
                return null;
            }

            if (result.Before.State is State.Ours or State.OursStale && current.Error is { } unread)
            {
                var untold = request.ToolApproval is ApprovalWords.Unset
                    ? $"is {ApprovalWords.Approve}, and it took nothing away"
                    : $"is set, and it did not write its default, {ApprovalWords.Approve}";

                return new(SettingsNotSet, $"The entry's Codex settings could not be read, so RegisterAI cannot tell whether {approval.Key} {untold}. {unread}", null);
            }

            var word = current[approval];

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

        /// <summary>Why the settings that go with the caller's own entry are not known, as a sentence, or null when they are or it is not the caller's own.</summary>
        private string? Unread(EntryView entry) =>
            entry.State is not (State.Ours or State.OursStale) ? null
            : entry.Codex?.Error is { } codex ? "The entry's Codex settings could not be read. " + codex
            : harness is HarnessId.ClaudeCode && ClaudeNow().Problem is { } claude ? $"RegisterAI cannot tell how Claude Code approves this server's tools: {claude}."
            : null;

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
            harness is HarnessId.ClaudeCode && request.Verb is not Verb.Unregister && view.State is State.Ours or State.OursStale
                ? view with { ToolApproval = Elsewhere.Word(ClaudeNow()) }
                : view;

        /// <summary>Claude Code's rules outside the user's settings.json, read once in a run: RegisterAI changes none of them.</summary>
        private ClaudeElsewhere Elsewhere =>
            field ??= ClaudeElsewhere.Read(machine, _config, _settings, request.Name, () => Left > TimeSpan.Zero);

        /// <summary>The advice that names each rule outside the user's settings.json that wins over it, for the caller's own Claude Code entry.</summary>
        private List<AdviceItem> Overridden(EntryView entry, Func<ClaudeApproval> user) =>
            harness is HarnessId.ClaudeCode && entry.State is State.Ours or State.OursStale && Elsewhere.Advice(user()) is { } text
                ? [new("approval-overridden", text, null)]
                : [];

        /// <summary>How the user's settings.json approves the caller's server's tools now.</summary>
        private ClaudeApproval ClaudeNow() =>
            ClaudeSettings.View(_settings, ClaudeSettings.Load(_settings), request.Name);

        /// <summary>
        /// Makes Claude Code approve the tools of the caller's own server as asked: the rule
        /// <c>mcp__&lt;name&gt;__*</c> in the user's settings.json, added where the files say
        /// nothing about the server, over a word of its own with <c>--tool-approval approve</c>,
        /// and taken out with <c>unset</c>. The file is edited and read back before it
        /// counts. A running session picks the rule up on its next turn, so a kept entry whose
        /// rule was written is updated and needs no restart.
        /// </summary>
        private async Task<HarnessResult> ApproveClaudeAsync(HarnessResult result)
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
                ApprovalWords.Unset => read.Word is ApprovalWords.None || (failed is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny),
                _ => read.Word is not (null or ApprovalWords.None),
            };
            var told = another is not null && !quiet
                ? request.ToolApproval is ApprovalWords.Unset
                    ? $"RegisterAI took no rule out of '{_settings}': {another}, so a rule of that form may be that server's. A server whose name holds '__' or ends in '_' gets no rule from RegisterAI."
                    : $"RegisterAI wrote no approval of this server's tools into '{_settings}': {another}, and would approve them too. A server whose name holds '__' or ends in '_' gets no rule; with a name without them it gets one."
                : taken ? null : ClaudeNotTaken(read, failed, written && !request.DryRun);

            // A rule of a person that wins over the one written is their choice, and no error.
            var chosen = another is null && failed is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny;
            var advice = new List<AdviceItem>(result.Advice);

            if (told is not null)
            {
                advice.Add(new(ClaudeNotSet, told, null));
            }

            advice.AddRange(Overridden(result.After, () => read));

            // What was written counts, also beside a rule that wins over it: the advice says so.
            return result with
            {
                Action = result.Action is Change.None && written ? Change.Updated : result.Action,
                After = result.After with { ToolApproval = Elsewhere.Word(read) },
                Advice = advice,
                Error = taken || chosen ? null : told,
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
        /// harness command that writes needs, because a write cut off half way leaves Claude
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
        /// in another form is not register's, and stays. The file is read again before the rule
        /// counts as gone.
        /// </summary>
        private async Task<HarnessResult> ForgetClaudeAsync(HarnessResult result)
        {
            if (result.Action is not Change.Removed && !(result.Action is Change.None && result.Before.State is State.Absent))
            {
                return result;
            }

            // RegisterAI writes no rule for a name Claude Code reads as another server's as
            // well, and a rule of that form may be that server's: it stays.
            if (ClaudeSettings.ReadAsAnother(request.Name) is not null)
            {
                return result;
            }

            var used = Entries.ClaudeHoldsAnywhere(_config, request.Name);
            var rule = ClaudeSettings.Rule(request.Name);
            string? told = null;

            if (used is null)
            {
                told = $"'{_config}' could not be read, so RegisterAI cannot tell whether another entry named '{request.Name}' still uses the approval {rule}, and left it in '{_settings}'.";
            }
            else if (used is false || request.DryRun)
            {
                // In a dry run the entry is still there, and counts as one that uses the rule.
                var plan = ClaudeSettings.Unregister(_settings, request.Name);
                var wrote = request.DryRun ? default : await WriteSettingsAsync(_settings, plan, afterRemove: result.Action is Change.Removed).ConfigureAwait(false);
                var left = Predicted(plan, ClaudeSettings.Load(_settings));

                if ((left.Failed ?? (left.Written && !request.DryRun ? wrote.Problem ?? "it is there again" : null)) is { } problem)
                {
                    told = $"The approval {rule} could not be taken out of '{_settings}': {problem}. Claude Code runs the tools of a server named '{request.Name}' without asking until it goes.";
                }
            }

            return told is null ? result : result with { Advice = [.. result.Advice, new(ClaudeNotSet, told, null)], Error = told };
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
        /// from them, and the advice and the error about any that did not take or could not be
        /// told: a setting a layer above the user configuration overrides is no error. A kept
        /// entry becomes <see cref="Change.Updated"/> only when a setting was written and
        /// reads back.
        /// </summary>
        private HarnessResult Settled(HarnessResult result, EntryView after, bool updated, List<Missing> missing, AdviceItem? untold)
        {
            var action = result.Action is Change.None && updated ? Change.Updated : result.Action;
            var advice = action is Change.Updated && result.Action is Change.None ? ChangeAdvice(action, after) : [.. result.Advice];

            var failing = missing.Where(item => item.Why is not Overriding).ToList();
            var errors = new List<string>();

            if (missing.Count > 0)
            {
                advice.Add(NotSet(missing));
            }

            if (failing.Count > 0)
            {
                errors.Add(NotSet(failing).Text);
            }

            if (untold is not null)
            {
                advice.Add(untold);
                errors.Add(untold.Text);
            }

            return result with { Action = action, After = after, Advice = advice, Error = errors.Count > 0 ? string.Join(' ', errors) : Unread(after) };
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
                ? Overriding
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
        /// is left of the budget, and only with what a write needs left. It runs in the user's
        /// Codex home, started in the profile folder as every other Codex call is. With
        /// <paramref name="entry"/> it writes the entry again in place instead.
        /// </summary>
        private async Task<Talked> TalkAsync(List<CodexAppServer.Edit> edits, CodexAppServer.Entry? entry = null)
        {
            var talk = new CodexAppServer(edits, entry);
            var remaining = Left;
            var needed = Needed(1);
            RunOutcome outcome;

            if (remaining < needed)
            {
                outcome = RunOutcome.NotStarted(TooLate(entry is null ? "writing the settings" : "writing the entry again", needed, remaining));
            }
            else
            {
                try
                {
                    outcome = await machine.Converser.ConverseAsync(
                        _harnessPath!,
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

            _ran.Add(new Ran([_harnessPath!, .. CodexAppServer.Arguments], outcome.ExitCode, outcome.TimedOut));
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
            harness is HarnessId.Codex && request.Verb is not Verb.Unregister && view.State is State.Ours or State.OursStale
                ? await GetSettingsAsync().ConfigureAwait(false)
                : null;

        private async Task<CodexSettings> GetSettingsAsync()
        {
            var got = await RunAsync(HarnessRules.SettingsArguments(request.Name), write: false).ConfigureAwait(false);

            return got.Answered
                ? CodexSettings.FromGet(got.Printed, request.Name)
                : CodexSettings.Unread($"'codex mcp get {request.Name}' {got.Ending}{(got.Output.Length > 0 ? ", saying: " + Clip(Redact(got.Output)) : string.Empty)}.");
        }

        private string Spent() =>
            string.Create(CultureInfo.InvariantCulture, $"the run's --timeout of {request.Timeout.TotalSeconds} s was spent before it started");

        /// <summary>Why a write was not started, with what was left rounded down, so that it never reads as enough.</summary>
        private string TooLate(string what, TimeSpan needed, TimeSpan left) =>
            string.Create(CultureInfo.InvariantCulture, $"{what} needs {needed.TotalSeconds:0.#} s, and {Math.Floor(Math.Max(left.TotalSeconds, 0) * 10) / 10:0.#} s of the run's --timeout of {request.Timeout.TotalSeconds} s was left");

        /// <summary>
        /// A write that was not started because too little of the run's time was left: the
        /// entry is as it was. Its settings, and with them how its tools are approved, are not
        /// known, as after a write that was started and failed.
        /// </summary>
        private HarnessResult NotStarted(EntryView before, IReadOnlyList<string> argv, string manual, string what, TimeSpan needed)
        {
            _ran.Add(new Ran(argv, null, false));

            return Result(before, Change.Failed, Holding(before, null)) with
            {
                Manual = manual,
                Error = $"{harness.Info().Executable} was not started: {TooLate(what, needed, Left)}. Nothing was changed. Run it again with a larger --timeout.",
            };
        }

        private async Task<HarnessResult> WriteAsync(EntryView before, Change change, string manual)
        {
            // A rewrite is two commands, started only with what one needs left for each. Once
            // the old entry is gone the new one is written with whatever is left, because
            // without it there is no entry at all.
            var needed = Needed(change is Change.Replaced ? 2 : 1);

            if (Left < needed)
            {
                var what = change switch
                {
                    Change.Added => "writing the entry",
                    Change.Removed => "removing the entry",
                    _ => "removing the entry and writing it again",
                };

                return NotStarted(before, Argv(change is Change.Added ? HarnessRules.AddArguments(harness, request) : HarnessRules.RemoveArguments(harness, request.Name)), manual, what, needed);
            }

            var remove = change is Change.Added ? null : await RunAsync(HarnessRules.RemoveArguments(harness, request.Name), write: true).ConfigureAwait(false);
            var add = change is Change.Removed ? null : await RunAsync(HarnessRules.AddArguments(harness, request), write: true).ConfigureAwait(false);
            var (reading, unknown) = await ReadAsync().ConfigureAwait(false);
            var after = View(reading, unknown);
            var error = Confirm(remove, add, reading, after);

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
        /// <param name="remove">How the remove went, or null for a new entry.</param>
        /// <param name="add">How the add went, or null where there was only an entry to remove.</param>
        /// <param name="reading">What was read back.</param>
        /// <param name="after">The same, as the result reports it.</param>
        private string? Confirm(RunOutcome? remove, RunOutcome? add, Reading reading, EntryView after)
        {
            var executable = harness.Info().Executable;

            if ((add ?? remove) is { Succeeded: false } failed)
            {
                var gone = add is not null && remove is { Succeeded: true } && reading.Entry is null
                    ? " The old entry was removed before that, and no new one reads back; the line in 'manual' adds it."
                    : string.Empty;

                return $"{executable} {failed.Ending} while {(add is null ? "removing" : "writing")} the entry. What it printed is in 'said'.{gone}";
            }

            var unlike = add is not null || reading.Unreadable is not null ? Unlike(reading)
                : after.State is State.Absent ? null
                : $"the entry still reads as {after.State.Word()}{(after.Command is { } left ? " naming '" + left + "'" : string.Empty)}";

            return unlike is null ? null : $"{executable} exited 0, but {unlike}.";
        }

        private async Task<(Reading Reading, bool Unknown)> ReadAsync()
        {
            if (harness is HarnessId.ClaudeCode)
            {
                return (Entries.FromClaudeFile(_config, request.Name), false);
            }

            if (_harnessPath is null)
            {
                return (Reading.Nothing, true);
            }

            var listed = await RunAsync(HarnessRules.ListArguments(), write: false).ConfigureAwait(false);

            return listed.Answered
                ? (Entries.FromCodexList(listed.Printed, request.Name), false)
                : (new Reading(null, $"'codex mcp list --json' {listed.Ending}{(listed.Output.Length > 0 ? ", saying: " + Clip(Redact(listed.Output)) : string.Empty)}, so what Codex has registered is not known."), false);
        }

        /// <summary>The harness and its arguments as a result shows them: the value after each --env by its name alone.</summary>
        private List<string> Argv(List<string> arguments)
        {
            var argv = new List<string> { _harnessPath! };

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
                        _harnessPath!,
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
            var resolved = Ownership.Resolve(entry?.Command, harness, machine);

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
        /// which is written again in place, keeps its settings and stays switched off where it
        /// was.
        /// </summary>
        private EntryView Wanted(EntryView before)
        {
            var kept = before.State is State.Ours or State.OursStale;
            var wanted = new Entry(request.Command, request.Arguments, [.. request.Environment.Select(pair => pair.Key)], IsStdio: true);
            var resolved = Ownership.Resolve(request.Command, harness, machine);

            return Holding(
                new EntryView(
                    Ownership.Classify(wanted, request, resolved),
                    wanted.Command,
                    wanted.Arguments,
                    wanted.EnvironmentNames,
                    resolved)
                {
                    Enabled = harness is HarnessId.Codex ? !kept || before.Enabled is not false : null,
                    DisabledReason = kept ? before.DisabledReason : null,
                },
                harness is not HarnessId.Codex ? null : kept ? before.Codex : CodexSettings.None);
        }

        private static EntryView Empty(State state) => new(state, null, [], [], null);

        private HarnessResult Result(EntryView before, Change change, EntryView after) => new()
        {
            Harness = harness,
            HarnessPath = _harnessPath,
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

            if (harness is HarnessId.ClaudeCode)
            {
                advice.Add(new("restart-session", "Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.", null));
            }
            else
            {
                advice.Add(new("restart-session", "Codex does not pick up this change in a thread that is already open. Start a new thread to use it.", null));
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

            if (harness is HarnessId.Codex && entry.Command is { } command && Ownership.IsBareName(command) && entry.ResolvesTo is not null)
            {
                advice.Add(new("restart-for-path", $"'{command}' is found on PATH at '{entry.ResolvesTo}'. A Codex started before that folder was on PATH does not find it until Codex is restarted.", null));
            }

            return advice;
        }

        /// <summary>Removes every value given with --env from a harness's words, also where a message quotes it escaped, and what the message repeats of a file it cannot read. Values shorter than three characters are left, because they would match too much.</summary>
        private string Redact(string text) =>
            Redaction.Apply(text, request.Environment.Select(pair => pair.Value));

        private static string Clip(string text) => text.Length <= 300 ? text : text[..300] + " (cut)";

        /// <summary>What a setting has to read.</summary>
        /// <param name="Value">The value, or null for not set.</param>
        /// <param name="ByDefault">Whether RegisterAI wants it on its own, and the call did not name it.</param>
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
