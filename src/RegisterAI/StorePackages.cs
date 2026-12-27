// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;

namespace RegisterAI;

/// <summary>Where Windows keeps the packages of its app store. The folder has the version in its name, so Windows is asked for it.</summary>
internal static partial class StorePackages
{
    private const int Success = 0;
    private const int InsufficientBuffer = 122;

    /// <summary>The folders of a package, the newest first, or none when it is not installed.</summary>
    public static IReadOnlyList<string> Folders(string family) => [.. NewestFirst(FullNames(family)).Select(Folder).OfType<string>()];

    public static IEnumerable<string> NewestFirst(IEnumerable<string> fullNames) => fullNames.OrderByDescending(VersionOf);

    private static Version VersionOf(string fullName) =>
        fullName.Split('_') is [_, var text, ..] && Version.TryParse(text, out var version) ? version : new Version();

    private static unsafe List<string> FullNames(string family)
    {
        uint count = 0;
        uint length = 0;

        // The first call gives the sizes, which an update between the two calls can change.
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) is not InsufficientBuffer || count is 0)
        {
            return [];
        }

        var starts = new char*[count];
        var text = new char[length];
        var names = new List<string>();

        fixed (char** first = starts)
        fixed (char* buffer = text)
        {
            if (GetPackagesByPackageFamily(family, ref count, first, ref length, buffer) is Success)
            {
                for (var index = 0; index < count; index++)
                {
                    names.Add(new string(starts[index]));
                }
            }
        }

        return names;
    }

    private static unsafe string? Folder(string fullName)
    {
        uint length = 0;

        if (GetPackagePathByFullName(fullName, ref length, null) is not InsufficientBuffer)
        {
            return null;
        }

        var text = new char[length];

        fixed (char* buffer = text)
        {
            return GetPackagePathByFullName(fullName, ref length, buffer) is Success ? new string(buffer) : null;
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string family, ref uint count, char** fullNames, ref uint length, char* buffer);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string fullName, ref uint length, char* path);
}
