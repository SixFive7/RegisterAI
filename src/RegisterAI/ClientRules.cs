// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI;

/// <summary>
/// How each client is found, written to and described. Every difference between the
/// two clients that the engine acts on lives here, so the engine has no branch on
/// which client it holds.
/// </summary>
/// <remarks>
/// <para>
/// Both clients are written only through their own commands, <c>mcp add</c> and
/// <c>mcp remove</c>, and never by editing their files: the file formats are theirs, and
/// a hand-rolled writer is a second implementation of somebody else's schema.
/// </para>
/// <para>
/// The scope lever differs. Claude Code takes <c>--scope</c> and writes a project's
/// <c>.mcp.json</c> in the folder it is run in. Codex takes no scope at all and writes
/// whichever configuration <c>CODEX_HOME</c> points at, so a project entry is the same
/// command with <c>CODEX_HOME</c> set to <c>&lt;project&gt;\.codex</c>. The arguments, the
/// working folder and the environment are applied together on every call, read or
/// write, because applying two of the three turns a project write into a user write.
/// </para>
/// </remarks>
internal static class ClientRules
{
    /// <summary>Codex's per-project configuration folder.</summary>
    public const string CodexProjectFolder = ".codex";

    /// <summary>The variable that moves Codex's configuration.</summary>
    public const string CodexHome = "CODEX_HOME";

    /// <summary>The variable that moves Claude Code's configuration folder.</summary>
    public const string ClaudeConfigDir = "CLAUDE_CONFIG_DIR";

    /// <summary>The product name in the version resource of Claude Code's own executable.</summary>
    private const string ClaudeCodeProduct = "Claude Code";

    /// <summary>The VS Code extension that bundles Claude Code, by the identifier VS Code lists it under.</summary>
    private const string ClaudeCodeExtension = "anthropic.claude-code";

    /// <summary>
    /// Claude Code's platform packages on npm, the x64 one first: RegisterAI is an x64
    /// program, so the x64 build runs wherever RegisterAI does.
    /// </summary>
    private static readonly string[] ClaudeCodePlatformPackages = ["claude-code-win32-x64", "claude-code-win32-arm64"];

    /// <summary>
    /// Finds a client's executable: the one <c>--client-exe</c> names, else the first on
    /// PATH, else the places each client's own installers use. Claude Code's npm and VS Code
    /// extension places take a file only when its version resource names the product Claude
    /// Code; the places before them take the file by its name, as they always did.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="request">The request, for <c>--client-exe</c>.</param>
    /// <param name="machine">Where to look.</param>
    /// <returns>A full path, or null.</returns>
    public static string? Locate(ClientId client, Request request, Machine machine) => Search(client, request, machine, new Looked());

    /// <summary>
    /// The sentence for a client that was not found, naming every place looked and every
    /// file passed over because it is not the client.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="request">The request, for <c>--client-exe</c>.</param>
    /// <param name="machine">The machine.</param>
    /// <param name="forStatus">Whether a status asked, which ran nothing either way.</param>
    /// <returns>The sentence.</returns>
    public static string NotFound(ClientId client, Request request, Machine machine, bool forStatus = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(machine);

        var info = client.Info();
        var consequence = forStatus ? $"so what {info.Name} has registered is not known" : $"so nothing was run for {info.Name}";

        if (request.ClientExecutables.TryGetValue(client, out var named))
        {
            return $"--client-exe names '{named}', which does not exist, {consequence}.";
        }

        var looked = new Looked();
        _ = Search(client, request, machine, looked);

        var passed = string.Join("; ", looked.PassedOver.Select(file => $"'{file.Path}', {file.Why}"));

        if (client is ClientId.Codex)
        {
            var passedOver = passed.Length is 0 ? string.Empty : $" Passed over: {passed}.";

            return $"{info.Executable} was not found on PATH, in '{LocalBin(machine)}', in the Codex desktop manifest '{CodexManifest(machine)}' or under '{NpmPackage(machine)}', {consequence}.{passedOver} Install it, or name it with --client-exe {info.Word}=<path>.";
        }

        var places = $"on PATH, in '{LocalBin(machine)}', in the npm package {Alternatives(looked.Packages)}, or in the VS Code extensions folder '{VsCodeExtensions(machine)}'";
        var notClaudeCode = passed.Length is 0 ? string.Empty : $" Passed over as not {ClaudeCodeProduct}: {passed}.";

        return $"{info.Executable} was not found {places}, {consequence}.{notClaudeCode} Install it, or name it with --client-exe {info.Word}=<path>.";
    }

    /// <summary>The file an entry lives in, whether or not it exists.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="project">The project folder, for project scope.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The file.</returns>
    /// <remarks>
    /// Claude Code keeps its user configuration in <c>.config.json</c> inside its
    /// configuration folder when that file exists, and otherwise in <c>.claude.json</c>:
    /// inside <c>CLAUDE_CONFIG_DIR</c> when that is set, beside the profile when it is not.
    /// Read from the client's own code on 2026-09-22 at Claude Code 2.1.278.
    /// </remarks>
    public static string ConfigFile(ClientId client, Scope scope, string? project, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        if (scope is Scope.Project)
        {
            return client is ClientId.ClaudeCode
                ? Path.Combine(project!, ".mcp.json")
                : Path.Combine(ProjectHome(project!), "config.toml");
        }

        if (client is ClientId.Codex)
        {
            return Path.Combine(machine.Variable(CodexHome) is { Length: > 0 } home ? home : Path.Combine(machine.Profile, CodexProjectFolder), "config.toml");
        }

        var overridden = machine.Variable(ClaudeConfigDir) is { Length: > 0 } directory ? directory : null;
        var preferred = Path.Combine(overridden ?? Path.Combine(machine.Profile, ".claude"), ".config.json");

        return File.Exists(preferred) ? preferred : Path.Combine(overridden ?? machine.Profile, ".claude.json");
    }

    /// <summary>Codex's home for a project.</summary>
    /// <param name="project">The project folder.</param>
    /// <returns>The folder Codex writes the project's configuration in.</returns>
    public static string ProjectHome(string project) => Path.Combine(project, CodexProjectFolder);

    /// <summary>Where a call runs: the project for Claude Code's project scope, else the profile.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="project">The project.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The folder.</returns>
    public static string WorkingDirectory(ClientId client, Scope scope, string? project, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return client is ClientId.ClaudeCode && scope is Scope.Project ? project! : machine.Profile;
    }

    /// <summary>The variables a call runs with: <c>CODEX_HOME</c> for Codex's project scope, else none.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="project">The project.</param>
    /// <returns>The variables to set.</returns>
    public static IReadOnlyDictionary<string, string> Environment(ClientId client, Scope scope, string? project) =>
        client is ClientId.Codex && scope is Scope.Project
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [CodexHome] = ProjectHome(project!) }
            : [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The arguments that write the entry.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="request">The name, environment and command line.</param>
    /// <returns>The arguments, one element each.</returns>
    /// <remarks>
    /// <c>--</c> ends the client's own options, so a command or an argument that starts
    /// with a dash is never read as one. The environment goes after the name: Claude
    /// Code's <c>--env</c> takes every value up to the next option, and a name written
    /// after it would be read as one more value.
    /// </remarks>
    public static List<string> AddArguments(ClientId client, Scope scope, Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var arguments = new List<string> { "mcp", "add", request.Name };

        if (client is ClientId.ClaudeCode)
        {
            arguments.AddRange(["--scope", scope.Word()]);
        }

        foreach (var (key, value) in request.Environment)
        {
            arguments.AddRange(["--env", key + "=" + value]);
        }

        arguments.Add("--");
        arguments.Add(request.Command!);
        arguments.AddRange(request.Arguments);

        return arguments;
    }

    /// <summary>The arguments that remove the entry. The scope is stated, so a remove never reaches another scope's entry.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The arguments.</returns>
    public static List<string> RemoveArguments(ClientId client, Scope scope, string name) =>
        client is ClientId.ClaudeCode ? ["mcp", "remove", name, "--scope", scope.Word()] : ["mcp", "remove", name];

    /// <summary>Codex's read: every server, as JSON.</summary>
    /// <returns>The arguments.</returns>
    public static List<string> ListArguments() => ["mcp", "list", "--json"];

    /// <summary>
    /// Codex's read of one entry's settings: <c>mcp get &lt;name&gt;</c> as text, the only
    /// read that prints <c>default_tools_approval_mode</c>, with the entry switched on for
    /// this one run by an override that is not saved, because a disabled entry prints
    /// only its name. The override fails for a name that has no entry, so it is asked
    /// only after the list showed one. Measured 2026-12-15 at codex-cli 0.178.0-alpha.5.
    /// </summary>
    /// <param name="name">The server's name, which the name rule keeps to letters, digits, '-' and '_'.</param>
    /// <returns>The arguments.</returns>
    public static List<string> SettingsArguments(string name) => ["-c", $"mcp_servers.{name}.enabled=true", "mcp", "get", name];

    /// <summary>The PowerShell line that makes the same change by hand, with environment values as <c>&lt;value&gt;</c>.</summary>
    /// <param name="client">The client.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="request">The request.</param>
    /// <param name="add">Whether the change writes the entry; otherwise it removes it.</param>
    /// <returns>The line.</returns>
    public static string Manual(ClientId client, Scope scope, Request request, bool add)
    {
        ArgumentNullException.ThrowIfNull(request);

        var shown = request with { Environment = [.. request.Environment.Select(pair => new KeyValuePair<string, string>(pair.Key, "<value>"))] };
        var arguments = add && request.Command is not null ? AddArguments(client, scope, shown) : RemoveArguments(client, scope, request.Name);
        var line = Path.GetFileNameWithoutExtension(client.Info().Executable) + " " + string.Join(' ', arguments.Select(Shell.Quote));

        return (client, scope) switch
        {
            (ClientId.ClaudeCode, Scope.Project) => $"Set-Location -LiteralPath {Shell.Quote(request.Project!)}; {line}",
            (ClientId.Codex, Scope.Project) =>
                $"New-Item -ItemType Directory -Force -Path {Shell.Quote(ProjectHome(request.Project!))} | Out-Null; $env:CODEX_HOME = {Shell.Quote(ProjectHome(request.Project!))}; {line}; Remove-Item Env:CODEX_HOME",
            _ => line,
        };
    }

    private static string LocalBin(Machine machine) => Path.Combine(machine.Profile, ".local", "bin");

    private static string CodexManifest(Machine machine) =>
        Path.Combine(machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");

    private static string NpmPackage(Machine machine) =>
        Path.Combine(machine.AppData, "npm", "node_modules", "@openai", "codex");

    /// <summary>
    /// The CLI the Codex desktop app names in its native-host manifest, which is the only
    /// place a desktop install records it: such an install puts the CLI nowhere on PATH.
    /// The manifest can name any file, and a batch file it names is passed over, because
    /// cmd.exe would read the client's arguments a second time.
    /// </summary>
    private static string? FromCodexManifest(Machine machine, Looked looked)
    {
        try
        {
            var manifest = CodexManifest(machine);

            if (!File.Exists(manifest))
            {
                return null;
            }

            using var stream = new FileStream(manifest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);

            if (!document.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind is not JsonValueKind.Array)
            {
                return null;
            }

            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind is not JsonValueKind.Object
                    || !entry.TryGetProperty("paths", out var paths)
                    || paths.ValueKind is not JsonValueKind.Object
                    || !paths.TryGetProperty("codexCliPath", out var cli)
                    || cli.ValueKind is not JsonValueKind.String
                    || cli.GetString() is not { Length: > 0 } candidate
                    || !File.Exists(candidate))
                {
                    continue;
                }

                var full = Path.GetFullPath(candidate);

                if (!ClientProcess.IsBatchFile(full))
                {
                    return full;
                }

                looked.PassOver(full, "a batch file, which RegisterAI does not start");
            }

            return null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string? FromNpm(Machine machine)
    {
        try
        {
            var package = NpmPackage(machine);

            return Directory.Exists(package)
                ? Directory.EnumerateFiles(package, "codex.exe", SearchOption.AllDirectories).Select(Path.GetFullPath).FirstOrDefault()
                : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The search behind <see cref="Locate"/> and <see cref="NotFound"/>, noting in <paramref name="looked"/> where it looked.</summary>
    private static string? Search(ClientId client, Request request, Machine machine, Looked looked)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(machine);

        if (request.ClientExecutables.TryGetValue(client, out var named))
        {
            return File.Exists(named) ? named : null;
        }

        var executable = client.Info().Executable;

        foreach (var folder in PathFolders(machine).Append(LocalBin(machine)))
        {
            try
            {
                var candidate = Path.Combine(folder, executable);

                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch (ArgumentException)
            {
                // A PATH entry with a character a path cannot hold.
            }
        }

        return client is ClientId.Codex
            ? FromCodexManifest(machine, looked) ?? FromNpm(machine)
            : FromClaudeCodeNpm(machine, looked) ?? FromVsCodeExtension(machine, looked);
    }

    /// <summary>The entries of this process's PATH, in order, without surrounding quotes.</summary>
    private static IEnumerable<string> PathFolders(Machine machine) =>
        (machine.Variable("PATH") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => folder.Trim('"'));

    private static string VsCodeExtensions(Machine machine) => Path.Combine(machine.Profile, ".vscode", "extensions");

    /// <summary>
    /// Claude Code from an npm global install. npm puts the shims, <c>claude.cmd</c> among
    /// them, in its prefix folder and the package in the prefix's <c>node_modules</c>; the
    /// prefixes are each PATH folder that holds <c>claude.cmd</c>, in PATH order, then npm's
    /// default, <c>%APPDATA%\npm</c>. The package's <c>bin\claude.exe</c> is Claude Code once
    /// npm has run the package's install script, which links or copies the platform package's
    /// <c>claude.exe</c> over a shell script; before that, the platform package's own file is
    /// taken, from the two places the install script reads: beside the package in the
    /// enclosing <c>node_modules</c>, then in the package's own. <c>claude.cmd</c> itself is
    /// never run: cmd.exe would read the arguments a second time, and the process started
    /// would be cmd.exe and not the client.
    /// </summary>
    /// <remarks>Measured 2026-12-15 with npm 11.20.0 and @anthropic-ai/claude-code 2.1.347; see docs/clients.md.</remarks>
    private static string? FromClaudeCodeNpm(Machine machine, Looked looked)
    {
        foreach (var prefix in NpmPrefixes(machine))
        {
            var scope = Path.Combine(prefix, "node_modules", "@anthropic-ai");
            var package = Path.Combine(scope, "claude-code");

            looked.Packages.Add(package);

            if (looked.Take(Path.Combine(package, "bin", "claude.exe")) is { } placed)
            {
                return placed;
            }

            foreach (var platform in ClaudeCodePlatformPackages)
            {
                if ((looked.Take(Path.Combine(scope, platform, "claude.exe")) ?? looked.Take(Path.Combine(package, "node_modules", "@anthropic-ai", platform, "claude.exe"))) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    /// <summary>The folders an npm global install of Claude Code can be in, each once.</summary>
    private static List<string> NpmPrefixes(Machine machine)
    {
        var prefixes = new List<string>();

        foreach (var folder in PathFolders(machine).Select(FullFolder))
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
    /// Claude Code as the VS Code extension bundles it: <c>resources\native-binary\claude.exe</c>
    /// in the extension's folder under <c>%USERPROFILE%\.vscode\extensions</c>. The folder is
    /// the one <c>extensions.json</c>, VS Code's list of the extensions it has installed,
    /// names for <c>anthropic.claude-code</c>; failing that, the one with the highest version
    /// by number among those <c>.obsolete</c>, VS Code's list of the folders it replaced and
    /// will delete, does not name.
    /// </summary>
    /// <remarks>Read from VS Code's files on 2026-12-15 with the extension at 2.1.347; see docs/clients.md.</remarks>
    private static string? FromVsCodeExtension(Machine machine, Looked looked)
    {
        var extensions = VsCodeExtensions(machine);

        if (!Directory.Exists(extensions))
        {
            return null;
        }

        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in ExtensionFolders(extensions))
        {
            if (tried.Add(folder) && looked.Take(Path.Combine(folder, "resources", "native-binary", "claude.exe")) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The extension folders to try, in order: those <c>extensions.json</c> names, then the highest not obsolete, read only when needed.</summary>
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
            var index = Path.Combine(extensions, "extensions.json");

            if (!File.Exists(index))
            {
                return [];
            }

            using var stream = new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);

            if (document.RootElement.ValueKind is not JsonValueKind.Array)
            {
                return [];
            }

            return [.. document.RootElement.EnumerateArray()
                .Where(entry => entry.ValueKind is JsonValueKind.Object
                    && entry.TryGetProperty("identifier", out var identifier)
                    && identifier.ValueKind is JsonValueKind.Object
                    && identifier.TryGetProperty("id", out var id)
                    && id.ValueKind is JsonValueKind.String
                    && string.Equals(id.GetString(), ClaudeCodeExtension, StringComparison.OrdinalIgnoreCase))
                .Select(entry => (
                    Version: text(entry, "version") is { } version && Version.TryParse(version, out var parsed) ? parsed : null,
                    Folder: text(entry, "relativeLocation") is { } relative ? Inside(extensions, relative) : null))
                .Where(entry => entry.Folder is not null)
                .OrderByDescending(entry => entry.Version)
                .Select(entry => entry.Folder!)];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }

        static string? text(JsonElement entry, string name) =>
            entry.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;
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
        const string Start = ClaudeCodeExtension + "-";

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
            var list = Path.Combine(extensions, ".obsolete");

            if (!File.Exists(list))
            {
                return names;
            }

            using var stream = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);

            if (document.RootElement.ValueKind is JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject().Where(property => property.Value.ValueKind is JsonValueKind.True))
                {
                    _ = names.Add(property.Name);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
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

    /// <summary>Quoted paths as alternatives: <c>'a'</c>, <c>'a' or 'b'</c>, <c>'a', 'b' or 'c'</c>.</summary>
    private static string Alternatives(List<string> paths) =>
        paths.Count < 2
            ? string.Concat(paths.Select(path => $"'{path}'"))
            : string.Join(", ", paths.Take(paths.Count - 1).Select(path => $"'{path}'")) + $" or '{paths[^1]}'";

    /// <summary>
    /// Where the routes that check what they find have looked: the npm packages, in order,
    /// and each file that was there and was not taken, with why: a file that was not Claude
    /// Code, with the product name it gave, and a batch file the Codex desktop manifest
    /// named.
    /// </summary>
    private sealed class Looked
    {
        /// <summary>The npm package folders looked in, in order.</summary>
        public List<string> Packages { get; } = [];

        /// <summary>The files passed over, each once, in the order they were found, each with why.</summary>
        public List<(string Path, string Why)> PassedOver { get; } = [];

        /// <summary>Remembers a file as passed over, once.</summary>
        /// <param name="full">The file, as a full path.</param>
        /// <param name="why">Why, as the words after its path.</param>
        public void PassOver(string full, string why)
        {
            if (!PassedOver.Exists(file => string.Equals(file.Path, full, StringComparison.OrdinalIgnoreCase)))
            {
                PassedOver.Add((full, why));
            }
        }

        /// <summary>
        /// A candidate as a full path when it exists and its version resource names Claude
        /// Code; otherwise null, and a file that exists is remembered as passed over.
        /// </summary>
        public string? Take(string candidate)
        {
            if (!File.Exists(candidate))
            {
                return null;
            }

            var full = Path.GetFullPath(candidate);
            var product = VersionResource.ProductName(full);

            if (string.Equals(product, ClaudeCodeProduct, StringComparison.Ordinal))
            {
                return full;
            }

            PassOver(full, product is null ? "whose product name could not be read" : $"whose product name is '{product}'");

            return null;
        }
    }
}

/// <summary>PowerShell quoting for a line a person pastes.</summary>
internal static class Shell
{
    /// <summary>
    /// An argument as PowerShell and bash read it unchanged: bare when it is plain,
    /// otherwise in single quotes, inside which neither shell expands anything.
    /// </summary>
    /// <param name="argument">The argument.</param>
    /// <returns>The quoted argument.</returns>
    public static string Quote(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);

        return argument.Length > 0 && argument.All(character => char.IsAsciiLetterOrDigit(character) || "-_.:/=".Contains(character, StringComparison.Ordinal))
            ? argument
            : "'" + argument.Replace("'", "''", StringComparison.Ordinal) + "'";
    }
}
