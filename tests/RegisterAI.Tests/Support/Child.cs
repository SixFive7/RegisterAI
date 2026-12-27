// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;

namespace RegisterAI.Tests.Support;

/// <summary>How a child process ended. The exit code is -1 when it was killed for running too long.</summary>
internal sealed record ChildResult(int ExitCode, byte[] OutputBytes, string Error, bool TimedOut)
{
    /// <summary>Its stdout. Bytes that are not UTF-8 throw.</summary>
    public string Output => Child.Utf8.GetString(OutputBytes);

    public string Said => (Output + Error).Trim();
}

/// <summary>Starts a program as every test does: without a window, and with its streams in UTF-8.</summary>
internal static class Child
{
    public static UTF8Encoding Utf8 { get; } = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Runs a program to its end, or kills it when the budget is over. A variable with the value null is taken away. With
    /// holdInputOpen its stdin stays open, so that a program that reads it waits. With closeOutput nobody reads its stdout.
    /// </summary>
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

/// <summary>A program that was started. Disposing it ends it.</summary>
internal sealed class RunningChild : IDisposable
{
    private readonly Process _process;
    private readonly bool _holdInputOpen;
    private readonly Task<byte[]> _output;
    private readonly Task<string> _error;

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

    /// <summary>Waits until it ends, or kills it when the budget is over.</summary>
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

        // A process it started can keep the pipes open, so reading them has a limit too.
        var bytes = await _output.WaitAsync(budget);
        var said = await _error.WaitAsync(budget);

        return new ChildResult(timedOut ? -1 : _process.ExitCode, bytes, said, timedOut);
    }

    public async Task KillAsync()
    {
        _process.Kill();
        await _process.WaitForExitAsync();
    }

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
