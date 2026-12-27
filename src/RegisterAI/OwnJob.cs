// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RegisterAI;

/// <summary>
/// A job object that RegisterAI joins before it starts anything, so that Windows ends its harnesses when it is
/// killed. A normal end takes the limit off, and what a harness left running goes on.
/// </summary>
internal static partial class OwnJob
{
    // Windows job flags and information class from winnt.h and winbase.h.
    private const uint KillOnJobClose = 0x2000;
    private const uint BreakawayOk = 0x800;
    private const int ExtendedLimitInformation = 9;

    private static SafeWaitHandle? _job;

    /// <summary>Joins the job. Returns why Windows refused it, or null; the run goes on without it.</summary>
    public static string? Enter()
    {
        _job = CreateJobObjectW(0, null);

        return !_job.IsInvalid && Limit(KillOnJobClose | BreakawayOk) && AssignProcessToJobObject(_job, GetCurrentProcess())
            ? null
            : Marshal.GetLastPInvokeErrorMessage();
    }

    /// <summary>Takes the limit off. What still runs may leave the job, as without one.</summary>
    public static void Leave() => _ = Limit(BreakawayOk);

    private static unsafe bool Limit(uint flags)
    {
        var limits = new ExtendedLimits { Flags = flags };

        return SetInformationJobObject(_job!, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits));
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeWaitHandle CreateJobObjectW(nint security, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(SafeWaitHandle job, int informationClass, ExtendedLimits* information, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeWaitHandle job, nint process);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64, of which only the flags are set.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ExtendedLimits
    {
        [FieldOffset(16)]
        public uint Flags;
    }
}
