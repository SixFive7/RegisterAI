// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using System.Text;

namespace RegisterAI.Tests.Support;

/// <summary>
/// Copies of the fake harness's executable with a product name in their version resource, because some searches take a file
/// only when that name is Claude Code. Windows reads the first translation that a resource lists, and FileVersionInfo moves on to
/// other tables when that one has no FileVersion, so the one table here has it.
/// </summary>
internal static partial class VersionResources
{
    private const ushort EnglishUnitedStates = 0x0409;
    private const ushort UnicodeCodePage = 0x04B0;
    private const int VersionType = 16;
    private const int FirstName = 1;

    // Open for the whole run, so that a write through any of its links fails.
    private static readonly Lazy<FileStream> Placeholder = new(() =>
    {
        var scratch = Scratch.Create("claudecode");
        var file = new FileStream(Write(scratch.In("made", "claude.exe"), "Claude Code"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            file.Dispose();
            scratch.Dispose();
        };

        return file;
    });

    /// <summary>
    /// Makes a hard link to one file that is made once for the whole run. A virus scanner looks at every new program, and
    /// hundreds of tests need one that is read and never started.
    /// </summary>
    public static void LinkClaudeCode(string path) => _ = File.CreateHardLink(path, Placeholder.Value.Name);

    /// <summary>Copies the executable with this product name in its version resource, or without any resource when it is null.</summary>
    public static string Write(string target, string? productName)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(FakeHarnesses.Executable, target);

        var update = BeginUpdateResourceW(target, deleteExistingResources: true);

        if (update == 0)
        {
            throw new InvalidOperationException($"BeginUpdateResourceW failed for '{target}' with error {Marshal.GetLastPInvokeError()}.");
        }

        var resource = productName is null ? null : Resource(productName);
        var written = resource is null || UpdateResourceW(update, VersionType, FirstName, EnglishUnitedStates, resource, (uint)resource.Length);
        var error = written ? 0 : Marshal.GetLastPInvokeError();

        if (!EndUpdateResourceW(update, discard: !written) || !written)
        {
            throw new InvalidOperationException($"The version resource of '{target}' could not be written: error {(written ? Marshal.GetLastPInvokeError() : error)}.");
        }

        return target;
    }

    private static byte[] Resource(string productName)
    {
        (string Key, string Value)[] strings =
        [
            ("CompanyName", "RegisterAI tests"),
            ("FileDescription", productName),
            ("FileVersion", "1.0.0.0"),
            ("ProductName", productName),
            ("ProductVersion", "1.0.0.0"),
        ];
        var table = Node("040904B0", 1, [], 0, [.. strings.Select(pair => Node(pair.Key, 1, Encoding.Unicode.GetBytes(pair.Value + "\0"), (ushort)(pair.Value.Length + 1), []))]);
        var translation = new byte[4];
        BitConverter.TryWriteBytes(translation.AsSpan(0, 2), EnglishUnitedStates);
        BitConverter.TryWriteBytes(translation.AsSpan(2, 2), UnicodeCodePage);

        return Node(
            "VS_VERSION_INFO",
            0,
            FixedPart(),
            52,
            [Node("StringFileInfo", 1, [], 0, [table]), Node("VarFileInfo", 1, [], 0, [Node("Translation", 0, translation, 4, [])])]);
    }

    /// <summary>VS_FIXEDFILEINFO: version 1.0.0.0 of an application for 32-bit Windows.</summary>
    private static byte[] FixedPart()
    {
        uint[] fields = [0xFEEF04BD, 0x00010000, 0x00010000, 0, 0x00010000, 0, 0x3F, 0, 0x00040004, 1, 0, 0, 0];
        var bytes = new byte[fields.Length * 4];

        for (var index = 0; index < fields.Length; index++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(index * 4, 4), fields[index]);
        }

        return bytes;
    }

    /// <summary>
    /// One node: its length, the length of its value, its type and its key, and then its value and its children, each on a
    /// 32-bit boundary. The length leaves out the padding after the node.
    /// </summary>
    private static byte[] Node(string key, ushort type, byte[] value, ushort valueLength, byte[][] children)
    {
        var bytes = new List<byte>();

        Append(bytes, 0);
        Append(bytes, valueLength);
        Append(bytes, type);
        bytes.AddRange(Encoding.Unicode.GetBytes(key + "\0"));
        Align(bytes);
        bytes.AddRange(value);

        foreach (var child in children)
        {
            Align(bytes);
            bytes.AddRange(child);
        }

        var length = (ushort)bytes.Count;
        bytes[0] = (byte)length;
        bytes[1] = (byte)(length >> 8);

        return [.. bytes];
    }

    private static void Append(List<byte> bytes, ushort value)
    {
        bytes.Add((byte)value);
        bytes.Add((byte)(value >> 8));
    }

    private static void Align(List<byte> bytes)
    {
        while (bytes.Count % 4 is not 0)
        {
            bytes.Add(0);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint BeginUpdateResourceW(string pFileName, [MarshalAs(UnmanagedType.Bool)] bool deleteExistingResources);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateResourceW(nint hUpdate, nint lpType, nint lpName, ushort wLanguage, byte[] lpData, uint cb);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EndUpdateResourceW(nint hUpdate, [MarshalAs(UnmanagedType.Bool)] bool discard);
}
