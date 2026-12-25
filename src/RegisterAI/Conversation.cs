// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>Lines to and from a harness that is talked to over its standard input and output.</summary>
internal interface IConversation
{
    /// <summary>Writes one line to the harness's standard input.</summary>
    /// <param name="line">The line, without its line feed.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>Whether it was written; false when the harness has closed its input.</returns>
    Task<bool> SendAsync(string line, CancellationToken cancellationToken);

    /// <summary>The harness's next line of standard output.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The line, or null when the harness has closed its output.</returns>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}

/// <summary>Starts a harness that is talked to line by line, and waits for it within a budget.</summary>
internal interface IConverser
{
    /// <summary>
    /// Starts a harness, hands its standard input and output to <paramref name="talk"/>,
    /// then ends its input and waits for it to exit, or stops it when the budget runs out.
    /// </summary>
    /// <param name="executable">The harness, a full path.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="environment">Variables to set on top of this process's own.</param>
    /// <param name="budget">How long the whole conversation may take.</param>
    /// <param name="talk">What is said; it gets a token that ends with the budget.</param>
    /// <returns>How it ended, with what it wrote to stderr as the output. Never throws for a harness that fails.</returns>
    Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk);
}

/// <summary>
/// The real converser: a <see cref="HarnessProcess"/> that is talked to until the talk is
/// over, and whose input is ended then.
/// </summary>
internal sealed class ProcessConverser : IConverser
{
    /// <inheritdoc/>
    public async Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk)
    {
        ArgumentNullException.ThrowIfNull(talk);

        using var harness = HarnessProcess.Start(executable, arguments, workingDirectory, environment, out var failure);

        if (harness is null)
        {
            return RunOutcome.NotStarted(failure);
        }

        var error = harness.ReadErrorAsync();
        var conversation = new PipeConversation(harness);
        int? exitCode = null;
        Task? talking = null;
        Task? draining = null;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                // The talk's reads and writes take the token, and a read from the pipe
                // ends with it. The wait holds the budget over a talk that does not
                // take its token as well.
                talking = talk(conversation, limit.Token);
                await talking.WaitAsync(limit.Token).ConfigureAwait(false);
                conversation.End();

                // Whatever it says after the last answer is read and dropped, so a full
                // pipe never holds it up on its way out.
                draining = conversation.DrainAsync();
                exitCode = await harness.EndAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await harness.StopAsync().ConfigureAwait(false);
            }
        }

        await Settle(talking).ConfigureAwait(false);
        await Settle(draining).ConfigureAwait(false);

        var said = await HarnessProcess.CollectAsync(error).ConfigureAwait(false);

        return new RunOutcome(exitCode, said, exitCode is null, null) { Printed = string.Empty, NotUtf8 = !harness.OutputIsUtf8 };
    }

    /// <summary>Lets a talk or a drain that was cut off end, now that the harness is gone, without its ending mattering.</summary>
    private static async Task Settle(Task? pending)
    {
        if (pending is null || pending.IsCompleted)
        {
            return;
        }

        try
        {
            await pending.WaitAsync(HarnessProcess.AfterTheEnd).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Cut off by the budget: the outcome already says so.
        }
    }

    /// <summary>
    /// The two pipes of a started harness, as lines. Its output ends, as far as the talk is
    /// concerned, at the first line that is not UTF-8: an answer in it cannot be read as it
    /// was sent, and what the outcome says about it is the failure.
    /// </summary>
    private sealed class PipeConversation(HarnessProcess harness) : IConversation
    {
        public async Task<bool> SendAsync(string line, CancellationToken cancellationToken)
        {
            try
            {
                await harness.Input.WriteAsync((line + "\n").AsMemory(), cancellationToken).ConfigureAwait(false);
                await harness.Input.FlushAsync(cancellationToken).ConfigureAwait(false);

                return true;
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                return false;
            }
        }

        public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await harness.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                return null;
            }
        }

        /// <summary>Ends the harness's input, which is how it learns the conversation is over.</summary>
        public void End()
        {
            try
            {
                harness.Input.Close();
            }
            catch (IOException)
            {
                // It closed its end first.
            }
        }

        public async Task DrainAsync()
        {
            try
            {
                await harness.DrainAsync().ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                // Gone with the harness.
            }
        }
    }
}
