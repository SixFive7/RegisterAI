// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>The approval of the server's tools in one run: the rule in the user's settings.json, read and written, and the rules elsewhere, read.</summary>
internal sealed class ClaudePermission(HarnessRun run, string settings)
{
    private string Name => run.Request.Name;

    // Read once, because RegisterAI changes nothing there.
    private ClaudeElsewhere Elsewhere =>
        run.Once(() => ClaudeElsewhere.Read(run.Machine, run.Config, settings, Name, () => run.Left > TimeSpan.Zero));

    /// <summary>How the tools are approved.</summary>
    public Held Held()
    {
        var user = Now();

        return new(Elsewhere.Word(user))
        {
            Advice = Overridden(user),
            Problem = user.Problem is { } unread ? $"RegisterAI cannot tell how Claude Code approves this server's tools: {unread}." : null,
        };
    }

    /// <summary>Makes Claude Code approve the tools as asked. A kept entry whose rule changed is updated.</summary>
    public async Task<HarnessResult> ApproveAsync(HarnessResult result)
    {
        // Without the option a word the file has stays.
        var option = run.Request.ToolApproval;
        var quiet = option is null && Now().Word is not ApprovalWords.None;

        // A rule Claude Code reads as another server's as well is neither written nor taken out.
        var another = ClaudeSettings.ReadAsAnother(Name);
        var rule = quiet || another is not null ? null : ClaudeSettings.Register(option, settings, Name);
        var wrote = rule is null || run.Request.DryRun ? default : await WriteAsync(rule);
        var loaded = ClaudeSettings.Load(settings);

        if (run.Request.DryRun && rule is not null)
        {
            var change = Plan(rule, loaded);

            wrote = new Wrote(change.Bytes is not null, change.Problem);

            if (change.Bytes is not null)
            {
                loaded = new Loaded(change.Bytes, null);
            }
        }

        var read = ClaudeSettings.View(settings, loaded, Name);
        var word = Elsewhere.Word(read);
        var taken = option switch
        {
            ApprovalWords.Approve => read.Word is ApprovalWords.Approve,
            ApprovalWords.Unset => read.Word is ApprovalWords.None || (wrote.Problem is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny),
            _ => read.Word is not (null or ApprovalWords.None),
        };

        // Where an organisation's rule decides, the user's is not said to.
        var elsewhere = word != read.Word && (wrote.Problem ?? read.Problem) is null;
        var told = another is not null && !quiet
            ? option is ApprovalWords.Unset
                ? $"RegisterAI took no rule out of '{settings}': {another}, so a rule of that form may be that server's. A server whose name holds '__' or ends in '_' gets no rule from RegisterAI."
                : $"RegisterAI wrote no approval of this server's tools into '{settings}': {another}, and would approve them too. A server whose name holds '__' or ends in '_' gets no rule."
            : taken || elsewhere ? null : NotTaken(read, wrote.Problem, wrote.Written && !run.Request.DryRun);

        // A rule of a person that wins over the one written is their choice, and no error.
        var chosen = another is null && wrote.Problem is null && read.Word is ClaudeSettings.Ask or ClaudeSettings.Deny;

        return result with
        {
            Action = result.Action is Change.None && wrote.Written ? Change.Updated : result.Action,
            After = result.After with { Held = new(word) },
            Advice = [.. result.Advice, .. told is null ? [] : new AdviceItem[] { new(Vocabulary.SettingsNotSet, told) }, .. Overridden(read)],
            Error = taken || chosen ? null : told,
        };
    }

    /// <summary>
    /// Takes the rule out once the entry is gone, so that no later server of the name is approved
    /// in advance. It stays while the user's file has another entry that uses it. The entries in
    /// the projects' own .mcp.json files are not known here.
    /// </summary>
    public async Task<HarnessResult> ForgetAsync(HarnessResult result)
    {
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
            var plan = ClaudeSettings.Unregister(settings, Name);
            var wrote = dryRun ? default : await WriteAsync(plan, afterRemove: result.Action is Change.Removed);
            var left = Plan(plan, ClaudeSettings.Load(settings));

            if ((left.Problem ?? (left.Bytes is not null && !dryRun ? wrote.Problem ?? "it is there again" : null)) is { } problem)
            {
                told = $"RegisterAI could not make sure that the approval {rule} is out of '{settings}': {problem}. While it is there, Claude Code runs the tools of a server named '{Name}' without asking.";
            }
        }

        return told is null ? result : result with { Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, told)], Error = told };
    }

    private ClaudeApproval Now() => ClaudeSettings.View(settings, ClaudeSettings.Load(settings), Name);

    private IReadOnlyList<AdviceItem> Overridden(ClaudeApproval user) =>
        Elsewhere.Advice(user) is { } text ? [new("approval-overridden", text)] : [];

    // Once the entry is gone the rule is taken out with whatever time is left: a later call
    // finds no entry, and leaves the rule.
    private async Task<Wrote> WriteAsync(Func<byte[]?, Planned> plan, bool afterRemove = false) =>
        !afterRemove && run.TooLate($"writing '{settings}'") is { } late
            ? new Wrote(false, late)
            : await SettingsFile.WriteAsync(settings, plan, run.Left);

    // What a plan would write: of a dry run, and of the file after a real removal.
    private static Planned Plan(Func<byte[]?, Planned> plan, Loaded loaded) =>
        loaded.Problem is { } problem ? Planned.Refused(problem) : plan(loaded.Bytes);

    /// <summary>Why the approval does not read as asked, as a sentence.</summary>
    private string NotTaken(ClaudeApproval read, string? failed, bool ruleWritten)
    {
        if (failed is not null)
        {
            return $"Claude Code's approval of this server's tools was not written: {failed}. The server's entry is not affected by that.";
        }

        if (read.Problem is { } unread)
        {
            return $"RegisterAI cannot tell how Claude Code approves this server's tools, and wrote nothing: {unread}. The server's entry is not affected by that.";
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
            ApprovalWords.Approve => $"'{settings}' still approves this server's tools: the rule is still there.",
            _ => $"'{settings}' does not approve this server's tools: the rule {rule} is not in it.",
        };
    }
}
