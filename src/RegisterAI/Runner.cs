// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>What one harness invocation did.</summary>
/// <param name="ExitCode">The exit code, or null when it did not run to an exit.</param>
/// <param name="Output">What it said: both streams, each trimmed, standard output first. For a conversation, whose output the talk reads, its standard error alone.</param>
/// <param name="TimedOut">Whether it ran past its budget and was stopped.</param>
/// <param name="Failure">Why it could not be started, when that is what happened.</param>
internal sealed record RunOutcome(int? ExitCode, string Output, bool TimedOut, string? Failure)
{
    /// <summary>
    /// Its standard output alone, trimmed: the only text a reading parses, so that what a
    /// harness writes to its standard error never makes its answer unreadable. Empty for a
    /// conversation, whose output the talk reads, and for a harness that did not start.
    /// </summary>
    public required string Printed { get; init; }

    /// <summary>
    /// What it said beside its standard output. A reading that fails repeats this alone: what
    /// it was to read can hold the variables of every server with their values.
    /// </summary>
    public string Beside => Output.StartsWith(Printed, StringComparison.Ordinal) ? Output[Printed.Length..].TrimStart() : string.Empty;

    /// <summary>
    /// Whether its standard output was not UTF-8, which makes it a command that failed
    /// whatever its exit code: what it printed cannot be read as it was meant. Its standard
    /// error decides nothing. Each byte that is not UTF-8 is U+FFFD in <see cref="Output"/>,
    /// from either stream.
    /// </summary>
    public bool NotUtf8 { get; init; }

    /// <summary>
    /// Whether its standard output could not be read to its end, because a process it started
    /// still holds it. What it was started to write is written all the same;
    /// <see cref="Output"/> says why nothing it printed is there.
    /// </summary>
    public bool Held { get; init; }

    /// <summary>Whether it ran to completion, printed UTF-8 and exited zero.</summary>
    public bool Succeeded => !TimedOut && Failure is null && !NotUtf8 && ExitCode is 0;

    /// <summary>Whether it succeeded and <see cref="Printed"/> is all it printed, which is what a reading needs.</summary>
    public bool Answered => Succeeded && !Held;

    /// <summary>One clause saying how it ended, for an error sentence.</summary>
    public string Ending => this switch
    {
        { TimedOut: true } => "did not finish in time and was stopped",
        { Failure: { } failure } => "could not be started: " + failure.TrimEnd('.'),
        { NotUtf8: true } => "printed output that is not UTF-8",
        _ => "exited " + ExitCode,
    };

    /// <summary>A harness that was not started, and why.</summary>
    /// <param name="failure">Why.</param>
    /// <returns>The outcome, with nothing said and no exit code.</returns>
    public static RunOutcome NotStarted(string? failure) => new(null, string.Empty, false, failure) { Printed = string.Empty };
}

/// <summary>Starts a harness and waits for it within a budget.</summary>
internal interface IRunner
{
    /// <summary>Runs a harness to completion, or stops it when the budget runs out.</summary>
    /// <param name="executable">The harness, a full path.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="environment">Variables to set on top of this process's own.</param>
    /// <param name="budget">How long it may run.</param>
    /// <returns>What it did. Never throws for a harness that fails.</returns>
    Task<RunOutcome> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, TimeSpan budget);
}

/// <summary>
/// The real runner: a <see cref="HarnessProcess"/> whose input is ended at once and whose
/// output is read to its end.
/// </summary>
internal sealed class ProcessRunner : IRunner
{
    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget)
    {
        using var harness = HarnessProcess.Start(executable, arguments, workingDirectory, environment, out var failure);

        if (harness is null)
        {
            return RunOutcome.NotStarted(failure);
        }

        // A harness that asks a question gets end of input at once.
        harness.Input.Close();

        var output = harness.ReadOutputAsync();
        var error = harness.ReadErrorAsync();
        int? exitCode = null;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                exitCode = await harness.EndAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await harness.StopAsync().ConfigureAwait(false);
            }
        }

        var said = await HarnessProcess.CollectAsync(output, error).ConfigureAwait(false);

        // The output alone, which has come to its end also when a process the harness left
        // behind holds only its error.
        var printed = output.IsCompletedSuccessfully ? (await output.ConfigureAwait(false)).Trim() : string.Empty;

        return new RunOutcome(exitCode, said, exitCode is null, null) { Printed = printed, NotUtf8 = !harness.OutputIsUtf8, Held = !output.IsCompleted };
    }
}
