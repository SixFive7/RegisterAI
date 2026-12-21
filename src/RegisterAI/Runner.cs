// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>What one client invocation did.</summary>
/// <param name="ExitCode">The exit code, or null when it did not run to an exit.</param>
/// <param name="Output">Both streams, interleaved as read, trimmed.</param>
/// <param name="TimedOut">Whether it ran past its budget and was stopped.</param>
/// <param name="Failure">Why it could not be started, when that is what happened.</param>
internal sealed record RunOutcome(int? ExitCode, string Output, bool TimedOut, string? Failure)
{
    /// <summary>
    /// Whether what it printed was not UTF-8, which makes it a command that failed whatever
    /// its exit code: what it said cannot be read as it was meant. Each byte that is not
    /// UTF-8 is U+FFFD in <see cref="Output"/>.
    /// </summary>
    public bool NotUtf8 { get; init; }

    /// <summary>Whether it ran to completion, printed UTF-8 and exited zero.</summary>
    public bool Succeeded => !TimedOut && Failure is null && !NotUtf8 && ExitCode is 0;

    /// <summary>One clause saying how it ended, for an error sentence.</summary>
    public string Ending => this switch
    {
        { TimedOut: true } => "did not finish in time and was stopped",
        { Failure: { } failure } => "could not be started: " + failure,
        { NotUtf8: true } => "printed output that is not UTF-8",
        _ => "exited " + ExitCode,
    };
}

/// <summary>Starts a client and waits for it within a budget.</summary>
internal interface IRunner
{
    /// <summary>Runs a client to completion, or stops it when the budget runs out.</summary>
    /// <param name="executable">The client, a full path.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="workingDirectory">Where it runs. For Claude Code's project scope this decides which folder is written.</param>
    /// <param name="environment">Variables to set on top of this process's own. For Codex's project scope this decides which configuration is written.</param>
    /// <param name="budget">How long it may run.</param>
    /// <returns>What it did. Never throws for a client that fails.</returns>
    Task<RunOutcome> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, TimeSpan budget);
}

/// <summary>
/// The real runner: a <see cref="ClientProcess"/> whose input is ended at once and whose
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
        using var client = ClientProcess.Start(executable, arguments, workingDirectory, environment, out var failure);

        if (client is null)
        {
            return new RunOutcome(null, string.Empty, false, failure);
        }

        // A client that asks a question gets end of input at once.
        client.Input.Close();

        var output = client.Output.ReadToEndAsync();
        var error = client.Error.ReadToEndAsync();
        int? exitCode = null;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                exitCode = await client.EndAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await client.StopAsync().ConfigureAwait(false);
            }
        }

        var said = await ClientProcess.CollectAsync(output, error).ConfigureAwait(false);

        return new RunOutcome(exitCode, said, exitCode is null, null) { NotUtf8 = !client.PrintedUtf8 };
    }
}
