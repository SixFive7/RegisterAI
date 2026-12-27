// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses;

namespace RegisterAI;

internal sealed record EntryView(State State, Entry? Entry = null, string? ResolvesTo = null)
{
    /// <summary>The settings, which only status and register read, and only of the caller's own entry.</summary>
    public Held Held { get; init; } = Held.Nothing;

    public bool IsOwn => State is State.Ours or State.OursStale;
}

/// <summary>A harness command, with the values of variables masked. One without an exit code that did not time out was not started.</summary>
internal sealed record Ran(IReadOnlyList<string> Argv, int? ExitCode, bool TimedOut);

internal sealed record AdviceItem(string Code, string Text);

internal sealed record HarnessResult
{
    public required Harness Harness { get; init; }

    public string? HarnessPath { get; init; }

    public string? Config { get; init; }

    /// <summary>The entry as status found it.</summary>
    public required EntryView Before { get; init; }

    public Change Action { get; init; }

    /// <summary>The entry as it was read back after the write, or as a dry run predicts it.</summary>
    public required EntryView After { get; init; }

    public IReadOnlyList<Ran> Ran { get; init; } = [];

    /// <summary>What the harness printed while it wrote, redacted.</summary>
    public string? Said { get; init; }

    public IReadOnlyList<AdviceItem> Advice { get; init; } = [];

    public string? Manual { get; init; }

    /// <summary>Why this is not all that was asked for. The change of the entry itself can have worked all the same (exit code 6).</summary>
    public string? Error { get; init; }
}

internal sealed record EngineResult(IReadOnlyList<HarnessResult> Results, int ExitCode);

/// <summary>
/// Reads each entry, decides what to do about it, and reads it back after a write.
/// Only register --take-over replaces an entry that is not the caller's.
/// </summary>
internal static class Engine
{
    private const int SharingViolation = unchecked((int)0x80070020);

    public static async Task<EngineResult> RunAsync(Request request, Machine machine)
    {
        var started = machine.Clock.GetTimestamp();
        var results = new List<HarnessResult>();

        // Read excluded harnesses last so they cannot use up the budget for writes.
        foreach (var harness in request.Harnesses.Except(request.Excepted).Concat(request.Excepted))
        {
            using var turn = await TurnAsync(harness, request, machine, started);

            results.Add(await ExecuteAsync(harness, new HarnessRun(harness, request, machine, started)));
        }

        return new EngineResult([.. request.Harnesses.Select(harness => results.Single(result => result.Harness == harness))], ExitCode(request, results));
    }

    /// <summary>In a call for every harness, one that is missing counts only when all of them are.</summary>
    public static int ExitCode(Request request, IReadOnlyList<HarnessResult> results)
    {
        var codes = results.Select(result => CodeOf(request.Verb, result)).ToList();

        if (request.AllHarnesses && codes.Exists(code => code is not 5))
        {
            _ = codes.RemoveAll(code => code is 5);
        }

        return Vocabulary.ExitCodeOrder.First(codes.Contains);
    }

    public static int CodeOf(Verb verb, HarnessResult result)
    {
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

    /// <summary>What a verb does about a state: the table in docs/reference/rules.md.</summary>
    public static Change Decide(Request request, State state, bool namesCommand) => (request.Verb, state) switch
    {
        (_, State.Unknown) => Change.HarnessNotFound,
        (_, State.Unreadable) => Change.RefusedUnreadable,
        (Verb.Register, State.Foreign) => request.TakeOver ? Change.Replaced : Change.RefusedForeign,
        (Verb.Register, State.Absent) => Change.Added,
        (Verb.Register, State.Ours) => request.Replace ? Change.Replaced : Change.None,

        // Writing the same command again does not bring back a file that is gone.
        (Verb.Register, State.OursStale) => namesCommand && !request.Replace ? Change.None : Change.Replaced,
        (Verb.Unregister, State.Foreign) => Change.RefusedForeign,
        (Verb.Unregister, State.Absent) => Change.None,
        (Verb.Unregister, State.Ours or State.OursStale) => Change.Removed,
        _ => Change.None,
    };

    /// <summary>How an entry reads back otherwise than asked, as a clause without a variable's value, or null.</summary>
    public static string? Unlike(Reading reading, Request request) => reading switch
    {
        { Unreadable: { } unreadable } => "the entry could not be read afterwards. " + unreadable.TrimEnd('.'),
        { Entry: null } => $"there is no entry named '{request.Name}' afterwards",
        { Entry.IsStdio: false } => "the entry is now one for a server that is not a local command",
        { Entry: var entry } => !entry.Reads(request.Command, request.Arguments, request.Environment.Select(pair => pair.Key))
            ? $"the entry is now '{entry.Command}' with {entry.Arguments.Count} argument(s) and {entry.EnvironmentNames.Count} variable(s), which is not what was written"
            : Differs(entry, request) is { } differs ? "the entry is not as it was written: " + differs : null,
    };

    /// <summary>How the entry differs from the one asked for, although it has the same command, or null.</summary>
    public static string? Differs(Entry entry, Request request)
    {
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
    /// Makes calls at the same moment take turns. The path of the lock stays the same, because other
    /// versions wait on it too. After a third of the time the run goes on without the lock: every
    /// write is read back anyway.
    /// </summary>
    private static async Task<FileStream?> TurnAsync(Harness harness, Request request, Machine machine, long started)
    {
        if (request.DryRun || request.Verb is not (Verb.Register or Verb.Unregister) || request.Excepted.Contains(harness))
        {
            return null;
        }

        for (var refused = 0; ; await Task.Delay(TimeSpan.FromMilliseconds(50)))
        {
            try
            {
                return new FileStream(Path.Combine(machine.Temporary, $"registerai-{harness.Info.Id}.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException held) when (held.HResult is SharingViolation && machine.Clock.GetElapsedTime(started) < request.Timeout / 3)
            {
                // Another writer holds the lock.
            }
            catch (UnauthorizedAccessException) when (++refused is 1)
            {
                // Windows can deny access briefly while it deletes a closed lock file.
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
        var reading = await harness.ReadAsync(run);
        var before = await WithSettingsAsync(harness, run, run.View(reading));

        if (request.Verb is Verb.Status)
        {
            return run.Result(before, Change.None, before) with
            {
                Advice = [.. EntryAdvice(harness, run, before), .. before.Held.Advice],
                Error = reading.Unreadable ?? (reading.IsUnknown ? run.NotFound : before.Held.Problem),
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
                Advice = change is Change.None ? [.. DifferenceAdvice(harness, before, request), .. EntryAdvice(harness, run, before)] : [],
                Error = change switch
                {
                    Change.RefusedForeign => Foreign(harness, before, request),
                    Change.RefusedUnreadable => reading.Unreadable + " Nothing was changed.",
                    Change.HarnessNotFound => run.NotFound,
                    _ => null,
                },
            }
            : request.DryRun ? Predicted(harness, run, before, change)
            : await WriteAsync(harness, run, before, change);

        result = result with { Manual = Manual(harness, request) };

        if (request.Verb is Verb.Register)
        {
            return result is { Action: Change.None or Change.Added or Change.Replaced, After.IsOwn: true }
                ? WithUnsupportedLimits(harness, request, await harness.ApplySettingsAsync(run, result))
                : result;
        }

        return result is { Action: Change.Removed } or { Action: Change.None, Before.State: State.Absent }
            ? await harness.AfterUnregisterAsync(run, result)
            : result;
    }

    /// <summary>Says so where a time limit was asked for that this harness does not have.</summary>
    private static HarnessResult WithUnsupportedLimits(Harness harness, Request request, HarnessResult result)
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

        if (change is Change.Replaced && before.IsOwn && await harness.RewriteAsync(run, before) is { } rewritten)
        {
            return rewritten.Action is Change.Failed ? rewritten : await WrittenAsync(harness, run, before, change, rewritten.After);
        }

        // The time for both commands is looked at before the first. Once the entry is removed, the add is tried whatever is left.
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

        var removeFirst = change is Change.Replaced && !info.WritesFile;
        var removeError = change is Change.Removed || removeFirst ? await harness.RemoveAsync(run) : null;

        // A successful add can recover from a failed remove.
        var error = change is Change.Removed ? removeError : await harness.AddAsync(run);
        var reading = await harness.ReadAsync(run);
        var after = run.View(reading);
        var unlike = NotDone(run, reading);

        // The harness can stop or fail after its write. The entry is gone then, and its approval has to go too.
        if (change is Change.Removed && unlike is null)
        {
            error = null;
        }

        if (error is null && unlike is not null)
        {
            error = $"{(info.WritesFile ? $"'{run.Config}' was written" : $"{info.Executable} ended without an error")}, but {unlike}.";
        }
        else if (error is not null && removeFirst && removeError is not null)
        {
            error = $"{removeError} {error}";
        }
        else if (error is not null && removeFirst && reading.Entry is null)
        {
            error += reading.Unreadable is null
                ? " The old entry was removed before that, and no new one was found."
                : " The old entry was removed before that, and whether there is a new one is not known.";
        }

        return error is null
            ? await WrittenAsync(harness, run, before, change, after)
            : run.Result(before, Change.Failed, after) with { Error = error };
    }

    /// <summary>What a write did not do, as a clause, or null. A foreign entry after a removal is another file's, which the caller's own had hidden.</summary>
    public static string? NotDone(HarnessRun run, Reading reading) =>
        run.Request.Verb is not Verb.Unregister || reading.Unreadable is not null ? Unlike(reading, run.Request)
        : run.View(reading) is not { IsOwn: true } after ? null
        : $"{(after.Entry?.File is { } file ? $"the entry is still in '{file}'" : "the entry is still there")}{(after.Entry?.Command is { } left ? ", naming '" + left + "'" : string.Empty)}";

    private static async Task<HarnessResult> WrittenAsync(Harness harness, HarnessRun run, EntryView before, Change change, EntryView after)
    {
        var held = await WithSettingsAsync(harness, run, after);

        return run.Result(before, change, held) with { Advice = Changed(harness, run, change, held) };
    }

    private static async Task<EntryView> WithSettingsAsync(Harness harness, HarnessRun run, EntryView view) =>
        view is { IsOwn: true, Entry: { } entry } && run.Request.Verb is not Verb.Unregister
            ? view with { Held = await harness.ReadSettingsAsync(run, entry) }
            : view;

    /// <summary>What a dry run expects. The caller's own entry keeps its settings and its switch, and a new one has none.</summary>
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

    /// <summary>The PowerShell line that makes the same change by hand, or null where no command does. PowerShell keeps a bare <c>--</c> from a script, which npm makes of a harness.</summary>
    private static string? Manual(Harness harness, Request request) =>
        harness.Info.WritesFile
            ? null
            : Path.GetFileNameWithoutExtension(harness.Info.Executable) + " " + string.Join(' ', (request.Verb is Verb.Register ? harness.AddArguments(request.Masked("<value>")) : harness.RemoveArguments(request.Name)).Select(argument => argument is "--" ? "'--'" : HelpText.Quote(argument)));

    private static bool Writes(Change change) => change is Change.Added or Change.Replaced or Change.Removed;

    /// <summary>The advice after a change.</summary>
    public static List<AdviceItem> Changed(Harness harness, HarnessRun run, Change change, EntryView after) =>
        [new("restart-session", harness.Info.AfterChange), .. change is Change.Removed ? [] : EntryAdvice(harness, run, after)];

    /// <summary>A kept entry that differs from the one asked for stays as it is, and the caller is told.</summary>
    private static AdviceItem[] DifferenceAdvice(Harness harness, EntryView before, Request request) =>
        before.Entry is { } entry && Differs(entry, request) is { } differs
            ? [new("entry-differs", $"The entry in {harness.Info.Name} was kept as it is, and differs from what was asked: {differs}.")]
            : [];

    /// <summary>What keeps the server from starting: an entry that is switched off, or a harness that still has the old PATH.</summary>
    private static List<AdviceItem> EntryAdvice(Harness harness, HarnessRun run, EntryView view)
    {
        var advice = new List<AdviceItem>();
        var name = harness.Info.Name;

        if (view is { IsOwn: true, Entry.Enabled: false })
        {
            var remedy = view.Entry.DisabledReason is { } reason
                ? $"{name} gives as the reason: {reason}."
                : $"To switch it on, {harness.Info.SwitchOn} in '{view.Entry.File ?? run.Config}'.";

            advice.Add(new("entry-disabled", $"The entry is switched off in {name}, so {name} does not start the server. {remedy}"));
        }

        if (harness.Info.KeepsStartPath && view is { Entry.Command: { } command, ResolvesTo: { } file } && Ownership.IsBareName(command))
        {
            advice.Add(new("restart-for-path", $"'{command}' is found on PATH at '{file}'. If that folder was added to PATH after {name} was started, restart {name}."));
        }

        return advice;
    }
}
