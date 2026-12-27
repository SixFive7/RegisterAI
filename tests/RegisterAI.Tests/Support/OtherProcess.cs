// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;

namespace RegisterAI.Tests.Support;

/// <summary>A process that the tests did not start themselves: a fake harness that RegisterAI started, or what that left behind. Disposing it ends it.</summary>
internal sealed class OtherProcess : IDisposable
{
    private readonly Process _process;

    private OtherProcess(Process process) => _process = process;

    public bool Running => !_process.HasExited;

    /// <summary>Opens a process by the id it wrote down itself, and refuses one that runs another file.</summary>
    public static OtherProcess Open(int pid, string executable)
    {
        var process = Process.GetProcessById(pid);

        // From here on the id cannot come to mean another process.
        _ = process.SafeHandle;

        return string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase)
            ? new OtherProcess(process)
            : throw new InvalidOperationException($"Process {pid} does not run '{executable}'.");
    }

    /// <summary>Opens the process that a harness left behind, once that has written its file.</summary>
    public static async Task<OtherProcess> LeftBehindAsync(string file, string executable) =>
        Open((await Look.WaitAsync(file)).Pid, executable);

    /// <summary>Whether it ends within Tool.Budget.</summary>
    public async Task<bool> EndedAsync()
    {
        using var limit = new CancellationTokenSource(Tool.Budget);

        try
        {
            await _process.WaitForExitAsync(limit.Token);

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        // Until it is gone, its executable cannot be removed from the scratch folder.
        _process.WaitForExit();
        _process.Dispose();
    }
}
