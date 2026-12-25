// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;

namespace RegisterAI;

/// <summary>
/// Where Windows installed a Store app's packages for this account. The folder carries the
/// version in its name, so it moves with every update of the app and only Windows knows it.
/// </summary>
internal static partial class StorePackages
{
    private const int Success = 0;
    private const int InsufficientBuffer = 122;

    /// <summary>The install folders of a family's packages.</summary>
    /// <param name="family">The package family name: the package's name, <c>_</c> and the publisher's id.</param>
    /// <returns>The folders, the newest version first; none when the app is not installed or Windows does not say.</returns>
    public static IReadOnlyList<string> Folders(string family) => [.. NewestFirst(FullNames(family)).Select(Folder).OfType<string>()];

    /// <summary>Full names of packages, <c>name_version_architecture_resource_publisher</c>, by version.</summary>
    /// <param name="fullNames">The names.</param>
    /// <returns>The names, the highest version first and one without a version last.</returns>
    public static IEnumerable<string> NewestFirst(IEnumerable<string> fullNames) => fullNames.OrderByDescending(VersionOf);

    private static Version VersionOf(string fullName) =>
        fullName.Split('_') is [_, var text, ..] && Version.TryParse(text, out var version) ? version : new Version();

    private static unsafe List<string> FullNames(string family)
    {
        uint count = 0;
        uint length = 0;

        // The first call gives the sizes. An app installed or updated between the two calls
        // fails the second, and reads as not installed.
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string family, ref uint count, char** fullNames, ref uint length, char* buffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string fullName, ref uint length, char* path);
}
