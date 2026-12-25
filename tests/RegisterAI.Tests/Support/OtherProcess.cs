// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;

namespace RegisterAI.Tests.Support;

/// <summary>
/// A process this suite did not start itself: a fake harness RegisterAI started, or the
/// stand-in that harness left behind. It is held by its handle from the moment it is
/// opened, and disposing it ends it.
/// </summary>
internal sealed class OtherProcess : IDisposable
{
    private readonly Process _process;

    private OtherProcess(Process process) => _process = process;

    /// <summary>Whether it is still there.</summary>
    public bool Running => !_process.HasExited;

    /// <summary>Opens a process by the id it wrote down itself, and refuses one that runs another file.</summary>
    /// <param name="pid">Its process id.</param>
    /// <param name="executable">The file it runs, a copy in the test's own scratch folder.</param>
    /// <returns>The process.</returns>
    public static OtherProcess Open(int pid, string executable)
    {
        var process = Process.GetProcessById(pid);

        // The handle first: from here on the id cannot come to mean another process.
        _ = process.SafeHandle;

        return string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase)
            ? new OtherProcess(process)
            : throw new InvalidOperationException($"Process {pid} does not run '{executable}'.");
    }

    /// <summary>Opens the stand-in a harness left behind, once it has written its file.</summary>
    /// <param name="file">The file <c>FAKEHARNESS_STARTS</c> named.</param>
    /// <param name="executable">The fake harness it runs as.</param>
    /// <returns>The process.</returns>
    public static async Task<OtherProcess> LeftBehindAsync(string file, string executable)
    {
        using var limit = new CancellationTokenSource(Tool.Budget);

        while (!File.Exists(file))
        {
            await Task.Delay(50, limit.Token);
        }

        return Open((await Look.ReadAsync(file)).Single().Pid, executable);
    }

    /// <summary>Waits for it to end by itself or by somebody else's hand.</summary>
    /// <returns>Whether it ended before the suite's budget for one run was over, which is there to catch a process that never ends.</returns>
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

    /// <inheritdoc/>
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
