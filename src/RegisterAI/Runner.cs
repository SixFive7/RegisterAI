// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>How a command ended. Output is what it printed on both streams; after a conversation, on stderr alone.</summary>
internal sealed record RunOutcome(int? ExitCode, string Output, bool TimedOut, string? Failure)
{
    /// <summary>Its stdout, which is what a reader parses.</summary>
    public required string Printed { get; init; }

    /// <summary>Its stderr, which is all that a failed read may quote: stdout can hold every server's variables.</summary>
    public string Beside => Output.StartsWith(Printed, StringComparison.Ordinal) ? Output[Printed.Length..].TrimStart() : string.Empty;

    /// <summary>Its stdout is not UTF-8, so there is no answer, whatever the exit code.</summary>
    public bool NotUtf8 { get; init; }

    /// <summary>A program it started kept stdout open, so the output can be incomplete. A write can have worked all the same.</summary>
    public bool Held { get; init; }

    public bool Succeeded => !TimedOut && Failure is null && !NotUtf8 && ExitCode is 0;

    public bool Answered => Succeeded && !Held;

    public string Ending => this switch
    {
        { TimedOut: true } => "did not finish in time and was stopped",
        { Failure: { } failure } => "could not be started: " + failure.TrimEnd('.'),
        { NotUtf8: true } => "printed output that is not UTF-8",
        _ => "exited " + ExitCode,
    };

    public static RunOutcome NotStarted(string? failure) => new(null, string.Empty, false, failure) { Printed = string.Empty };
}

internal interface IRunner
{
    /// <summary>Runs a command and waits for it. The variables are set on top of those this process has.</summary>
    Task<RunOutcome> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, TimeSpan budget);
}

internal sealed class ProcessRunner : IRunner
{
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

        // Its input ends at once, so that it cannot wait for an answer.
        harness.Input.Close();

        var output = harness.ReadOutputAsync();
        var error = harness.ReadErrorAsync();
        int? exitCode = null;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                exitCode = await harness.EndAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                await harness.StopAsync();
            }
        }

        var said = await HarnessProcess.CollectAsync(output, error);

        // A program it started can keep stderr open after stdout has ended.
        var printed = output.IsCompletedSuccessfully ? (await output).Trim() : string.Empty;

        return new RunOutcome(exitCode, said, exitCode is null, null) { Printed = printed, NotUtf8 = !harness.OutputIsUtf8, Held = !output.IsCompleted };
    }
}
