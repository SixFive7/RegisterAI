// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;

namespace RegisterAI.Tests.Support;

/// <summary>What a child process did.</summary>
/// <param name="ExitCode">Its exit code, or -1 when it was killed for running too long.</param>
/// <param name="OutputBytes">Everything it wrote to stdout, as bytes.</param>
/// <param name="Error">Everything it wrote to stderr, decoded as UTF-8.</param>
/// <param name="TimedOut">Whether it ran past its budget and was killed.</param>
internal sealed record ChildResult(int ExitCode, byte[] OutputBytes, string Error, bool TimedOut)
{
    /// <summary>stdout decoded as UTF-8, which fails on bytes that are not UTF-8.</summary>
    public string Output => Child.Utf8.GetString(OutputBytes);

    /// <summary>What it wrote to both.</summary>
    public string Said => (Output + Error).Trim();
}

/// <summary>Starts a program the way the suite always does: no window, UTF-8, a budget.</summary>
internal static class Child
{
    /// <summary>Strict UTF-8 with no byte order mark.</summary>
    public static UTF8Encoding Utf8 { get; } = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Runs a program to completion, or kills it when the budget runs out.</summary>
    /// <param name="executable">The program, absolute or found on PATH.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="budget">How long it may run.</param>
    /// <param name="workingDirectory">Where it runs, or the repository root.</param>
    /// <param name="environment">Variables to set, or to remove when the value is null.</param>
    /// <param name="holdInputOpen">Whether stdin stays open until it exits, which a program that reads stdin would wait on.</param>
    /// <param name="closeOutput">Whether nobody reads its stdout: the reading end is closed as soon as it has started.</param>
    /// <returns>What it did.</returns>
    public static async Task<ChildResult> RunAsync(
        string executable,
        IEnumerable<string> arguments,
        TimeSpan budget,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        bool holdInputOpen = false,
        bool closeOutput = false)
    {
        using var running = Start(executable, arguments, workingDirectory, environment, holdInputOpen, closeOutput);

        return await running.EndAsync(budget);
    }

    /// <summary>Starts a program and returns while it runs.</summary>
    /// <param name="executable">The program, absolute or found on PATH.</param>
    /// <param name="arguments">Its arguments, passed one by one.</param>
    /// <param name="workingDirectory">Where it runs, or the repository root.</param>
    /// <param name="environment">Variables to set, or to remove when the value is null.</param>
    /// <param name="holdInputOpen">Whether stdin stays open until it exits.</param>
    /// <param name="closeOutput">Whether the reading end of its stdout is closed at once.</param>
    /// <returns>The running program.</returns>
    public static RunningChild Start(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        bool holdInputOpen = false,
        bool closeOutput = false)
    {
#pragma warning disable RS0030 // The one place a test starts a program.
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = workingDirectory ?? RepositoryTree.Root,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                _ = start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        return new RunningChild(Process.Start(start)!, holdInputOpen, closeOutput);
#pragma warning restore RS0030
    }
}

/// <summary>A program the suite started and has not seen the end of. Disposing it ends it.</summary>
internal sealed class RunningChild : IDisposable
{
    private readonly Process _process;
    private readonly bool _holdInputOpen;
    private readonly Task<byte[]> _output;
    private readonly Task<string> _error;

    /// <summary>Takes over a process that was just started with its three streams redirected.</summary>
    /// <param name="process">The process.</param>
    /// <param name="holdInputOpen">Whether stdin stays open until it exits.</param>
    /// <param name="closeOutput">Whether the reading end of its stdout is closed at once.</param>
    public RunningChild(Process process, bool holdInputOpen, bool closeOutput = false)
    {
        _process = process;
        _holdInputOpen = holdInputOpen;

        if (!holdInputOpen)
        {
            process.StandardInput.Close();
        }

        if (closeOutput)
        {
            process.StandardOutput.Close();
        }

        _output = closeOutput ? Task.FromResult<byte[]>([]) : ReadAllAsync(process.StandardOutput.BaseStream);
        _error = process.StandardError.ReadToEndAsync();
    }

    public int Id => _process.Id;

    /// <summary>Waits for it to end, or kills it when the budget runs out.</summary>
    /// <param name="budget">How long it may still run.</param>
    /// <returns>What it did.</returns>
    public async Task<ChildResult> EndAsync(TimeSpan budget)
    {
        var timedOut = false;

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                await _process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                await KillAsync();
            }
        }

        if (_holdInputOpen)
        {
            _process.StandardInput.Close();
        }

        // A grandchild that kept the pipes open would hold these forever; the
        // budget bounds them too.
        var bytes = await _output.WaitAsync(budget);
        var said = await _error.WaitAsync(budget);

        return new ChildResult(timedOut ? -1 : _process.ExitCode, bytes, said, timedOut);
    }

    /// <summary>Ends it from outside, the way a person or a program that gave up on it would.</summary>
    /// <returns>When it is gone.</returns>
    public async Task KillAsync()
    {
        _process.Kill();
        await _process.WaitForExitAsync();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        _process.WaitForExit();
        _process.Dispose();
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);

        return buffer.ToArray();
    }
}
