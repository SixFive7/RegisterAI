// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses;

namespace RegisterAI;

/// <summary>An entry as a result reports it.</summary>
/// <param name="State">Whose it is.</param>
/// <param name="Entry">The entry, or null when there is none or it is not known.</param>
/// <param name="ResolvesTo">The file its command resolves to.</param>
internal sealed record EntryView(State State, Entry? Entry = null, string? ResolvesTo = null)
{
    /// <summary>What goes with it: of the caller's own entry alone, for status and register.</summary>
    public Held Held { get; init; } = Held.Nothing;

    /// <summary>Whether it is the caller's own.</summary>
    public bool IsOwn => State is State.Ours or State.OursStale;
}

/// <summary>One harness command that ran.</summary>
/// <param name="Argv">The harness and its arguments, environment values redacted.</param>
/// <param name="ExitCode">Its exit code, or null.</param>
/// <param name="TimedOut">Whether it was stopped for running too long.</param>
internal sealed record Ran(IReadOnlyList<string> Argv, int? ExitCode, bool TimedOut);

/// <summary>A condition worth telling the caller.</summary>
/// <param name="Code">The published code.</param>
/// <param name="Text">The sentence.</param>
internal sealed record AdviceItem(string Code, string Text);

/// <summary>What one verb found and did for one harness.</summary>
internal sealed record HarnessResult
{
    /// <summary>The harness.</summary>
    public required Harness Harness { get; init; }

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
/// Reads each harness's entry, decides, has the harness write it, reads it back and reports.
/// It never touches an entry that is not the caller's own, and holds no branch on which
/// harness it has.
/// </summary>
/// <remarks>
/// <para>
/// Every write is followed by a read of the same configuration, and counts as done only when
/// that read shows the entry the caller asked for. An exit code alone is not trusted: one
/// harness has a single code for every failure, and another exits 0 when it removes something
/// that was not there.
/// </para>
/// <para>
/// A result whose entry is as asked and whose <see cref="HarnessResult.Error"/> is not null
/// lacks a setting that goes with it, and makes the exit code 6. What a person or their
/// organisation chose, an ask rule that wins over an approval, is advice and no error.
/// </para>
/// </remarks>
internal static class Engine
{
    /// <summary>What Windows answers about a file another program holds, as .NET gives it.</summary>
    private const int SharingViolation = unchecked((int)0x80070020);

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

        // One that the call leaves out is read last, so that it takes no time from the others.
        foreach (var harness in request.Harnesses.Except(request.Excepted).Concat(request.Excepted))
        {
            using var turn = await TurnAsync(harness, request, machine, started).ConfigureAwait(false);

            results.Add(await ExecuteAsync(harness, new HarnessRun(harness, request, machine, started)).ConfigureAwait(false));
        }

        return new EngineResult([.. request.Harnesses.Select(harness => results.Single(result => result.Harness == harness))], ExitCode(request, results));
    }

    /// <summary>
    /// The exit code: the first of 1, 4, 3, 5, 6 and 0 that any harness's result calls for,
    /// except that when every harness was asked for, one that was not found counts only when
    /// none was found, one that the call leaves out included.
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
            Change.Excepted => result.HarnessPath is null ? 5 : 0,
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

    /// <summary>How an entry reads back where it is not as asked, as a clause without a value, or null when it is. A variable's value is compared where the harness shows it.</summary>
    /// <param name="reading">What was read.</param>
    /// <param name="request">What was asked.</param>
    /// <returns>The clause, or null.</returns>
    public static string? Unlike(Reading reading, Request request)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(request);

        return reading switch
        {
            { Unreadable: { } unreadable } => "the entry could not be read afterwards. " + unreadable.TrimEnd('.'),
            { Entry: null } => $"there is no entry named '{request.Name}' afterwards",
            { Entry: var entry } => !entry.Reads(request.Command, request.Arguments, request.Environment.Select(pair => pair.Key))
                ? $"the entry is now '{entry.Command}' with {entry.Arguments.Count} argument(s) and {entry.EnvironmentNames.Count} variable(s), which is not what was written"
                : Differs(entry, request) is { } differs ? "the entry is not as it was written: " + differs : null,
        };
    }

    /// <summary>What an entry that names the command has otherwise than asked, as clauses without a value, or null when nothing. A variable's value is compared where the harness shows it.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="request">What was asked.</param>
    /// <returns>The clauses, or null.</returns>
    public static string? Differs(Entry entry, Request request)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(request);

        var asked = request.Environment;
        var names = asked.Select(pair => pair.Key).ToList();
        var others = asked.Where(pair => entry.EnvironmentNames.Contains(pair.Key, StringComparer.OrdinalIgnoreCase) && entry.HasValue?.Invoke(pair.Key, pair.Value) is false).Select(pair => pair.Key);
        (string What, string Names)[] variables =
        [
            ("variables with another value", string.Join(", ", others)),
            ("variables not in the entry", string.Join(", ", names.Except(entry.EnvironmentNames, StringComparer.OrdinalIgnoreCase))),
            ("variables only in the entry", string.Join(", ", entry.EnvironmentNames.Except(names, StringComparer.OrdinalIgnoreCase))),
        ];
        var differs = variables.Where(each => each.Names.Length > 0).Select(each => $"{each.What}: {each.Names}").ToList();

        if (!entry.Arguments.SequenceEqual(request.Arguments, StringComparer.Ordinal))
        {
            differs.Insert(0, "other arguments");
        }

        return differs.Count is 0 ? null : string.Join("; ", differs);
    }

    /// <summary>
    /// Lets one call at a time write to a harness: two programs can register their servers at one
    /// moment, and a harness that reads its file, changes it and writes it back whole then undoes
    /// what the other call had just written. A call that writes holds an empty file open meanwhile,
    /// and Windows deletes it when the turn is over or the call ends, however it ends. No call waits
    /// any more once a third of its time is over, and a folder that takes no file is no reason to
    /// wait: the call then goes on without a turn, and reads back what it wrote as ever. Every
    /// program that uses RegisterAI ships its own copy, so the file's name and folder have to stay
    /// the same in each version.
    /// </summary>
    private static async Task<FileStream?> TurnAsync(Harness harness, Request request, Machine machine, long started)
    {
        if (request.DryRun || request.Verb is not (Verb.Register or Verb.Unregister) || request.Excepted.Contains(harness))
        {
            return null;
        }

        for (var refused = 0; ; await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false))
        {
            try
            {
                return new FileStream(Path.Combine(machine.Temporary, $"registerai-{harness.Info.Id}.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException held) when (held.HResult is SharingViolation && machine.Clock.GetElapsedTime(started) < request.Timeout / 3)
            {
                // Another call has its turn.
            }
            catch (UnauthorizedAccessException) when (++refused is 1)
            {
                // Windows refuses a file it is just deleting, which a call that ends leaves for a moment.
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    private static async Task<HarnessResult> ExecuteAsync(Harness harness, HarnessRun run)
    {
        var request = run.Request;
        var reading = await harness.ReadAsync(run).ConfigureAwait(false);
        var before = await HoldingAsync(harness, run, run.View(reading)).ConfigureAwait(false);

        if (request.Verb is Verb.Status)
        {
            return run.Result(before, Change.None, before) with
            {
                Advice = [.. Standing(harness, run, before), .. before.Held.Advice],
                Error = reading.Unreadable ?? (reading.IsUnknown ? Finder.NotFound(harness, request, run.Machine) : before.Held.Problem),
            };
        }

        if (request.Excepted.Contains(harness))
        {
            return run.Result(before, Change.Excepted, before);
        }

        var change = Decide(request, before.State, Ownership.NamesCommand(reading.Entry, request));

        if (Writes(change) && run.Program is null)
        {
            change = Change.HarnessNotFound;
        }

        var result = !Writes(change)
            ? run.Result(before, change, before) with
            {
                Advice = change is Change.None ? [.. Kept(harness, before, request), .. Standing(harness, run, before)] : [],
                Error = change switch
                {
                    Change.RefusedForeign => Foreign(harness, before, request),
                    Change.RefusedUnreadable => reading.Unreadable + " Nothing was changed.",
                    Change.HarnessNotFound => Finder.NotFound(harness, request, run.Machine),
                    _ => null,
                },
            }
            : request.DryRun ? Predicted(harness, run, before, change)
            : await WriteAsync(harness, run, before, change).ConfigureAwait(false);

        result = result with { Manual = Manual(harness, request) };

        if (request.Verb is Verb.Register)
        {
            return result is { Action: Change.None or Change.Added or Change.Replaced, After.IsOwn: true } ? WithLacking(harness, request, await harness.SettleAsync(run, result).ConfigureAwait(false)) : result;
        }

        return result.Action is Change.Removed || result is { Action: Change.None, Before.State: State.Absent } ? await harness.ForgetAsync(run, result).ConfigureAwait(false) : result;
    }

    /// <summary>
    /// The result with an advice that names each time limit of the call that RegisterAI does
    /// not set in the harness. Only a call for every harness comes here with one, because the command line refuses
    /// it for a harness that is named. It is no error: the caller did not ask it of this one.
    /// </summary>
    private static HarnessResult WithLacking(Harness harness, Request request, HarnessResult result)
    {
        var lacking = new List<string>();

        foreach (var (_, setting, what) in CommandLine.Limits)
        {
            if (request.Settings.TryGetValue(setting, out var asked) && asked is not null && !harness.Info.Settings.Contains(setting))
            {
                lacking.Add(what);
            }
        }

        return lacking.Count is 0 ? result : result with
        {
            Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, $"RegisterAI sets no time limit in {harness.Info.Name} for {string.Join(" or for ", lacking)}.")],
        };
    }

    private static async Task<HarnessResult> WriteAsync(Harness harness, HarnessRun run, EntryView before, Change change)
    {
        var request = run.Request;
        var info = harness.Info;

        if (change is Change.Replaced && before.IsOwn && await harness.RewriteAsync(run, before).ConfigureAwait(false) is { } rewritten)
        {
            return rewritten.Action is Change.Failed ? rewritten : await WrittenAsync(harness, run, before, change, rewritten.After).ConfigureAwait(false);
        }

        // Two commands are started only with what one needs left for each. Once the old entry
        // is gone the new one is written with whatever is left, because without it there is no
        // entry at all.
        var (what, writes) = change switch
        {
            Change.Added => ("writing the entry", 1),
            Change.Removed => ("removing the entry", 1),
            _ when info.WritesFile => ("writing the entry again", 1),
            _ => ("removing the entry and writing it again", 2),
        };

        if (run.TooLate(what, writes) is { } late)
        {
            return run.NotStarted(before, change is Change.Added ? harness.AddArguments(request.Masked(Redaction.Mark)) : harness.RemoveArguments(request.Name), late);
        }

        var removes = change is Change.Removed || (change is Change.Replaced && !info.WritesFile);
        var error = removes ? await harness.RemoveAsync(run).ConfigureAwait(false) : null;
        var removed = removes && error is null;

        // The last step counts: an entry that is written makes up for a remove that failed.
        if (change is not Change.Removed)
        {
            error = await harness.AddAsync(run).ConfigureAwait(false);
        }

        var reading = await harness.ReadAsync(run).ConfigureAwait(false);
        var after = run.View(reading);

        if (error is not null)
        {
            error += change is Change.Replaced && removed && reading.Entry is null ? " The old entry was removed before that, and no new one was found." : string.Empty;
        }
        else if ((change is Change.Removed && reading.Unreadable is null ? Remains(after) : Unlike(reading, request)) is { } unlike)
        {
            error = $"{(info.WritesFile ? $"'{run.Config}' was written" : $"{info.Executable} ended without an error")}, but {unlike}.";
        }

        return error is null
            ? await WrittenAsync(harness, run, before, change, after).ConfigureAwait(false)
            : run.Result(before, Change.Failed, after) with { Error = error };
    }

    /// <summary>How the caller's entry is still there after it was removed, as a clause, or null when it is gone. A harness that has another place for entries can show somebody else's of that name now.</summary>
    private static string? Remains(EntryView after) =>
        after.State is State.Absent or State.Foreign ? null
        : $"{(after.Entry?.File is { } file ? $"the entry is still in '{file}'" : "the entry is still there")}{(after.Entry?.Command is { } left ? ", naming '" + left + "'" : string.Empty)}";

    /// <summary>The result of a write that reads back as asked.</summary>
    private static async Task<HarnessResult> WrittenAsync(Harness harness, HarnessRun run, EntryView before, Change change, EntryView after)
    {
        var held = await HoldingAsync(harness, run, after).ConfigureAwait(false);

        return run.Result(before, change, held) with { Advice = Changed(harness, run, change, held) };
    }

    /// <summary>An entry with what goes with it, when it is the caller's own. Unregister compares and reports nothing of that, so it costs no read there.</summary>
    private static async Task<EntryView> HoldingAsync(Harness harness, HarnessRun run, EntryView view) =>
        view is { IsOwn: true, Entry: { } entry } && run.Request.Verb is not Verb.Unregister ? view with { Held = await harness.HeldAsync(run, entry).ConfigureAwait(false) } : view;

    /// <summary>
    /// What a dry run says a write would leave. An entry of the caller's own keeps what goes
    /// with it and stays switched off where it was; any other is new, and switched on.
    /// </summary>
    private static HarnessResult Predicted(Harness harness, HarnessRun run, EntryView before, Change change)
    {
        var request = run.Request;
        var kept = before.IsOwn ? before : null;
        var wanted = new Entry(request.Command, request.Arguments, [.. request.Environment.Select(pair => pair.Key)], IsStdio: true)
        {
            Enabled = harness.Info.SwitchOn is null ? null : kept?.Entry?.Enabled is not false,
            DisabledReason = kept?.Entry?.DisabledReason,
        };
        var after = change is Change.Removed
            ? new EntryView(State.Absent)
            : run.View(new Reading(wanted, null)) with { Held = kept?.Held ?? Held.Nothing };

        return run.Result(before, change, after) with { Advice = Changed(harness, run, change, after) };
    }

    private static string Foreign(Harness harness, EntryView before, Request request) =>
        before.Entry is { IsStdio: true, Command: { Length: > 0 } command }
            ? $"{harness.Info.Name} has an entry named '{request.Name}' that starts '{command}'. It is not known to belong to this server. Nothing was changed."
            : $"{harness.Info.Name} has an entry named '{request.Name}' that is not for a program on this PC: it has a URL, another transport or no command. Nothing was changed.";

    /// <summary>
    /// The PowerShell line that makes the same change by hand, with variables' values as
    /// <c>&lt;value&gt;</c>; null where no command does. The <c>--</c> is quoted: npm puts a
    /// harness on the PATH as a script, and PowerShell keeps a bare one from a script.
    /// </summary>
    private static string? Manual(Harness harness, Request request) => harness.Info.WritesFile
        ? null
        : Path.GetFileNameWithoutExtension(harness.Info.Executable) + " " + string.Join(' ', (request.Verb is Verb.Register ? harness.AddArguments(request.Masked("<value>")) : harness.RemoveArguments(request.Name)).Select(argument => argument is "--" ? "'--'" : HelpText.Quote(argument)));

    private static bool Writes(Change change) => change is Change.Added or Change.Replaced or Change.Removed;

    /// <summary>The advice after a change of the entry.</summary>
    private static List<AdviceItem> Changed(Harness harness, HarnessRun run, Change change, EntryView after) =>
        [new("restart-session", harness.Info.AfterChange), .. change is Change.Removed ? [] : Standing(harness, run, after)];

    /// <summary>
    /// That register keeps the caller's own entry though the call asks for something else: a
    /// person may have added to it, so only <c>--replace</c> writes over that. Unregister keeps
    /// none.
    /// </summary>
    private static AdviceItem[] Kept(Harness harness, EntryView before, Request request) =>
        before.Entry is { } entry && Differs(entry, request) is { } differs
            ? [new("entry-differs", $"The entry in {harness.Info.Name} is kept, though a new one would be different: {differs}.")]
            : [];

    /// <summary>
    /// What a person should know about the entry as it stands: that the harness has it
    /// switched off, which RegisterAI leaves as somebody chose it; and that a harness started
    /// before a folder was on the PATH does not find a bare command there. RegisterAI changes
    /// no PATH; a bare command found nowhere shows as a null <c>resolvesTo</c>.
    /// </summary>
    private static List<AdviceItem> Standing(Harness harness, HarnessRun run, EntryView view)
    {
        var advice = new List<AdviceItem>();
        var name = harness.Info.Name;

        if (view is { IsOwn: true, Entry.Enabled: false })
        {
            var remedy = view.Entry.DisabledReason is { } reason
                ? $"{name} gives as the reason: {reason}."
                : $"RegisterAI leaves it off; to switch it on, {harness.Info.SwitchOn} in '{view.Entry.File ?? run.Config}'.";

            advice.Add(new("entry-disabled", $"The entry is switched off in {name}, so {name} does not start the server. {remedy}"));
        }

        if (harness.Info.KeepsStartPath && view is { Entry.Command: { } command, ResolvesTo: { } file } && Ownership.IsBareName(command))
        {
            advice.Add(new("restart-for-path", $"'{command}' is found on PATH at '{file}'. A {name} started before that folder was on PATH does not find it until {name} is restarted."));
        }

        return advice;
    }
}
