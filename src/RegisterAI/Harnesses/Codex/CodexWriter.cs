// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses.Codex;

/// <summary>What RegisterAI has <c>codex app-server</c> write in one run: the settings of an entry, and the caller's own entry again in place.</summary>
/// <param name="harness">The harness, for its read.</param>
/// <param name="run">The run.</param>
/// <remarks>A Codex too old for a key, or one whose app-server cannot write it, still gets its entry.</remarks>
internal sealed class CodexWriter(CodexHarness harness, HarnessRun run)
{
    private const string Overriding = "Codex took the write and reports that a layer above the user configuration overrides it";

    private Request Request => run.Request;

    /// <summary>
    /// Writes the caller's own entry again in place: its command, arguments and variables in
    /// one <c>config/batchWrite</c>, which leaves every other key of its table and the file's
    /// comments as they were. The entry is then read back, and the write counts when it reads
    /// as asked and Codex said it took the write, or stopped before it said so and the entry
    /// no longer reads as before. Otherwise the run fails: removing the entry and adding it
    /// again would drop every other key of its table.
    /// </summary>
    /// <param name="before">The entry as it was found.</param>
    /// <returns>What was done.</returns>
    public async Task<HarnessResult> RewriteAsync(EntryView before)
    {
        ArgumentNullException.ThrowIfNull(before);

        const string What = "writing the entry again";

        if (run.TooLate(What) is { } late)
        {
            return run.NotStarted(before, CodexAppServer.Arguments, late);
        }

        var talked = await TalkAsync(What, [], new CodexAppServer.Entry(Request.Name, Request.Command!, Request.Arguments, Request.Environment)).ConfigureAwait(false);
        var reading = await harness.ReadAsync(run).ConfigureAwait(false);
        var after = run.View(reading);
        var unlike = Engine.Unlike(reading, Request);
        var asBefore = reading.Entry is { } found && before.Entry is { } old && found.Reads(old.Command, old.Arguments, old.EnvironmentNames);
        var took = talked.Talk.Batch is { Written: true };

        if (unlike is null && (took || !asBefore))
        {
            return run.Result(before, Change.Replaced, after);
        }

        var what = took
            ? $"Codex's app-server took the entry's command, arguments and variables in place, but {unlike}."
            : NotTaken(talked, reading, asBefore, asAsked: unlike is null);
        var again = talked.Outcome.TimedOut ? "Run it again with a larger --timeout." : "Run it again, after an update of Codex if it keeps failing.";

        return run.Result(before, Change.Failed, after) with
        {
            Error = run.Redact($"{what} {again} To write the entry afresh, run unregister and then register; every other key of its table is then gone."),
        };
    }

    /// <summary>
    /// Makes a registered entry's settings read as wanted: what the caller named, and the
    /// approval of its tools where the entry says nothing about it. Only the settings that
    /// differ are written, all in one conversation, and each is read back before it counts.
    /// </summary>
    /// <param name="result">What was done so far.</param>
    /// <returns>The result.</returns>
    public async Task<HarnessResult> SettleAsync(HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var current = result.After.Held.Settings is null ? CodexSettings.None : result.After.Held;
        var target = CodexSetting.All
            .Where(setting => setting.Limit is { } limit && Request.Settings.ContainsKey(limit))
            .ToDictionary(setting => setting.Key, setting => new Wish(Request.Settings[setting.Limit!.Value]?.ToString(CultureInfo.InvariantCulture)), StringComparer.Ordinal);
        var untold = Approve(target, result, current);
        var differing = CodexSetting.All
            .Where(setting => target.TryGetValue(setting.Key, out var wish) && (current.Problem is not null || setting.In(current) != wish.Value))
            .ToList();

        if (differing.Count is 0)
        {
            return Settled(result, current, updated: false, [], untold);
        }

        // What a write leaves beside settings that could not be read is not known, so a
        // dry run predicts the write and not the settings.
        if (Request.DryRun)
        {
            var predicted = current.Problem is null ? CodexSettings.Of(setting => target.TryGetValue(setting.Key, out var wish) ? wish.Value : setting.In(current)) : current;

            return Settled(result, predicted, updated: true, [], untold);
        }

        List<CodexAppServer.Edit> edits = [.. differing.SelectMany(setting => CodexAppServer.EditsFor(Request.Name, setting, target[setting.Key].Value))];
        var talked = await TalkAsync("writing the settings", edits).ConfigureAwait(false);
        var read = await CodexSettings.ReadAsync(run).ConfigureAwait(false);
        var missing = CodexSetting.All
            .Where(setting => target.TryGetValue(setting.Key, out var wish) && (read.Problem is not null || setting.In(read) != wish.Value))
            .Select(setting => new Missing(setting, target[setting.Key], read.Problem is not null ? "not known" : setting.In(read) ?? "not set", Why(setting, talked, read)))
            .ToList();

        // A setting counts as updated only when it was written and reads back as asked.
        var updated = differing.Any(setting => missing.All(item => item.Setting != setting));

        return Settled(result, read, updated, missing, untold);
    }

    /// <summary>
    /// Adds how the entry's tools are approved. <c>--tool-approval approve</c>, or a word of
    /// Codex's own, is wanted over whatever the entry says. Without the option the approval is
    /// wanted where the entry says nothing: a word it has is somebody's choice, and stays.
    /// <c>--tool-approval unset</c> takes an approval away and leaves every other word for the
    /// same reason.
    /// </summary>
    /// <param name="target">The settings the caller named.</param>
    /// <param name="result">What was found and done so far.</param>
    /// <param name="current">The settings the entry has now.</param>
    /// <returns>The advice when the settings of the caller's own entry, kept or written in place, could not be read: it may hold such a word, so nothing is written over it.</returns>
    private AdviceItem? Approve(Dictionary<string, Wish> target, HarnessResult result, Held current)
    {
        var approval = CodexSetting.Approval;

        if (Request.ToolApproval is { } asked and not ApprovalWords.Unset)
        {
            target[approval.Key] = new(asked);
            return null;
        }

        if (result.Before.IsOwn && current.Settings?.Error is { } unread)
        {
            var untold = Request.ToolApproval is ApprovalWords.Unset
                ? $"is {ApprovalWords.Approve}, and it took nothing away"
                : $"is set, and it did not write its default, {ApprovalWords.Approve}";

            return new(Vocabulary.SettingsNotSet, $"The entry's Codex settings could not be read, so RegisterAI cannot tell whether {approval.Key} {untold}. {unread}");
        }

        var word = approval.In(current);

        if (Request.ToolApproval is ApprovalWords.Unset)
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

    /// <summary>
    /// The result with its entry's settings as they now read, the action that follows from
    /// them, and the advice and the error about any that did not take or could not be told: a
    /// setting a layer above the user configuration overrides is no error. A kept entry becomes
    /// <see cref="Change.Updated"/> only when a setting was written and reads back.
    /// </summary>
    private HarnessResult Settled(HarnessResult result, Held held, bool updated, List<Missing> missing, AdviceItem? untold)
    {
        var renewed = result.Action is Change.None && updated;
        var failing = missing.Where(item => item.Why is not Overriding).ToList();
        string[] errors = [.. failing.Count > 0 ? [NotSet(failing).Text] : Array.Empty<string>(), .. untold is null ? [] : new[] { untold.Text }];

        return result with
        {
            Action = renewed ? Change.Updated : result.Action,
            After = result.After with { Held = held },
            Said = run.Said,
            Advice =
            [
                .. renewed ? [new("restart-session", harness.Info.AfterChange)] : Array.Empty<AdviceItem>(),
                .. result.Advice,
                .. missing.Count > 0 ? [NotSet(missing)] : Array.Empty<AdviceItem>(),
                .. untold is null ? [] : new[] { untold },
            ],
            Error = errors.Length > 0 ? string.Join(' ', errors) : held.Problem,
        };
    }

    /// <summary>Why a write in place was not taken, in Codex's own words, and how the entry stands now.</summary>
    /// <param name="talked">The conversation.</param>
    /// <param name="reading">The entry as it reads back.</param>
    /// <param name="asBefore">Whether it reads as it did before the write.</param>
    /// <param name="asAsked">Whether it reads as asked, which it can do both ways when only a variable's value is new.</param>
    private string NotTaken(Talked talked, Reading reading, bool asBefore, bool asAsked)
    {
        var untold = talked.Talk is { BatchSent: true, Batch: null };
        var why = talked.Talk.Batch?.Refusal is { } refusal ? "Codex refused the write: " + refusal : Stopped(talked);
        var stands = reading switch
        {
            { Unreadable: not null } when !untold => "Nothing was written",
            { Unreadable: { } unread } => "The entry could not be read back, so whether it was written is not known: " + OneLine(unread),
            { Entry: null } => $"No entry named '{Request.Name}' reads back",
            _ when !asBefore => "The entry reads back neither as it was nor as asked",
            _ when untold && asAsked => "The entry reads back the same either way, because RegisterAI compares a variable by its name alone, so whether it was written is not known",
            _ => "The entry is as it was",
        };

        return $"Codex's app-server {(untold ? "stopped before it said whether it took" : "did not take")} the entry's command, arguments and variables in place: {OneLine(why)}. {stands}.";
    }

    /// <summary>Why one setting does not read as it was written.</summary>
    private string Why(CodexSetting setting, Talked talked, Held read)
    {
        var answers = talked.Talk.Answers.Where(answer => answer.Edit.Setting == setting).ToList();

        if (answers.FirstOrDefault(answer => !answer.Written) is { } refused)
        {
            return "Codex refused the write: " + refused.Refusal;
        }

        if (!answers.Any(answer => answer.Edit.KeyPath.EndsWith("." + setting.Key, StringComparison.Ordinal)))
        {
            return Stopped(talked);
        }

        if (read.Settings?.Error is { } unread)
        {
            return "it could not be read back: " + unread;
        }

        return answers.Any(answer => answer.Status is "okOverridden")
            ? Overriding
            : "Codex took the write, and 'codex mcp get' does not show it back, which is how a Codex that does not know the key answers";
    }

    /// <summary>How a conversation ended before it answered a write.</summary>
    private string Stopped(Talked talked)
    {
        var (talk, outcome) = talked;

        if (outcome.Failure is { } failure)
        {
            return "'codex app-server' could not be started: " + failure;
        }

        // The talk stops at the first line of its output that is not UTF-8, so this is
        // why nothing after it was answered.
        if (outcome.NotUtf8)
        {
            return "'codex app-server' printed output that is not UTF-8" + run.Saying(outcome);
        }

        return outcome.TimedOut
            ? $"'codex app-server' did not answer in time and was stopped{(talk.Failure is { } how ? " (" + how + ")" : string.Empty)}{run.Saying(outcome)}"
            : $"'codex app-server' exited {outcome.ExitCode}{(talk.Failure is { } why ? ", and " + why : string.Empty)}{run.Saying(outcome)}";
    }

    private static AdviceItem NotSet(List<Missing> missing)
    {
        var items = missing.Select(item => $"{item.Setting.Key} {(item.Wanted.ByDefault ? "by default" : "asked")} {item.Wanted.Value ?? "not set"}, reads {item.Reads}: {item.Why.TrimEnd('.')}");

        return new(
            Vocabulary.SettingsNotSet,
            $"{(missing[0].Reads is "not known" ? "RegisterAI could not confirm" : "Codex did not take")} {(missing.Count is 1 ? "this setting" : "these settings")} for the entry, which is registered as it reads: {string.Join("; ", items)}.");
    }

    /// <summary>One conversation with <c>codex app-server</c>, in the user's Codex home: it writes the settings, or with an entry that entry again.</summary>
    private async Task<Talked> TalkAsync(string what, List<CodexAppServer.Edit> edits, CodexAppServer.Entry? entry = null)
    {
        var talk = new CodexAppServer(run.Redact, edits, entry);
        var outcome = await run.ConverseAsync(CodexAppServer.Arguments, what, talk.TalkAsync).ConfigureAwait(false);

        run.Say(outcome.Output.Length > 0 ? talk.Transcript.Append(outcome.Output) : talk.Transcript);

        return new Talked(talk, outcome);
    }

    /// <summary>Words on one line, without a full stop at the end.</summary>
    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).TrimEnd('.');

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
