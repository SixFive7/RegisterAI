// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>Where npm and VS Code put Claude Code.</summary>
internal static class ClaudeCodePlaces
{
    /// <summary>The VS Code extension that bundles Claude Code, by the identifier VS Code lists it under.</summary>
    private const string Extension = "anthropic.claude-code";

    /// <summary>
    /// Claude Code's platform packages on npm, the x64 one first: RegisterAI is an x64
    /// program, so the x64 build runs wherever RegisterAI does.
    /// </summary>
    private static readonly string[] PlatformPackages = ["claude-code-win32-x64", "claude-code-win32-arm64"];

    /// <summary>An npm global install, then the VS Code extension.</summary>
    /// <param name="machine">Where to look.</param>
    /// <returns>The two places.</returns>
    public static IEnumerable<Place> All(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var packages = NpmPrefixes(machine).ConvertAll(prefix => Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code"));
        var extensions = Path.Combine(machine.Profile, ".vscode", "extensions");

        yield return new($"in the npm package {string.Join(" or ", packages.Select(package => $"'{package}'"))}", packages.SelectMany(InPackage));
        yield return new($"in the VS Code extensions folder '{extensions}'", ExtensionFolders(extensions).Select(folder => Path.Combine(folder, "resources", "native-binary", "claude.exe")));
    }

    /// <summary>
    /// Claude Code in an npm package. npm puts the shims, <c>claude.cmd</c> among them, in its
    /// prefix folder and the package in the prefix's <c>node_modules</c>. The package's
    /// <c>bin\claude.exe</c> is Claude Code once npm has run the package's install script,
    /// which links or copies the platform package's <c>claude.exe</c> over a shell script;
    /// before that, the platform package's own file is taken, from the two places the install
    /// script reads: beside the package in the enclosing <c>node_modules</c>, then in the
    /// package's own. <c>claude.cmd</c> itself is never run: cmd.exe would read the arguments
    /// a second time, and the process started would be cmd.exe and not the harness.
    /// </summary>
    /// <remarks>Measured 2026-12-15 with npm 11.20.0 and @anthropic-ai/claude-code 2.1.347; see docs/harnesses/claude-code.md.</remarks>
    private static IEnumerable<string> InPackage(string package) =>
        PlatformPackages
            .SelectMany(platform => new[] { Path.Combine(package, "..", platform, "claude.exe"), Path.Combine(package, "node_modules", "@anthropic-ai", platform, "claude.exe") })
            .Prepend(Path.Combine(package, "bin", "claude.exe"));

    /// <summary>The prefixes an npm global install can have, each once: each PATH folder that holds <c>claude.cmd</c>, in PATH order, then npm's default, <c>%APPDATA%\npm</c>.</summary>
    private static List<string> NpmPrefixes(Machine machine)
    {
        var prefixes = new List<string>();

        foreach (var folder in Finder.PathFolders(machine).Select(FullFolder))
        {
            if (folder is not null && File.Exists(Path.Combine(folder, "claude.cmd")))
            {
                add(folder);
            }
        }

        add(FullFolder(Path.Combine(machine.AppData, "npm")) ?? Path.Combine(machine.AppData, "npm"));

        return prefixes;

        void add(string prefix)
        {
            if (!prefixes.Contains(prefix, StringComparer.OrdinalIgnoreCase))
            {
                prefixes.Add(prefix);
            }
        }
    }

    /// <summary>A folder as a full path without a trailing separator, or null when it is not a full path.</summary>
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

    /// <summary>
    /// The extension folders to try, in order: those <c>extensions.json</c>, VS Code's list of
    /// the extensions it has installed, names; failing that, the one with the highest version
    /// by number among those <c>.obsolete</c>, VS Code's list of the folders it replaced and
    /// will delete, does not name, read only when needed.
    /// </summary>
    /// <remarks>Read from VS Code's files on 2026-12-15 with the extension at 2.1.347; see docs/harnesses/claude-code.md.</remarks>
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

    /// <summary>
    /// The folders <c>extensions.json</c> names for Claude Code by <c>relativeLocation</c>,
    /// the highest <c>version</c> first, each only when it stays inside the extensions
    /// folder. None when the file is absent or cannot be read.
    /// </summary>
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

    /// <summary>
    /// The Claude Code extension folder with the highest version by number that
    /// <c>.obsolete</c> does not name, the x64 build first among equal versions and the name
    /// after that, so the order the folder is listed in never decides. Null when there is none.
    /// </summary>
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

    /// <summary>
    /// The folder names <c>.obsolete</c> marks <c>true</c>. A file that is absent or cannot be
    /// read names none: a folder it would have named still holds Claude Code until VS Code
    /// deletes it, and RegisterAI runs what it finds only for the run at hand.
    /// </summary>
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

    /// <summary>A relative path joined to a folder, or null when the result is the folder itself or outside it.</summary>
    private static string? Inside(string folder, string relative)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
            var joined = Path.GetFullPath(Path.Combine(folder, relative));

            return joined.Length > root.Length && joined.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? joined : null;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
