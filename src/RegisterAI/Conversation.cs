// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

internal interface IConversation
{
    /// <summary>Sends one line. False when the harness has closed its input.</summary>
    Task<bool> SendAsync(string line, CancellationToken cancellationToken);

    /// <summary>The next line, or null at the end.</summary>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}

internal interface IConverser
{
    /// <summary>Starts the harness and exchanges lines with it. The budget covers its exit too, and Output holds stderr alone.</summary>
    Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk);
}

internal sealed class ProcessConverser : IConverser
{
    public async Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk)
    {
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
                // Bound the wait even if the callback ignores cancellation.
                talking = talk(conversation, limit.Token);
                await talking.WaitAsync(limit.Token);
                conversation.End();

                // Keep reading after the last reply so a full pipe cannot block exit.
                draining = conversation.DrainAsync();
                exitCode = await harness.EndAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                await harness.StopAsync();
            }
        }

        // Begun before the waits below, because a program the harness left can hold both pipes.
        var said = HarnessProcess.CollectAsync(error);

        await Settle(talking);
        await Settle(draining);

        return new RunOutcome(exitCode, await said, exitCode is null, null) { Printed = string.Empty, NotUtf8 = !harness.OutputIsUtf8 };
    }

    /// <summary>Ends what still reads or writes a pipe once the process is gone, within a bounded wait.</summary>
    private static async Task Settle(Task? pending)
    {
        if (pending is null || pending.IsCompleted)
        {
            return;
        }

        try
        {
            await pending.WaitAsync(HarnessProcess.AfterTheEnd);
        }
        catch (Exception failure) when (failure is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The outcome already records the timeout.
        }
    }

    /// <summary>Ends the conversation at the first line that is not UTF-8, so that a later line is never taken for its answer.</summary>
    private sealed class PipeConversation(HarnessProcess harness) : IConversation
    {
        public async Task<bool> SendAsync(string line, CancellationToken cancellationToken)
        {
            try
            {
                await harness.Input.WriteAsync((line + "\n").AsMemory(), cancellationToken);
                await harness.Input.FlushAsync(cancellationToken);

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
                return await harness.ReadLineAsync(cancellationToken);
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                return null;
            }
        }

        public void End()
        {
            try
            {
                harness.Input.Close();
            }
            catch (IOException)
            {
                // The harness closed its end first.
            }
        }

        public async Task DrainAsync()
        {
            try
            {
                await harness.DrainAsync();
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                // The harness has already gone.
            }
        }
    }
}
