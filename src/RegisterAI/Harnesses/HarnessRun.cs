// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses;

/// <summary>
/// One harness's part of one run: its program, what ran and what it said, and what is left of
/// the budget. What a harness does outside itself goes through here, so that the budget, the
/// record and the hiding of values hold for every one.
/// </summary>
/// <param name="harness">The harness.</param>
/// <param name="request">What was asked.</param>
/// <param name="machine">The machine.</param>
/// <param name="started">When the run started, on the machine's clock.</param>
internal sealed class HarnessRun(Harness harness, Request request, Machine machine, long started)
{
    /// <summary>
    /// What a write needs left before it is started, or half of --timeout when that is less.
    /// A write cut off half way can leave the harness's own lock behind, and the next write
    /// then waits for it. The harnesses' folders hold how long their writes took.
    /// </summary>
    private static readonly TimeSpan WriteNeeds = TimeSpan.FromSeconds(3);

    private readonly List<Ran> _ran = [];
    private readonly List<string> _said = [];
    private object? _once;

    /// <summary>What was asked.</summary>
    public Request Request => request;

    /// <summary>The machine.</summary>
    public Machine Machine => machine;

    /// <summary>The harness's program as it was found or named, or null.</summary>
    public string? Program { get; } = Finder.Locate(harness, request, machine);

    /// <summary>The file the entry lives in.</summary>
    public string Config { get; } = harness.ConfigFile(machine);

    /// <summary>What is left of the run's budget.</summary>
    public TimeSpan Left => request.Timeout - machine.Clock.GetElapsedTime(started);

    /// <summary>What was printed while writing, redacted, or null.</summary>
    public string? Said => _said.Count > 0 ? Redact(string.Join('\n', _said)) : null;

    private Launch Launch => field ??= harness.Launch(Program!, machine);

    /// <summary>Why a write is not started now, or null when it is. What was left is rounded down, so that it never reads as enough.</summary>
    /// <param name="what">What it would do.</param>
    /// <param name="writes">How many writes follow one another.</param>
    /// <returns>The clause, or null.</returns>
    public string? TooLate(string what, int writes = 1)
    {
        var left = Left;
        var needed = TimeSpan.FromTicks(Math.Min(WriteNeeds.Ticks, request.Timeout.Ticks / 2) * writes);

        return left >= needed ? null : string.Create(
            CultureInfo.InvariantCulture,
            $"{what} needs {needed.TotalSeconds:0.#} s, and {Math.Floor(Math.Max(left.TotalSeconds, 0) * 10) / 10:0.#} s of the {request.Timeout.TotalSeconds} s allowed was left");
    }

    /// <summary>Runs the harness's program with what is left of the budget.</summary>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="write">Whether it writes, so that what it prints goes into <c>said</c>.</param>
    /// <param name="shown">The arguments as the record shows them, when they hold a variable's value.</param>
    /// <param name="variables">Variables for this call, on top of those of every call.</param>
    /// <returns>What it did. A reading takes <see cref="RunOutcome.Printed"/> only of one that <see cref="RunOutcome.Answered"/>.</returns>
    public Task<RunOutcome> RunAsync(IReadOnlyList<string> arguments, bool write = false, IReadOnlyList<string>? shown = null, IReadOnlyDictionary<string, string>? variables = null) =>
        RecordAsync(
            shown ?? arguments,
            write,
            Left > TimeSpan.Zero ? null : string.Create(CultureInfo.InvariantCulture, $"the {request.Timeout.TotalSeconds} s allowed were over"),
            () => machine.Runner.RunAsync(Launch.Executable, [.. Launch.Leading, .. arguments], machine.Profile, Variables(variables), Left));

    /// <summary>Runs the harness's program to write or remove the entry.</summary>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="shown">The arguments as the record shows them.</param>
    /// <param name="doing">What it does, as the word before "the entry".</param>
    /// <returns>What went wrong, as a sentence; null when nothing did.</returns>
    public async Task<string?> WriteAsync(IReadOnlyList<string> arguments, IReadOnlyList<string> shown, string doing)
    {
        var outcome = await RunAsync(arguments, write: true, shown).ConfigureAwait(false);

        return outcome.Succeeded ? null
            : outcome.Failure is { } failure ? $"{harness.Info.Executable} could not be started for {doing} the entry: {failure.TrimEnd('.')}."
            : $"{harness.Info.Executable} {outcome.Ending} while {doing} the entry{(outcome.Output.Length is 0 ? ". It printed nothing" : Saying(outcome.Output))}.";
    }

    /// <summary>Talks to the harness's program over its input and output with what is left of the budget, when that is what a write needs. What was said is the harness's to <see cref="Say"/>.</summary>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="what">What the talk writes, for <see cref="TooLate"/>.</param>
    /// <param name="talk">What is said.</param>
    /// <returns>How it ended.</returns>
    public Task<RunOutcome> ConverseAsync(IReadOnlyList<string> arguments, string what, Func<IConversation, CancellationToken, Task> talk) =>
        RecordAsync(arguments, write: false, TooLate(what), () => machine.Converser.ConverseAsync(Launch.Executable, [.. Launch.Leading, .. arguments], machine.Profile, Variables(null), Left, talk));

    /// <summary>Adds lines to what is said.</summary>
    /// <param name="lines">The lines.</param>
    public void Say(IEnumerable<string> lines) => _said.AddRange(lines);

    /// <summary>What a harness reads once in a run and needs in more than one member, because it keeps nothing itself.</summary>
    /// <typeparam name="T">What it is.</typeparam>
    /// <param name="read">Reads it, the first time.</param>
    /// <returns>What was read.</returns>
    public T Once<T>(Func<T> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);

        return (T)(_once ??= read());
    }

    /// <summary>A harness's words without the variables' values and without what they repeat of a file.</summary>
    /// <param name="text">The words.</param>
    /// <returns>The words that may be shown.</returns>
    public string Redact(string text) => Redaction.Apply(text, request.Environment.Select(pair => pair.Value));

    /// <summary>A harness's words on one line, as the end of a sentence without its full stop. The values go before the lines are joined and cut, so that neither leaves a part of one.</summary>
    /// <param name="words">The words.</param>
    /// <returns>The clause, or nothing.</returns>
    public string Saying(string words)
    {
        var said = string.Join(' ', Redact(words).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).TrimEnd('.');

        return said.Length is 0 ? string.Empty : ", saying: " + (said.Length <= 300 ? said : said[..300] + " (cut)");
    }

    /// <summary>A reading as a result reports it, without what goes with the entry.</summary>
    /// <param name="reading">What was read.</param>
    /// <returns>The view.</returns>
    public EntryView View(Reading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        if (reading.IsUnknown || reading.Unreadable is not null)
        {
            return new EntryView(reading.IsUnknown ? State.Unknown : State.Unreadable);
        }

        var resolved = Ownership.Resolve(reading.Entry?.Command, harness, machine);

        return new EntryView(Ownership.Classify(reading.Entry, request, resolved), reading.Entry, resolved);
    }

    /// <summary>A result of this run so far.</summary>
    /// <param name="before">The entry before.</param>
    /// <param name="change">What was done.</param>
    /// <param name="after">The entry afterwards.</param>
    /// <returns>The result.</returns>
    public HarnessResult Result(EntryView before, Change change, EntryView after) => new()
    {
        Harness = harness,
        HarnessPath = Program,
        Config = (after.Entry ?? before.Entry)?.File ?? Config,
        Before = before,
        Action = change,
        After = after,
        Ran = _ran,
        Said = Said,
    };

    /// <summary>A write that was not started because too little time was left. The entry is as it was; what goes with it is not known, as after a write that failed.</summary>
    /// <param name="before">The entry as it was found.</param>
    /// <param name="shown">The arguments it would have had, as the record shows them.</param>
    /// <param name="late">Why, from <see cref="TooLate"/>.</param>
    /// <returns>The result.</returns>
    public HarnessResult NotStarted(EntryView before, IReadOnlyList<string> shown, string late)
    {
        ArgumentNullException.ThrowIfNull(before);

        if (!harness.Info.WritesFile)
        {
            _ran.Add(new Ran(Argv(shown), null, false));
        }

        return Result(before, Change.Failed, before with { Held = Held.Nothing }) with
        {
            Error = $"Nothing was changed in {harness.Info.Name}: {late}.",
        };
    }

    private List<string> Argv(IReadOnlyList<string> shown) => [Launch.Executable, .. Launch.Leading, .. shown];

    private Dictionary<string, string> Variables(IReadOnlyDictionary<string, string>? more)
    {
        var all = new Dictionary<string, string>(Launch.Variables, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, value) in more ?? new Dictionary<string, string>())
        {
            all[name] = value;
        }

        return all;
    }

    private async Task<RunOutcome> RecordAsync(IReadOnlyList<string> shown, bool write, string? late, Func<Task<RunOutcome>> start)
    {
        RunOutcome outcome;

        // The file that says how it is started was read once before, to find it.
        late ??= Launch.Problem is { } why ? $"'{Program}', {why}" : null;

        try
        {
            outcome = late is null ? await start().ConfigureAwait(false) : RunOutcome.NotStarted(late);
        }
        catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            outcome = RunOutcome.NotStarted(failure.Message);
        }

        _ran.Add(new Ran(Argv(shown), outcome.ExitCode, outcome.TimedOut));

        if (write && outcome.Output.Length > 0)
        {
            _said.Add(outcome.Output);
        }

        return outcome;
    }
}
