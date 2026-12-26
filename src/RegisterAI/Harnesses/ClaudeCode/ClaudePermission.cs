// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>
/// The approval of the tools of the caller's own server in one run: the rule
/// <c>mcp__&lt;name&gt;__*</c> in the user's settings.json, read, written and taken out
/// (<see cref="ClaudeSettings"/>), beside the rules elsewhere that win over it
/// (<see cref="ClaudeElsewhere"/>).
/// </summary>
/// <param name="run">The run.</param>
/// <param name="settings">The user's settings.json.</param>
internal sealed class ClaudePermission(HarnessRun run, string settings)
{
    private string Name => run.Request.Name;

    /// <summary>The rules outside the user's settings.json, read once in a run: RegisterAI changes none of them.</summary>
    private ClaudeElsewhere Elsewhere =>
        run.Once(() => ClaudeElsewhere.Read(run.Machine, run.Config, settings, Name, () => run.Left > TimeSpan.Zero));

    /// <summary>How the server's tools are approved, by the user's settings and an organisation's together.</summary>
    /// <returns>The word, with what wins over the user's own and why it is not known.</returns>
    public Held Held()
    {
        var user = Now();

        return new(Elsewhere.Word(user))
        {
            Advice = Overridden(user),
            Problem = user.Problem is { } unread ? $"RegisterAI cannot tell how Claude Code approves this server's tools: {unread}." : null,
        };
    }

    /// <summary>
    /// Makes Claude Code approve the server's tools as asked: the rule is added where the files
    /// say nothing about the server, over a word of its own with <c>--tool-approval approve</c>,
    /// and taken out with <c>unset</c>. The file is edited and read back before it counts. A
    /// running session picks the rule up on its next turn, so a kept entry whose rule was
    /// written is updated and needs no restart.
    /// </summary>
    /// <param name="result">What was done so far.</param>
    /// <returns>The result.</returns>
    public async Task<HarnessResult> ApproveAsync(HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Without the option, a word the files have, the server's or its tools', stays.
        var option = run.Request.ToolApproval;
        var quiet = option is null && Now().Word is not ApprovalWords.None;

        // A rule Claude Code reads as another server's as well is neither written nor taken out.
        var another = ClaudeSettings.ReadAsAnother(Name);
        var rule = quiet || another is not null ? null : ClaudeSettings.Register(option, settings, Name);
        ClaudeApproval read;
        bool written;
        string? failed;

        if (run.Request.DryRun)
        {
            var user = Predicted(rule, ClaudeSettings.Load(settings));

            read = ClaudeSettings.View(settings, user.After, Name);
            written = user.Written;
            failed = user.Failed;
        }
        else
        {
            var user = rule is null ? new Wrote(false, null) : await WriteAsync(rule).ConfigureAwait(false);

            read = Now();
            written = user.Written;
            failed = user.Problem;
        }

        var taken = option switch
        {
            ApprovalWords.Approve => read.Word is ApprovalWords.Approve,
            ApprovalWords.Unset => read.Word is ApprovalWords.None || (failed is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny),
            _ => read.Word is not (null or ApprovalWords.None),
        };
        var told = another is not null && !quiet
            ? option is ApprovalWords.Unset
                ? $"RegisterAI took no rule out of '{settings}': {another}, so a rule of that form may be that server's. A server whose name holds '__' or ends in '_' gets no rule from RegisterAI."
                : $"RegisterAI wrote no approval of this server's tools into '{settings}': {another}, and would approve them too. A server whose name holds '__' or ends in '_' gets no rule; with a name without them it gets one."
            : taken ? null : NotTaken(read, failed, written && !run.Request.DryRun);

        // A rule of a person that wins over the one written is their choice, and no error.
        var chosen = another is null && failed is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny;

        // What was written counts, also beside a rule that wins over it: the advice says so.
        return result with
        {
            Action = result.Action is Change.None && written ? Change.Updated : result.Action,
            After = result.After with { Held = new(Elsewhere.Word(read)) },
            Advice = [.. result.Advice, .. told is null ? [] : new AdviceItem[] { new(Vocabulary.SettingsNotSet, told) }, .. Overridden(read)],
            Error = taken || chosen ? null : told,
        };
    }

    /// <summary>
    /// Takes out what register wrote once the entry is gone, so that no later server of that
    /// name is approved in advance. The rule stays while Claude Code's user file still holds
    /// an entry of that name, at user scope or at local scope in a project, because that entry
    /// uses it; a project's .mcp.json elsewhere cannot be seen from here. A rule a person wrote
    /// in another form is not register's, and stays. The file is read again before the rule
    /// counts as gone.
    /// </summary>
    /// <param name="result">What was done so far.</param>
    /// <returns>The result.</returns>
    public async Task<HarnessResult> ForgetAsync(HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // RegisterAI writes no rule for a name Claude Code reads as another server's as
        // well, and a rule of that form may be that server's: it stays.
        if (ClaudeSettings.ReadAsAnother(Name) is not null)
        {
            return result;
        }

        var dryRun = run.Request.DryRun;
        var used = ClaudeElsewhere.HoldsAnywhere(run.Config, Name);
        var rule = ClaudeSettings.Rule(Name);
        string? told = null;

        if (used is null)
        {
            told = $"'{run.Config}' could not be read, so RegisterAI cannot tell whether another entry named '{Name}' still uses the approval {rule}, and left it in '{settings}'.";
        }
        else if (used is false || dryRun)
        {
            // In a dry run the entry is still there, and counts as one that uses the rule.
            var plan = ClaudeSettings.Unregister(settings, Name);
            var wrote = dryRun ? default : await WriteAsync(plan, afterRemove: result.Action is Change.Removed).ConfigureAwait(false);
            var left = Predicted(plan, ClaudeSettings.Load(settings));

            if ((left.Failed ?? (left.Written && !dryRun ? wrote.Problem ?? "it is there again" : null)) is { } problem)
            {
                told = $"RegisterAI could not make sure that the approval {rule} is out of '{settings}': {problem}. While it is there, Claude Code runs the tools of a server named '{Name}' without asking.";
            }
        }

        return told is null ? result : result with { Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, told)], Error = told };
    }

    /// <summary>How the user's settings.json approves the server's tools now.</summary>
    private ClaudeApproval Now() => ClaudeSettings.View(settings, ClaudeSettings.Load(settings), Name);

    /// <summary>The advice that names each rule outside the user's settings.json that wins over it.</summary>
    private IReadOnlyList<AdviceItem> Overridden(ClaudeApproval user) =>
        Elsewhere.Advice(user) is { } text ? [new("approval-overridden", text)] : [];

    /// <summary>
    /// Writes the user's settings.json with the time that is left. It is started only with
    /// what a write needs, because one cut off half way leaves Claude Code's lock folder
    /// behind as well; too late, the reason is the problem an advice names. After the entry
    /// was removed it is started with whatever is left, also with nothing: a later status
    /// reads the entry absent, so no later call would take the approval out.
    /// </summary>
    private async Task<Wrote> WriteAsync(Func<byte[]?, Planned> plan, bool afterRemove = false) =>
        !afterRemove && run.TooLate($"writing '{settings}'") is { } late
            ? new Wrote(false, late)
            : await SettingsFile.WriteAsync(settings, plan, run.Left).ConfigureAwait(false);

    /// <summary>What a plan would make of the file, without writing it.</summary>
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

    /// <summary>Why the approval does not read as asked, as a sentence.</summary>
    /// <param name="read">How the user's settings.json approves the server's tools now.</param>
    /// <param name="failed">Why a write failed, or null.</param>
    /// <param name="ruleWritten">Whether the rule was written into the user's settings.json in this run.</param>
    private string NotTaken(ClaudeApproval read, string? failed, bool ruleWritten)
    {
        if (failed is not null)
        {
            return $"Claude Code's approval of this server's tools was not written: {failed}. The entry is registered as it reads.";
        }

        if (read.Problem is { } unread)
        {
            return $"RegisterAI cannot tell how Claude Code approves this server's tools, and wrote nothing: {unread}. The entry is registered as it reads.";
        }

        var rule = ClaudeSettings.Rule(Name);
        var wrote = $"RegisterAI wrote the rule {rule} into '{settings}'";
        var own = $"RegisterAI takes out only the server's own ask rules, mcp__{Name} and {rule}.";

        return read.Word switch
        {
            ClaudeSettings.Deny when ruleWritten => $"{wrote}, and a deny rule there that covers this server wins over it, so Claude Code does not offer its tools. A deny rule is a person's, and RegisterAI leaves it.",
            ClaudeSettings.Ask when ruleWritten => $"{wrote}, and an ask rule there that covers other servers as well covers this one and wins over it, so Claude Code asks before each of its tools. {own}",
            ClaudeSettings.Deny => $"A deny rule in '{settings}' covers this server, so Claude Code does not offer its tools. A deny rule is a person's, and RegisterAI leaves it.",
            ClaudeSettings.Ask => $"An ask rule in '{settings}' that covers other servers as well covers this one, so Claude Code asks before each of its tools. {own}",
            ApprovalWords.Approve => $"'{settings}' still approves this server's tools: the rule did not go.",
            _ => $"'{settings}' does not approve this server's tools: the rule {rule} does not read back.",
        };
    }

    /// <summary>What a dry run predicts of the settings file.</summary>
    /// <param name="After">What the file would hold.</param>
    /// <param name="Written">Whether it would be written.</param>
    /// <param name="Failed">Why it could not be, or null.</param>
    private sealed record Prediction(Loaded After, bool Written, string? Failed);
}
