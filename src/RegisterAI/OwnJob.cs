// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>
/// The job this process puts itself in, so that a harness it starts ends with it. Whatever
/// a process in a job starts is in that job from its creation, and Windows ends everything
/// in a job with <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> when the last handle to the job
/// closes, whatever ended the holder. This process holds the only one.
/// </summary>
/// <remarks>
/// At this process's own end the limit goes first, so what a harness left running then lives
/// on. Only a RegisterAI that is ended from outside takes it along, unless it was started
/// with <c>CREATE_BREAKAWAY_FROM_JOB</c>, which the job allows.
/// </remarks>
internal static partial class OwnJob
{
    // Windows' own names and numbers, from winnt.h and winbase.h.
    private const uint KillOnJobClose = 0x2000;
    private const uint BreakawayOk = 0x800;
    private const int ExtendedLimitInformation = 9;
    private const uint HandleFlagInherit = 1;

    private static SafeWaitHandle? _job;

    /// <summary>
    /// Puts this process in its job, and keeps its three standard handles from what it
    /// starts: a process a harness left running would hold them open for whoever reads this
    /// process's output to its end.
    /// </summary>
    /// <returns>Why Windows made no job of it, in its own words, or null when it did. What is started then outlives a RegisterAI that is ended from outside, and nothing else changes.</returns>
    public static string? Enter()
    {
        foreach (var standard in (ReadOnlySpan<int>)[-10, -11, -12])
        {
            _ = SetHandleInformation(GetStdHandle(standard), HandleFlagInherit, 0);
        }

        _job = CreateJobObjectW(0, null);

        return !_job.IsInvalid && Limit(KillOnJobClose | BreakawayOk) && AssignProcessToJobObject(_job, GetCurrentProcess())
            ? null
            : Marshal.GetLastPInvokeErrorMessage();
    }

    /// <summary>Lets go of everything in the job, before this process ends by itself.</summary>
    public static void Leave() => _ = Limit(0);

    private static unsafe bool Limit(uint flags)
    {
        var limits = new ExtendedLimits { Flags = flags };

        return SetInformationJobObject(_job!, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits));
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeWaitHandle CreateJobObjectW(nint security, string? name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(SafeWaitHandle job, int informationClass, ExtendedLimits* information, uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeWaitHandle job, nint process);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c> on a 64-bit Windows, of which only the flags are set.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ExtendedLimits
    {
        [FieldOffset(16)]
        public uint Flags;
    }
}
