// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>What to write: new bytes, nothing, or why the file must not be changed.</summary>
internal readonly record struct Planned(byte[]? Bytes, string? Problem)
{
    public static Planned Unchanged { get; } = new(null, null);

    public static Planned Refused(string problem) => new(null, problem);
}

/// <summary>What became of a write. It can be written and still have a problem, when another program changed the file right after.</summary>
internal readonly record struct Wrote(bool Written, string? Problem);

/// <summary>
/// Changes a harness's file in one step: the new text goes to a temporary file beside it, which is
/// renamed over it only while the file is still as it was read. A symbolic link is followed. A hard
/// link is not kept.
/// </summary>
internal static partial class SettingsFile
{
    private const int AlreadyExists = 183;
    private const int InvalidParameter = 87;
    private const uint QueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;

    public const int Attempts = 5;

    public static TimeSpan LockWait { get; } = TimeSpan.FromSeconds(2);

    public static TimeSpan LockStale { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan Pause { get; } = TimeSpan.FromMilliseconds(50);

    /// <summary>The bytes, or null when there is no file. Any other failure is thrown.</summary>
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

    /// <summary>
    /// Plans on the bytes of the file and writes, and plans again when the file changed meanwhile. With
    /// takeLock nothing is written without that lock. The usual lock is a folder beside the file, taken if it can
    /// be, as the harness that uses it does.
    /// </summary>
    public static async Task<Wrote> WriteAsync(string path, Func<byte[]?, Planned> plan, TimeSpan budget, TimeSpan? lockWait = null, Func<string, TimeSpan, Task<IDisposable?>>? takeLock = null)
    {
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
                using var other = takeLock is null ? null : await takeLock(path + ".lock", wait);

                if (takeLock is not null && other is null)
                {
                    return new Wrote(false, $"'{path}' was not written: another program is writing it, or left its lock '{path}.lock' behind");
                }

                var held = takeLock is null && await TakeLockAsync(path + ".lock", wait);

                try
                {
                    if (!Same(Read(path), current))
                    {
                        continue;
                    }

                    var target = Target(path);
                    var suffix = RandomNumberGenerator.GetHexString(8, lowercase: true);
                    var name = string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(target)}.registerai-{Environment.ProcessId}-{suffix}.tmp");
                    var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, name);

                    // Written through to the disk before the rename.
                    await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.Asynchronous))
                    {
                        await stream.WriteAsync(planned.Bytes);
                        await stream.FlushAsync();
                    }

                    if (!Same(Read(path), current))
                    {
                        File.Delete(temporary);
                        continue;
                    }

                    var moved = await MoveAsync(temporary, target, path, current, budget - clock.Elapsed);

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

    /// <summary>Deletes the temporary files of runs that were killed: only RegisterAI's own, and only when their process has ended.</summary>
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
                    // A later run tries again.
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // There is no folder yet, or it cannot be looked through.
        }
    }

    /// <summary>
    /// Whether the process of this number has ended. One that started after the given time is another one
    /// with the same number. A process that cannot be looked at counts as running.
    /// </summary>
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

    /// <summary>Takes the lock by making its folder, and takes over one that has been left behind.</summary>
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
                if (Directory.Exists(folder) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > LockStale)
                {
                    Directory.Delete(folder);
                    continue;
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Another program was first.
            }

            if (clock.Elapsed >= wait)
            {
                return false;
            }

            await Task.Delay(Pause);
        }
    }

    /// <summary>The path in the form that CreateDirectoryW takes at any length.</summary>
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
            // Another program has taken the lock over.
        }
    }

    /// <summary>
    /// Renames the temporary file over the target, and tries again while another program has it open. Each new
    /// try first looks whether the file was changed meanwhile.
    /// </summary>
    private static async Task<Move> MoveAsync(string temporary, string target, string path, byte[]? current, TimeSpan budget)
    {
        var clock = Stopwatch.StartNew();
        var retry = false;

        while (true)
        {
            try
            {
                if (retry && !Same(Read(path), current))
                {
                    return new Move(false, true, null);
                }

                // Where there was no file, one that appeared meanwhile is not written over.
                File.Move(temporary, target, overwrite: current is not null);
                return new Move(true, false, null);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                if (clock.Elapsed + Pause >= budget || clock.Elapsed >= LockWait)
                {
                    return new Move(false, false, failure.Message);
                }
            }

            retry = true;
            await Task.Delay(Pause);
        }
    }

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

    private static string? Clause(string? message) => message?.TrimEnd().TrimEnd('.');

    [GeneratedRegex(@"^\.registerai-([0-9]{1,10})-[0-9a-f]{8}\.tmp\z")]
    private static partial Regex TemporaryTail();

    /// <summary>Changed when another program wrote the file meanwhile, and the plan has to be made again.</summary>
    private readonly record struct Move(bool Done, bool Changed, string? Problem);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDirectoryW(string path, nint securityAttributes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
}
