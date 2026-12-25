// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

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
/// A file another program writes too, read and replaced in one step: that program's own
/// lock honoured, the file read again just before it is replaced and the work started
/// over when it moved, a temporary file beside it renamed over it, through a link when the
/// file is one, and the result read back.
/// </summary>
/// <remarks>
/// The lock is a folder beside the file, <c>&lt;file&gt;.lock</c>. This writer takes it when it
/// can, waits for one that is held, takes over one older than ten seconds, and writes without
/// it once the wait is over, because a harness with this lock does so itself; what was measured
/// of one is in its folder. A rename over the file breaks a hard link to it: the other name
/// keeps the old text.
/// </remarks>
internal static partial class SettingsFile
{
    private const int AlreadyExists = 183;
    private const int InvalidParameter = 87;
    private const uint QueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;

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
    /// <param name="lockWait">How long a held lock is waited for; <see cref="LockWait"/> when null.</param>
    /// <param name="takeLock">Takes the lock of a harness that has another kind, given its path and how long to wait, and gives what lets go of it, or null when it is still held, and then nothing is written. A folder when null.</param>
    /// <returns>How it ended.</returns>
    public static async Task<Wrote> WriteAsync(string path, Func<byte[]?, Planned> plan, TimeSpan budget, TimeSpan? lockWait = null, Func<string, TimeSpan, Task<IDisposable?>>? takeLock = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var clock = Stopwatch.StartNew();

        try
        {
            RemoveLeftovers(Target(path));

            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var current = Read(path);
                var planned = plan(current);

                if (planned.Problem is not null || planned.Bytes is null)
                {
                    return new Wrote(false, planned.Problem);
                }

                _ = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

                var wait = Min(lockWait ?? LockWait, budget - clock.Elapsed);
                using var other = takeLock is null ? null : await takeLock(path + ".lock", wait).ConfigureAwait(false);

                if (takeLock is not null && other is null)
                {
                    return new Wrote(false, $"'{path}' was not written: another program is writing it, or left its lock '{path}.lock' behind");
                }

                var held = takeLock is null && await TakeLockAsync(path + ".lock", wait).ConfigureAwait(false);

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

                    var moved = await MoveAsync(temporary, target, path, current, budget - clock.Elapsed).ConfigureAwait(false);

                    if (!moved.Done)
                    {
                        File.Delete(temporary);

                        if (moved.Changed)
                        {
                            continue;
                        }

                        return new Wrote(false, $"'{target}' could not be replaced: {Clause(moved.Problem)}");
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
            return new Wrote(false, $"'{path}' could not be written: {Clause(failure.Message)}");
        }
    }

    /// <summary>
    /// Removes the temporary files a run left beside the file when it was ended before its
    /// rename: those named for a process that has ended, and those named for a process that
    /// started after the file was made, which got the number once the run that made the
    /// file was gone. One named for a process that may still be writing it stays, as does a
    /// link, and one that cannot be removed is left for the next write.
    /// </summary>
    private static void RemoveLeftovers(string target)
    {
        var name = Path.GetFileName(target);

        try
        {
            foreach (var leftover in Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(target))!, name + ".registerai-*.tmp"))
            {
                try
                {
                    var tail = TemporaryTail().Match(Path.GetFileName(leftover)[name.Length..]);

                    if (tail.Success && uint.TryParse(tail.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                        && !File.GetAttributes(leftover).HasFlag(FileAttributes.ReparsePoint) && Ended(number, File.GetCreationTimeUtc(leftover)))
                    {
                        File.Delete(leftover);
                    }
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    // Held, or not ours to remove: the next write tries again.
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed holds nothing this write can remove.
        }
    }

    /// <summary>
    /// Whether the run a temporary file is named for is over: no process has the number,
    /// the one that has it has exited, or it started after the file was made. A process
    /// that may not be asked is taken to be running.
    /// </summary>
    /// <param name="number">The process id.</param>
    /// <param name="made">When the file was made; the end of time to ask for the number alone.</param>
    /// <returns>Whether it is.</returns>
    internal static bool Ended(uint number, DateTime made)
    {
        using var process = OpenProcess(QueryLimitedInformation, false, number);

        if (process.IsInvalid)
        {
            return Marshal.GetLastPInvokeError() is InvalidParameter;
        }

        return GetExitCodeProcess(process, out var code) && (code is not StillActive
            || (GetProcessTimes(process, out var created, out _, out _, out _) && DateTime.FromFileTimeUtc(created) > made));
    }

    /// <summary>
    /// Takes the harness's lock: a folder made beside the file, which only one maker gets.
    /// A held lock is waited for, an old one is taken over, and after the wait the write
    /// goes on without it, as the harness's own does.
    /// </summary>
    /// <returns>Whether this run holds the lock and has to remove it.</returns>
    private static async Task<bool> TakeLockAsync(string folder, TimeSpan wait)
    {
        var clock = Stopwatch.StartNew();
        var whole = Long(folder);

        while (true)
        {
            if (CreateDirectoryW(whole, 0))
            {
                return true;
            }

            if (Marshal.GetLastPInvokeError() is not AlreadyExists)
            {
                return false;
            }

            try
            {
                // A folder that has not moved for longer than the harness allows is left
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

    /// <summary>
    /// A path in the form Windows takes past its old limit of 260 characters, which the
    /// operating system's own calls need where .NET's calls do not: <c>\\?\</c> before a full
    /// path, and <c>\\?\UNC\</c> in place of the two backslashes of a share's.
    /// </summary>
    private static string Long(string path)
    {
        var full = Path.GetFullPath(path);

        return full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
            : @"\\?\" + full;
    }

    private static void Release(string folder)
    {
        try
        {
            Directory.Delete(folder);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Taken over by the harness after the stale time: it is the harness's now.
        }
    }

    /// <summary>
    /// Renames the temporary file over the file, again while another program holds it for a
    /// moment. Before each try after the first the file is read again: a program that held it
    /// may have saved into it in place, and a rename then would put back what the plan was
    /// made from. A file that cannot be read is not known to be unchanged, and is not renamed
    /// over until it can.
    /// </summary>
    /// <returns>Whether it was done, whether the file changed first, and why it could not be done.</returns>
    private static async Task<Move> MoveAsync(string temporary, string target, string path, byte[]? current, TimeSpan budget)
    {
        var clock = Stopwatch.StartNew();
        var unchanged = true;
        string? problem = null;

        while (true)
        {
            if (unchanged)
            {
                try
                {
                    File.Move(temporary, target, overwrite: true);
                    return new Move(true, false, null);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    problem = failure.Message;
                }
            }

            if (clock.Elapsed + Pause >= budget || clock.Elapsed >= LockWait)
            {
                return new Move(false, false, problem);
            }

            await Task.Delay(Pause).ConfigureAwait(false);

            try
            {
                if (!Same(Read(path), current))
                {
                    return new Move(false, true, null);
                }

                unchanged = true;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                problem = failure.Message;
                unchanged = false;
            }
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

    internal static bool Same(byte[]? left, byte[]? right) =>
        left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

    /// <summary>Windows' message as a clause: the sentence it goes into ends it, so its own full stop goes.</summary>
    private static string? Clause(string? message) => message?.TrimEnd().TrimEnd('.');

    /// <summary>What follows the file's name in the name of a temporary file this writer makes: the number of its process and 8 random hex digits.</summary>
    [GeneratedRegex(@"^\.registerai-([0-9]{1,10})-[0-9a-f]{8}\.tmp\z")]
    private static partial Regex TemporaryTail();

    /// <summary>How a rename ended.</summary>
    /// <param name="Done">Whether the temporary file is in place.</param>
    /// <param name="Changed">Whether the file changed while the rename waited, so the plan is to be made again.</param>
    /// <param name="Problem">Why it could not be done, or null.</param>
    private readonly record struct Move(bool Done, bool Changed, string? Problem);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDirectoryW(string path, nint securityAttributes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
}
