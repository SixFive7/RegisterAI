// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;

namespace RegisterAI.Harnesses;

/// <summary>One harness in one call: its program, the time that is left, and what ran and was said.</summary>
internal sealed class HarnessRun(Harness harness, Request request, Machine machine, long started)
{
    /// <summary>What must be left for a write to start, unless half of --timeout is less. One that is cut off can leave a lock behind; see docs/how-it-works.md.</summary>
    private static readonly TimeSpan WriteNeeds = TimeSpan.FromSeconds(3);

    private readonly (string? Program, string? Problem) _search = Finder.Locate(harness, request, machine);
    private readonly List<Ran> _ran = [];
    private readonly List<string> _said = [];
    private object? _once;

    public Request Request => request;

    public Machine Machine => machine;

    /// <summary>The file that was found or given. What is started for it can be another one.</summary>
    public string? Program => _search.Program;

    public string? NotFound => _search.Problem;

    public string Config { get; } = harness.ConfigFile(machine);

    /// <summary>Looked at once for a command: a moment later it can be less than nothing, which .NET takes for no limit or refuses.</summary>
    public TimeSpan Left => request.Timeout - machine.Clock.GetElapsedTime(started);

    public string? Said => _said.Count > 0 ? Redact(string.Join('\n', _said)) : null;

    private Launch Launch => field ??= harness.Launch(Program!, machine);

    /// <summary>Rounded down, so that a refusal never shows a time that would have been enough.</summary>
    public string? TooLate(string what, int writes = 1) => TooLate(what, writes, Left);

    private string? TooLate(string what, int writes, TimeSpan left)
    {
        var needed = TimeSpan.FromTicks(Math.Min(WriteNeeds.Ticks * writes, request.Timeout.Ticks / 2));

        return left >= needed ? null : string.Create(
            CultureInfo.InvariantCulture,
            $"{what} needs {needed.TotalSeconds:0.#} s, and {Math.Floor(Math.Max(left.TotalSeconds, 0) * 10) / 10:0.#} s of the {request.Timeout.TotalSeconds} s allowed was left");
    }

    /// <summary>Runs the harness's program with the time that is left. A reading takes what it printed only when it <see cref="RunOutcome.Answered"/>.</summary>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="home">Another home folder for this call.</param>
    /// <param name="shown">The arguments as the result shows them, when they hold a variable's value.</param>
    public Task<RunOutcome> RunAsync(IReadOnlyList<string> arguments, string? home = null, IReadOnlyList<string>? shown = null)
    {
        var left = Left;

        return RecordAsync(
            shown ?? arguments,
            left > TimeSpan.Zero ? null : string.Create(CultureInfo.InvariantCulture, $"the {request.Timeout.TotalSeconds} s allowed had run out"),
            () => machine.Runner.RunAsync(Launch.Executable, [.. Launch.Leading, .. arguments], machine.Profile, Variables(home), left));
    }

    /// <summary>Runs a command that writes. Its masked arguments and what it printed go into the result.</summary>
    public async Task<string?> WriteAsync(IReadOnlyList<string> arguments, IReadOnlyList<string> shown, string doing)
    {
        var outcome = await RunAsync(arguments, shown: shown);

        if (outcome.Output.Length > 0)
        {
            _said.Add(outcome.Output);
        }

        return outcome.Succeeded ? null
            : outcome.Failure is { } failure ? $"{harness.Info.Executable} could not be started for {doing} the entry: {failure.TrimEnd('.')}."
            : $"{harness.Info.Executable} {outcome.Ending} while {doing} the entry{(outcome.Output.Length is 0 ? ". It printed nothing" : Saying(outcome.Output))}.";
    }

    /// <summary>Exchanges lines with the harness. The caller says with Say what of it may be shown.</summary>
    public Task<RunOutcome> ConverseAsync(IReadOnlyList<string> arguments, string what, Func<IConversation, CancellationToken, Task> talk)
    {
        var left = Left;

        return RecordAsync(arguments, TooLate(what, 1, left), () => machine.Converser.ConverseAsync(Launch.Executable, [.. Launch.Leading, .. arguments], machine.Profile, Launch.Variables, left, talk));
    }

    public void Say(IEnumerable<string> lines) => _said.AddRange(lines);

    /// <summary>An object made once in this call, for what a harness reads in one step and needs in the next.</summary>
    public T Once<T>(Func<T> read) where T : class => (T)(_once ??= read());

    public string Redact(string text) => Redaction.Apply(text, request.Environment.Select(pair => pair.Value));

    /// <summary>Output as a clause for a message. Redacted before it is cut, so that no part of a value is left.</summary>
    public string Saying(string words)
    {
        var said = string.Join(' ', Redact(words).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).TrimEnd('.');

        return said.Length is 0 ? string.Empty : ", saying: " + (said.Length <= 300 ? said : said[..300] + " (cut)");
    }

    public EntryView View(Reading reading)
    {
        if (reading.IsUnknown || reading.Unreadable is not null)
        {
            return new EntryView(reading.IsUnknown ? State.Unknown : State.Unreadable);
        }

        var resolved = Ownership.Resolve(reading.Entry?.Command, harness, machine);

        return new EntryView(Ownership.Classify(reading.Entry, request, resolved), reading.Entry, resolved);
    }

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

    /// <summary>The result of a write that was not started: the command is shown with no exit code.</summary>
    public HarnessResult NotStarted(EntryView before, IReadOnlyList<string> shown, string late)
    {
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

    private IReadOnlyDictionary<string, string> Variables(string? home) => home is null
        ? Launch.Variables
        : new Dictionary<string, string>(Launch.Variables, StringComparer.OrdinalIgnoreCase) { [harness.Info.Home.Variable] = home };

    private async Task<RunOutcome> RecordAsync(IReadOnlyList<string> shown, string? late, Func<Task<RunOutcome>> start)
    {
        RunOutcome outcome;

        // Asked for again at the first use, because the files can have changed since the search.
        late ??= Launch.Problem is { } why ? $"'{Program}', {why}" : null;

        try
        {
            outcome = late is null ? await start() : RunOutcome.NotStarted(late);
        }
        catch (Exception failure) when (failure is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            outcome = RunOutcome.NotStarted(failure.Message);
        }

        _ran.Add(new Ran(Argv(shown), outcome.ExitCode, outcome.TimedOut));

        return outcome;
    }
}
