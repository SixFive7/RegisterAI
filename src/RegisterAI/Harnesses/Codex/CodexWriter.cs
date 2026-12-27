// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses.Codex;

/// <summary>What Codex's app-server writes in one call: the settings, or the caller's own entry again.</summary>
internal sealed class CodexWriter(CodexHarness harness, HarnessRun run)
{
    private const string Overriding = "Codex reports that a setting above the user's own, such as an organisation's, wins";

    private Request Request => run.Request;

    /// <summary>
    /// Writes the entry again in place. It never falls back on remove and add, which would lose the entry's other
    /// settings. When the answer is lost, the entry read back shows a write only if it was different before.
    /// </summary>
    public async Task<HarnessResult> RewriteAsync(EntryView before)
    {
        const string What = "writing the entry again";

        if (run.TooLate(What) is { } late)
        {
            return run.NotStarted(before, CodexAppServer.Arguments, late);
        }

        var talked = await TalkAsync(What, [], Request);
        var reading = await harness.ReadAsync(run);
        var after = run.View(reading);
        var unlike = Engine.Unlike(reading, Request);
        var took = talked.Talk.Batch is { Error: null };

        if (unlike is null && (took || Engine.Unlike(new Reading(before.Entry, null), Request) is not null))
        {
            return run.Result(before, Change.Replaced, after);
        }

        var what = took
            ? $"Codex's app-server took the entry's command, arguments and variables in place, but {unlike}."
            : NotTaken(talked, reading, reading.Entry is { } found && before.Entry is { } old && found.Reads(old.Command, old.Arguments, old.EnvironmentNames));
        var again = talked.Outcome.TimedOut ? "Try again." : "Try again, after an update of Codex if it keeps failing.";

        return run.Result(before, Change.Failed, after) with
        {
            Error = $"{what} {again}",
        };
    }

    /// <summary>Writes the settings that differ from what was asked, and reads all of them back.</summary>
    public async Task<HarnessResult> ApplySettingsAsync(HarnessResult result)
    {
        var current = result.After.Held.Settings is null ? CodexSettings.None : result.After.Held;
        var target = CodexSetting.All
            .Where(setting => setting.Limit is { } limit && Request.Settings.ContainsKey(limit))
            .ToDictionary(setting => setting.Key, setting => Request.Settings[setting.Limit!.Value]?.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
        var untold = Approve(target, result, current);
        var differing = CodexSetting.All
            .Where(setting => target.TryGetValue(setting.Key, out var wanted) && (current.Problem is not null || setting.In(current) != wanted))
            .ToList();

        if (differing.Count is 0)
        {
            return Settled(result, current, updated: false, [], untold);
        }

        // A dry run says what it would write, also when the present settings are not known.
        if (Request.DryRun)
        {
            var predicted = current.Problem is null ? CodexSettings.Of(setting => target.TryGetValue(setting.Key, out var wanted) ? wanted : setting.In(current)) : current;

            return Settled(result, predicted, updated: true, [], untold);
        }

        List<CodexAppServer.Edit> edits = [.. differing.SelectMany(setting => CodexAppServer.EditsFor(Request.Name, setting, target[setting.Key]))];
        var talked = await TalkAsync("writing the settings", edits);
        var read = await CodexSettings.ReadAsync(run);
        var missing = CodexSetting.All
            .Where(setting => target.TryGetValue(setting.Key, out var wanted) && (read.Problem is not null || setting.In(read) != wanted))
            .Select(setting => new Missing(setting, target[setting.Key], read.Problem is not null ? "not known" : setting.In(read) ?? "not set", Why(setting, talked, read)))
            .ToList();

        // An update is a change that was read back.
        var updated = differing.Any(setting => missing.All(item => item.Setting != setting));

        return Settled(result, read, updated, missing, untold);
    }

    /// <summary>
    /// Puts the approval to write into target, or nothing where it stays as it is. Without the option an approval
    /// is written only where none is set. Returns an advice when the present one is not known.
    /// </summary>
    private AdviceItem? Approve(Dictionary<string, string?> target, HarnessResult result, Held current)
    {
        var approval = CodexSetting.Approval;

        if (Request.ToolApproval is { } asked and not ApprovalWords.Unset)
        {
            target[approval.Key] = asked;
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
                target[approval.Key] = null;
            }
        }
        else if (word is null)
        {
            target[approval.Key] = ApprovalWords.Approve;
        }

        return null;
    }

    /// <summary>The result with its settings. One that a setting above the user's overrides is an advice, any other that is not there an error.</summary>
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

    private string NotTaken(Talked talked, Reading reading, bool asBefore)
    {
        var untold = talked.Talk is { BatchSent: true, Batch: null };
        var why = talked.Talk.Batch?.Error is { } refusal ? "Codex refused the write: " + refusal : Stopped(talked);
        var stands = reading switch
        {
            { Unreadable: not null } when !untold => "Nothing was written",
            { Unreadable: { } unread } => "The entry could not be read afterwards, so whether it was written is not known. " + unread.TrimEnd('.'),
            { Entry: null } => $"There is no entry named '{Request.Name}' now",
            _ when !asBefore => "The entry is now neither as it was nor as it should be",
            _ => "The entry is as it was",
        };

        return $"Codex's app-server {(untold ? "stopped before it said whether it took" : "did not take")} the entry's command, arguments and variables in place: {why.TrimEnd('.')}. {stands}.";
    }

    private string Why(CodexSetting setting, Talked talked, Held read)
    {
        var answers = talked.Talk.Answers.Where(answer => answer.Edit.Setting == setting).ToList();

        if (answers.Select(answer => answer.Reply.Error).FirstOrDefault(error => error is not null) is { } refusal)
        {
            return "Codex refused the write: " + refusal;
        }

        if (!answers.Any(answer => answer.Edit.KeyPath.EndsWith("." + setting.Key, StringComparison.Ordinal)))
        {
            return Stopped(talked);
        }

        if (read.Settings?.Error is { } unread)
        {
            return "it could not be read afterwards: " + unread;
        }

        return answers.Any(answer => answer.Reply.Status is "okOverridden")
            ? Overriding
            : "Codex took the write and does not show it afterwards, as a Codex does that does not know the setting";
    }

    private string Stopped(Talked talked)
    {
        var (talk, outcome) = talked;

        if (outcome.Failure is { } failure)
        {
            return "'codex app-server' could not be started: " + failure;
        }

        if (outcome.NotUtf8)
        {
            return "'codex app-server' printed output that is not UTF-8" + run.Saying(outcome.Output);
        }

        return outcome.TimedOut
            ? $"'codex app-server' did not answer in time and was stopped{(talk.Failure is { } how ? " (" + how + ")" : string.Empty)}{run.Saying(outcome.Output)}"
            : $"'codex app-server' exited {outcome.ExitCode}{(talk.Failure is { } why ? ", and " + why : string.Empty)}{run.Saying(outcome.Output)}";
    }

    private static AdviceItem NotSet(List<Missing> missing)
    {
        var items = missing.Select(item => $"{item.Setting.Key} should be {item.Wanted ?? "not set"} and is {item.Reads}: {item.Why.TrimEnd('.')}");

        return new(
            Vocabulary.SettingsNotSet,
            $"{(missing[0].Reads is "not known" ? "RegisterAI could not confirm" : "Codex did not take")} {(missing.Count is 1 ? "this setting" : "these settings")} for the entry: {string.Join("; ", items)}. The server itself is registered.");
    }

    private async Task<Talked> TalkAsync(string what, List<CodexAppServer.Edit> edits, Request? entry = null)
    {
        var talk = new CodexAppServer(run.Redact, edits, entry);
        var outcome = await run.ConverseAsync(CodexAppServer.Arguments, what, talk.TalkAsync);

        run.Say(outcome.Output.Length > 0 ? talk.Transcript.Append(outcome.Output) : talk.Transcript);

        return new Talked(talk, outcome);
    }

    private sealed record Missing(CodexSetting Setting, string? Wanted, string Reads, string Why);

    private sealed record Talked(CodexAppServer Talk, RunOutcome Outcome);
}
