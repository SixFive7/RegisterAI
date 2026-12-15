// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.ComponentModel;
using System.Diagnostics;

namespace RegisterAI;

/// <summary>Lines to and from a client that is talked to over its standard input and output.</summary>
internal interface IConversation
{
    /// <summary>Writes one line to the client's standard input.</summary>
    /// <param name="line">The line, without its line feed.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>Whether it was written; false when the client has closed its input.</returns>
    Task<bool> SendAsync(string line, CancellationToken cancellationToken);

    /// <summary>The client's next line of standard output.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The line, or null when the client has closed its output.</returns>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}

/// <summary>Starts a client that is talked to line by line, and waits for it within a budget.</summary>
internal interface IConverser
{
    /// <summary>
    /// Starts a client, hands its standard input and output to <paramref name="talk"/>,
    /// then ends its input and waits for it to exit, or stops it when the budget runs out.
    /// </summary>
    /// <param name="executable">The client, a full path.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="environment">Variables to set on top of this process's own.</param>
    /// <param name="budget">How long the whole conversation may take.</param>
    /// <param name="talk">What is said; it gets a token that ends with the budget.</param>
    /// <returns>How it ended, with what it wrote to stderr as the output. Never throws for a client that fails.</returns>
    Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk);
}

/// <summary>
/// The real converser. The client is started and stopped the way
/// <see cref="ProcessRunner"/> starts and stops one, directly and never through a shell;
/// a change to how one of the two does it belongs in both.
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
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(talk);

        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // A byte order mark in front of the first line would make it unreadable JSON.
            StandardInputEncoding = Terminal.Utf8,
            StandardOutputEncoding = Terminal.Utf8,
            StandardErrorEncoding = Terminal.Utf8,
            WorkingDirectory = workingDirectory,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };

        try
        {
            _ = process.Start();
        }
        catch (Exception failure) when (failure is Win32Exception or InvalidOperationException)
        {
            return new RunOutcome(null, string.Empty, false, failure.Message);
        }

        var error = process.StandardError.ReadToEndAsync();
        var conversation = new PipeConversation(process.StandardInput, process.StandardOutput);
        var timedOut = false;
        Task? talking = null;
        Task? draining = null;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                // The talk's reads and writes take the token, and a read from the pipe
                // ends with it: measured 2026-12-15, an app-server that never answered
                // was stopped at the budget with this wait taken out. The wait holds the
                // budget over a talk that does not take its token as well.
                talking = talk(conversation, limit.Token);
                await talking.WaitAsync(limit.Token).ConfigureAwait(false);
                conversation.End();

                // Whatever it says after the last answer is read and dropped, so a full
                // pipe never holds it up on its way out.
                draining = conversation.DrainAsync();
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                Stop(process);
            }
        }

        await Settle(talking).ConfigureAwait(false);
        await Settle(draining).ConfigureAwait(false);

        var said = await Collect(error).ConfigureAwait(false);

        return timedOut
            ? new RunOutcome(null, said, true, null)
            : new RunOutcome(process.ExitCode, said, false, null);
    }

    /// <summary>Lets a talk or a drain that was cut off end, now that the client is gone, without its ending mattering.</summary>
    private static async Task Settle(Task? pending)
    {
        if (pending is null || pending.IsCompleted)
        {
            return;
        }

        try
        {
            await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Cut off by the budget: the outcome already says so.
        }
    }

    /// <summary>What the client wrote to stderr. A child of the client that kept the pipe open would hold it forever, so the wait is bounded.</summary>
    private static async Task<string> Collect(Task<string> error)
    {
        try
        {
            return (await error.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Trim();
        }
        catch (TimeoutException)
        {
            return string.Empty;
        }
    }

    /// <summary>Stops the process this converser started, and nothing else.</summary>
    private static void Stop(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit();
        }
        catch (Exception failure) when (failure is InvalidOperationException or Win32Exception)
        {
            // It exited between the timeout and the kill.
        }
    }

    /// <summary>The two pipes of a started client, as lines.</summary>
    private sealed class PipeConversation(StreamWriter input, StreamReader output) : IConversation
    {
        public async Task<bool> SendAsync(string line, CancellationToken cancellationToken)
        {
            try
            {
                await input.WriteAsync((line + "\n").AsMemory(), cancellationToken).ConfigureAwait(false);
                await input.FlushAsync(cancellationToken).ConfigureAwait(false);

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
                return await output.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                return null;
            }
        }

        /// <summary>Ends the client's input, which is how it learns the conversation is over.</summary>
        public void End()
        {
            try
            {
                input.Close();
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
                _ = await output.ReadToEndAsync().ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException)
            {
                // Gone with the client.
            }
        }
    }
}
