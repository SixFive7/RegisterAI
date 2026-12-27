// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>Where npm and VS Code put Claude Code.</summary>
internal static class ClaudeCodePlaces
{
    private const string Extension = "anthropic.claude-code";

    // The x64 one first: it runs wherever RegisterAI does.
    private static readonly string[] PlatformPackages = ["claude-code-win32-x64", "claude-code-win32-arm64"];

    /// <summary>An npm global install, then the VS Code extension.</summary>
    public static IEnumerable<Place> All(Machine machine)
    {
        var packages = NpmPrefixes(machine).Select(prefix => Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code")).ToList();
        var extensions = Path.Combine(machine.Profile, ".vscode", "extensions");

        yield return new($"in the npm package {string.Join(" or ", packages.Select(package => $"'{package}'"))}", packages.SelectMany(InPackage));
        yield return new($"in the VS Code extensions folder '{extensions}'", ExtensionFolders(extensions).Select(folder => Path.Combine(folder, "resources", "native-binary", "claude.exe")));
    }

    // bin\claude.exe is a script until npm has run the package's install script. The program is
    // then in the platform package, beside this package or inside it.
    private static IEnumerable<string> InPackage(string package) =>
        PlatformPackages
            .SelectMany(platform => new[] { Path.Combine(package, "..", platform, "claude.exe"), Path.Combine(package, "node_modules", "@anthropic-ai", platform, "claude.exe") })
            .Prepend(Path.Combine(package, "bin", "claude.exe"));

    private static IEnumerable<string> NpmPrefixes(Machine machine)
    {
        var fallback = Path.Combine(machine.AppData, "npm");

        return Finder.PathFolders(machine)
            .Select(FullFolder)
            .OfType<string>()
            .Where(folder => File.Exists(Path.Combine(folder, "claude.cmd")))
            .Append(FullFolder(fallback) ?? fallback)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? FullFolder(string folder)
    {
        try
        {
            return Path.IsPathFullyQualified(folder) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) : null;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // The folders are looked through only when the list names none that will do.
    private static IEnumerable<string> ExtensionFolders(string extensions)
    {
        foreach (var folder in ListedExtensionFolders(extensions))
        {
            yield return folder;
        }

        if (HighestExtensionFolder(extensions) is { } highest)
        {
            yield return highest;
        }
    }

    // The folders VS Code's list names, the newest first. One outside the extensions folder is left out.
    private static List<string> ListedExtensionFolders(string extensions)
    {
        try
        {
            using var document = Entries.Open(Path.Combine(extensions, "extensions.json"));

            if (document.RootElement.ValueKind is not JsonValueKind.Array)
            {
                return [];
            }

            return [.. document.RootElement.EnumerateArray()
                .Where(entry => entry.ValueKind is JsonValueKind.Object
                    && entry.TryGetProperty("identifier", out var identifier)
                    && identifier.ValueKind is JsonValueKind.Object
                    && string.Equals(Entries.Text(identifier, "id"), Extension, StringComparison.OrdinalIgnoreCase))
                .Select(entry => (
                    Version: Entries.Text(entry, "version") is { } version && Version.TryParse(version, out var parsed) ? parsed : null,
                    Folder: Entries.Text(entry, "relativeLocation") is { } relative ? Inside(extensions, relative) : null))
                .Where(entry => entry.Folder is not null)
                .OrderByDescending(entry => entry.Version)
                .Select(entry => entry.Folder!)];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    // Of equal versions the x64 one, and then the name, so that the order of the folder never decides.
    private static string? HighestExtensionFolder(string extensions)
    {
        try
        {
            var obsolete = ObsoleteExtensionFolders(extensions);

            return Directory.EnumerateDirectories(extensions)
                .Select(folder => (Folder: folder, Name: Path.GetFileName(folder), Parsed: ExtensionFolderName(Path.GetFileName(folder))))
                .Where(candidate => candidate.Parsed is not null && !obsolete.Contains(candidate.Name))
                .OrderByDescending(candidate => candidate.Parsed!.Value.Version)
                .ThenByDescending(candidate => string.Equals(candidate.Parsed!.Value.Platform, "win32-x64", StringComparison.OrdinalIgnoreCase))
                .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
                .Select(candidate => Path.GetFullPath(candidate.Folder))
                .FirstOrDefault();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The version and platform in a folder named <c>anthropic.claude-code-&lt;version&gt;-&lt;platform&gt;</c>, or null for any other name.</summary>
    private static (Version Version, string Platform)? ExtensionFolderName(string name)
    {
        const string Start = Extension + "-";

        if (!name.StartsWith(Start, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = name[Start.Length..];
        var dash = rest.IndexOf('-', StringComparison.Ordinal);

        return dash > 0 && dash < rest.Length - 1 && Version.TryParse(rest[..dash], out var version) ? (version, rest[(dash + 1)..]) : null;
    }

    // The folders VS Code will delete. A list that cannot be read names none.
    private static HashSet<string> ObsoleteExtensionFolders(string extensions)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var document = Entries.Open(Path.Combine(extensions, ".obsolete"));

            if (document.RootElement.ValueKind is JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject().Where(property => property.Value.ValueKind is JsonValueKind.True))
                {
                    _ = names.Add(property.Name);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            names.Clear();
        }

        return names;
    }

    private static string? Inside(string folder, string relative)
    {
        var root = FullFolder(folder);
        var joined = FullFolder(Path.Combine(folder, relative));

        return root is not null && joined is not null && joined.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? joined
            : null;
    }
}
