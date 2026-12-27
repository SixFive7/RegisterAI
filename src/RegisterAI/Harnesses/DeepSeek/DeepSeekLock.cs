// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// The harness's own lock: a file with the number of the process that holds it. One that was left behind is claimed
/// first, under a name made from its content, so that no writer deletes the lock another has just taken.
/// </summary>
internal sealed class DeepSeekLock : IDisposable
{
    private readonly string _path;

    private DeepSeekLock(string path)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);

        file.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}\n")));
        _path = path;
    }

    public static async Task<IDisposable?> TakeAsync(string path, TimeSpan wait)
    {
        for (var clock = Stopwatch.StartNew(); ; await Task.Delay(TimeSpan.FromMilliseconds(50)))
        {
            try
            {
                return new DeepSeekLock(path);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException && (Path.Exists(path) || clock.Elapsed < wait))
            {
                // Another writer has the lock, or the folder cannot be written yet.
            }

            RemoveAbandoned(path);

            if (clock.Elapsed >= wait && Path.Exists(path))
            {
                return null;
            }
        }
    }

    /// <summary>Gives the lock back. One that cannot be deleted counts as left behind once this process has ended.</summary>
    public void Dispose()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another program has it open.
        }
    }

    private static void RemoveAbandoned(string path)
    {
        try
        {
            if (Abandoned(path) is { } held)
            {
                using var claim = new DeepSeekLock(path + ".takeover-" + Convert.ToHexStringLower(SHA256.HashData(held))[..16]);

                // Looked at again under the claim: another writer can have replaced the lock.
                if (held.AsSpan().SequenceEqual(Abandoned(path)))
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another writer was first.
        }
    }

    /// <summary>The content of a lock whose process has ended, or null. One without a whole number and a line end is still being written.</summary>
    private static byte[]? Abandoned(string path) =>
        SettingsFile.Read(path) is [.. var number, (byte)'\n'] held && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var process)
            && process > 0 && SettingsFile.Ended((uint)process, DateTime.MaxValue) ? held : null;
}
