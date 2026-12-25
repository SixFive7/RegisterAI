// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Collections;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>
/// What a process finds around itself before it does anything: the job it is in, its
/// arguments, its environment and its console. Written as one JSON line.
/// </summary>
/// <remarks>
/// A variable's value is written as a digest, never as itself: the environment is the
/// machine's own, and a scratch file or a failed test must not carry what is in it.
/// </remarks>
internal static partial class FirstLook
{
    /// <summary>The variable naming the file that gets one line per process started as a harness.</summary>
    public const string Variable = "FAKEHARNESS_LOOK";

    private const int ExtendedLimitInformation = 9;
    private const uint InheritFlag = 1;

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
            ["argv"] = new JsonArray([.. arguments.Select(argument => (JsonNode)argument)]),
            ["cwd"] = Environment.CurrentDirectory,
            ["environment"] = Digests(),
            ["inJob"] = inJob,
            ["jobLimits"] = inJob && limited ? limits.LimitFlags : null,
            ["onConsole"] = GetConsoleProcessList(sharers, 8),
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
    private static partial nint GetStdHandle(int which);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static unsafe partial uint GetConsoleProcessList(uint* processes, uint count);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(nint process, nint job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryInformationJobObject(nint job, int informationClass, ExtendedLimits* information, uint size, nint returned);

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c>, of which only the flags are read here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ExtendedLimits
    {
        [FieldOffset(16)]
        public uint LimitFlags;
    }
}
