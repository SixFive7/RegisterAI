// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RegisterAI;

/// <summary>What a plan makes of a file's bytes.</summary>
/// <param name="Bytes">The bytes to write, or null when nothing changes or the plan refused.</param>
/// <param name="Problem">Why the plan refused, or null.</param>
internal readonly record struct Planned(byte[]? Bytes, string? Problem)
{
    /// <summary>Nothing changes.</summary>
    public static Planned Unchanged { get; } = new(null, null);

    /// <summary>The file is of a kind the plan does not edit.</summary>
    /// <param name="problem">Why.</param>
    /// <returns>The refusal.</returns>
    public static Planned Refused(string problem) => new(null, problem);
}

/// <summary>How a write ended.</summary>
/// <param name="Written">Whether new bytes were put in place and read back as written.</param>
/// <param name="Problem">Why nothing was written, or why it does not read back; null when it was written or nothing had to change.</param>
internal readonly record struct Wrote(bool Written, string? Problem);

/// <summary>
/// A file another program writes too, read and replaced in one step: the client's own
/// lock honoured, the file read again just before it is replaced and the work started
/// over when it moved, a temporary file beside it renamed over it, through a link when the
/// file is one, and the result read back.
/// </summary>
/// <remarks>
/// <para>
/// Claude Code's own writes of <c>settings.json</c>, measured 2026-12-21 at 2.1.353 in a
/// scratch configuration folder: it creates a folder <c>settings.json.lock</c> beside the
/// file, writes <c>settings.json.tmp.&lt;pid&gt;.&lt;12 hex&gt;</c>, renames it over the file
/// and removes the folder, the lock taken about 7 ms before the temporary file appears.
/// With the folder already there and its time kept fresh, it waited about half a second
/// and then wrote without the lock; a folder 3 or 8 seconds old was left in place and
/// written past, and one 12, 20 or 40 seconds old was removed and taken over. This writer
/// does the same: it takes the folder when it can, waits a little longer than Claude Code
/// does for one that is held, takes over one older than ten seconds, and writes without it
/// once the wait is over, because the client itself does.
/// </para>
/// <para>
/// A rename over the file breaks a hard link to it, as Claude Code's own write does,
/// measured the same day: the other name keeps the old text.
/// </para>
/// </remarks>
internal static partial class SettingsFile
{
    private const int AlreadyExists = 183;

    /// <summary>How often a plan is made again because the file moved while it was being written.</summary>
    public const int Attempts = 5;

    /// <summary>How long a lock somebody else holds is waited for.</summary>
    public static TimeSpan LockWait { get; } = TimeSpan.FromSeconds(2);

    /// <summary>The age at which a lock somebody else left is taken over.</summary>
    public static TimeSpan LockStale { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan Pause { get; } = TimeSpan.FromMilliseconds(50);

    /// <summary>A file's bytes, read while other programs may hold it open, or null when it does not exist.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The bytes, or null.</returns>
    /// <exception cref="IOException">The file exists and could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    public static byte[]? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();

            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Makes a file what a plan makes of it, in one step, within a budget.</summary>
    /// <param name="path">The file.</param>
    /// <param name="plan">What the file's current bytes, or null for none, become.</param>
    /// <param name="budget">The time there is.</param>
    /// <param name="locked">Whether the file's client takes the lock folder beside it, as Claude Code does for its user settings.</param>
    /// <param name="lockWait">How long a held lock is waited for; <see cref="LockWait"/> when null.</param>
    /// <returns>How it ended.</returns>
    public static async Task<Wrote> WriteAsync(string path, Func<byte[]?, Planned> plan, TimeSpan budget, bool locked = true, TimeSpan? lockWait = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var clock = Stopwatch.StartNew();

        try
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var current = Read(path);
                var planned = plan(current);

                if (planned.Problem is not null || planned.Bytes is null)
                {
                    return new Wrote(false, planned.Problem);
                }

                _ = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

                var held = locked && await TakeLockAsync(path + ".lock", Min(lockWait ?? LockWait, budget - clock.Elapsed)).ConfigureAwait(false);

                try
                {
                    if (!Same(Read(path), current))
                    {
                        continue;
                    }

                    var target = Target(path);
                    var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(target)}.registerai-{Environment.ProcessId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}.tmp"));

                    // Write-through puts every write on the disk before it returns, which a
                    // flush of the stream cannot ask for.
                    var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.Asynchronous);

                    await using (stream.ConfigureAwait(false))
                    {
                        await stream.WriteAsync(planned.Bytes).ConfigureAwait(false);
                        await stream.FlushAsync().ConfigureAwait(false);
                    }

                    if (!Same(Read(path), current))
                    {
                        File.Delete(temporary);
                        continue;
                    }

                    var moved = await MoveAsync(temporary, target, budget - clock.Elapsed).ConfigureAwait(false);

                    if (moved is not null)
                    {
                        File.Delete(temporary);
                        return new Wrote(false, $"'{target}' could not be replaced: {moved}");
                    }
                }
                finally
                {
                    if (held)
                    {
                        Release(path + ".lock");
                    }
                }

                return Same(Read(path), planned.Bytes)
                    ? new Wrote(true, null)
                    : new Wrote(true, $"'{path}' changed again right after it was written");
            }

            return new Wrote(false, $"'{path}' kept changing while it was being written, {Attempts} times");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new Wrote(false, $"'{path}' could not be written: {failure.Message}");
        }
    }

    /// <summary>
    /// Takes the client's lock: a folder made beside the file, which only one maker gets.
    /// A held lock is waited for, an old one is taken over, and after the wait the write
    /// goes on without it, as the client's own does.
    /// </summary>
    /// <returns>Whether this run holds the lock and has to remove it.</returns>
    private static async Task<bool> TakeLockAsync(string folder, TimeSpan wait)
    {
        var clock = Stopwatch.StartNew();

        while (true)
        {
            if (CreateDirectoryW(folder, 0))
            {
                return true;
            }

            if (Marshal.GetLastPInvokeError() is not AlreadyExists)
            {
                return false;
            }

            try
            {
                // A folder that has not moved for longer than the client allows is left
                // behind by a write that never finished.
                if (Directory.Exists(folder) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > LockStale)
                {
                    Directory.Delete(folder);
                    continue;
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Taken over or refilled by somebody else meanwhile: it counts as held.
            }

            if (clock.Elapsed >= wait)
            {
                return false;
            }

            await Task.Delay(Pause).ConfigureAwait(false);
        }
    }

    private static void Release(string folder)
    {
        try
        {
            Directory.Delete(folder);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Taken over by the client after the stale time: it is the client's now.
        }
    }

    /// <summary>Renames the temporary file over the file, again while another program holds it for a moment.</summary>
    /// <returns>Why it could not be done, or null.</returns>
    private static async Task<string?> MoveAsync(string temporary, string target, TimeSpan budget)
    {
        var clock = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                File.Move(temporary, target, overwrite: true);
                return null;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                if (clock.Elapsed + Pause >= budget || clock.Elapsed >= LockWait)
                {
                    return failure.Message;
                }
            }

            await Task.Delay(Pause).ConfigureAwait(false);
        }
    }

    /// <summary>The file a write lands in: the last target of a link, or the file itself.</summary>
    private static string Target(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
        {
            return path;
        }
    }

    private static bool Same(byte[]? left, byte[]? right) =>
        left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDirectoryW(string path, nint securityAttributes);
}
