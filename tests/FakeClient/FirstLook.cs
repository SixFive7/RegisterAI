// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Collections;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeClient;

/// <summary>
/// What a process finds around itself before it does anything: the job it is in, the
/// handles it was given, its command line as Windows holds it, its environment and its
/// console. Written as one JSON line.
/// </summary>
/// <remarks>
/// A variable's value is written as a digest, never as itself: the environment is the
/// machine's own, and a scratch file or a failed test must not carry what is in it.
/// </remarks>
internal static partial class FirstLook
{
    /// <summary>The variable naming the file that gets one line per process started as a client.</summary>
    public const string Variable = "FAKECLIENT_LOOK";

    private const int ExtendedLimitInformation = 9;
    private const int ObjectBasicInformation = 0;
    private const uint InheritFlag = 1;

    // Windows numbers a process's handles from 4 in steps of 4, lowest free one first.
    // The fake holds a few hundred, so this is far past the last one.
    private const int HighestHandle = 0x10000;

    /// <summary>Takes the look.</summary>
    /// <param name="arguments">The argument vector.</param>
    /// <returns>What it found, as one line of JSON.</returns>
    public static unsafe string Take(string[] arguments)
    {
        _ = IsProcessInJob(GetCurrentProcess(), 0, out var inJob);

        ExtendedLimits limits = default;
        var limited = QueryInformationJobObject(0, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits), 0);
        var sharers = stackalloc uint[8];

        return new JsonObject
        {
            ["pid"] = Environment.ProcessId,
            ["commandLine"] = Marshal.PtrToStringUni(GetCommandLineW()),
            ["argv"] = new JsonArray([.. arguments.Select(argument => (JsonNode)argument)]),
            ["cwd"] = Environment.CurrentDirectory,
            ["environment"] = Digests(),
            ["inJob"] = inJob,
            ["jobLimits"] = inJob && limited ? limits.LimitFlags : null,
            ["onConsole"] = GetConsoleProcessList(sharers, 8),
            ["inheritable"] = new JsonArray([.. Inheritable().Select(handle => (JsonNode)handle)]),
            ["standard"] = new JsonArray([.. new[] { -10, -11, -12 }.Select(which => (JsonNode)(long)GetStdHandle(which))]),
        }.ToJsonString() + "\n";
    }

    /// <summary>Makes this process's three standard handles stay behind when it starts another.</summary>
    public static void KeepStandardHandles()
    {
        foreach (var which in new[] { -10, -11, -12 })
        {
            _ = SetHandleInformation(GetStdHandle(which), InheritFlag, 0);
        }
    }

    /// <summary>
    /// The handles that carry the inherit flag, which every handle a process was given
    /// does. The .NET runtime makes itself an event that carries it too, measured
    /// 2026-12-21, so what is no file and is held by nobody else is left out: whoever
    /// gives a handle holds it as well.
    /// </summary>
    private static List<long> Inheritable()
    {
        var found = new List<long>();

        for (nint handle = 4; handle < HighestHandle; handle += 4)
        {
            if (GetHandleInformation(handle, out var flags) && (flags & InheritFlag) is not 0 && !IsOwn(handle))
            {
                found.Add(handle);
            }
        }

        return found;
    }

    private static unsafe bool IsOwn(nint handle)
    {
        ObjectInformation information = default;

        return GetFileType(handle) is 0
            && NtQueryObject(handle, ObjectBasicInformation, &information, (uint)sizeof(ObjectInformation), 0) is 0
            && information.HandleCount is 1;
    }

    private static JsonObject Digests()
    {
        var digests = new JsonObject();

        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            digests[(string)variable.Key] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((string?)variable.Value ?? string.Empty)))[..16];
        }

        return digests;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetCommandLineW();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static unsafe partial uint GetConsoleProcessList(uint* processes, uint count);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetHandleInformation(nint handle, out uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint GetFileType(nint handle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQueryObject(nint handle, int informationClass, ObjectInformation* information, uint size, nint returned);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(nint process, nint job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryInformationJobObject(nint job, int informationClass, ExtendedLimits* information, uint size, nint returned);

    /// <summary><c>PUBLIC_OBJECT_BASIC_INFORMATION</c>, of which only the number of handles is read here.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 56)]
    private struct ObjectInformation
    {
        public uint Attributes;
        public uint GrantedAccess;
        public uint HandleCount;
        public uint PointerCount;
    }

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c>, of which only the flags are read here.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
