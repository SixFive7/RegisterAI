// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// The lock DeepSeek Harness takes before it writes one of its files, as its own package
/// <c>dsh-atomic-write</c> does it at 0.3.0-rc.4: a file beside it that only one writer can
/// create, with that writer's process id and a line feed. A lock whose process is gone is
/// removed under a claim, a file named for what the lock holds, so that of two writers that
/// find it neither removes the lock the other has just made.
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

    /// <summary>Takes the lock at a path, or gives null when it is still held after the wait.</summary>
    public static async Task<IDisposable?> TakeAsync(string path, TimeSpan wait)
    {
        for (var clock = Stopwatch.StartNew(); ; await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false))
        {
            try
            {
                return new DeepSeekLock(path);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException && (Path.Exists(path) || clock.Elapsed < wait))
            {
                // Held, or on its way out. Without a lock at the end, the folder cannot be written, and that is thrown.
            }

            RemoveAbandoned(path);

            if (clock.Elapsed >= wait && Path.Exists(path))
            {
                return null;
            }
        }
    }

    /// <summary>Lets go of the lock. One that cannot be removed names this process, so the next writer removes it.</summary>
    public void Dispose()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another program has it open for a moment.
        }
    }

    private static void RemoveAbandoned(string path)
    {
        try
        {
            if (Abandoned(path) is { } held)
            {
                using var claim = new DeepSeekLock(path + ".takeover-" + Convert.ToHexStringLower(SHA256.HashData(held))[..16]);

                // Between the two readings another writer may have taken it over.
                if (held.AsSpan().SequenceEqual(Abandoned(path)))
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another writer was first: what is left is there for the next try.
        }
    }

    /// <summary>What a lock holds when its process is gone. Anything but a number and a line feed may be half written, and proves nothing.</summary>
    private static byte[]? Abandoned(string path) =>
        SettingsFile.Read(path) is [.. var number, (byte)'\n'] held && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var process)
            && process > 0 && SettingsFile.Ended((uint)process, DateTime.MaxValue) ? held : null;
}
