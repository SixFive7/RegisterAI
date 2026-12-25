// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text.Json.Nodes;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The two places Claude Code is looked for after PATH and the profile's .local\bin: an npm
/// global install, then the VS Code extension. Each takes a file only when its version
/// resource names the product Claude Code, and the refusal names every file passed over.
/// </summary>
internal sealed class ClaudeCodeSearchTests
{
    private const string ClaudeCode = "Claude Code";
    private const string ActiveFolder = "anthropic.claude-code-2.1.347-win32-x64";

    /// <summary>A shim the way npm's cmd-shim writes one, which the search only looks for and never runs.</summary>
    private const string Shim = "@ECHO off\r\n\"%~dp0\\node_modules\\@anthropic-ai\\claude-code\\bin\\claude.exe\"   %*\r\n";

    private static readonly Request Plain = Bench.Parse("status", "--name", "demo");

    /// <summary>
    /// The npm package is looked for beside each claude.cmd on PATH, in PATH order, and then
    /// in npm's default prefix, %APPDATA%\npm. A claude.cmd with no package beside it yields
    /// nothing, and the search goes on.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnNpmInstallIsFoundBesideEachClaudeCmdOnPathAndThenInTheDefaultPrefix()
    {
        using var bench = Bench.Create("npm");
        var first = Prefix(bench, "npm-first");
        var second = Prefix(bench, "npm-second");
        var inFirst = Fake(Package(first, "bin", "claude.exe"));

        await Assert.That(FileVersionInfo.GetVersionInfo(inFirst).ProductName).IsEqualTo(ClaudeCode);

        bench.Variables["PATH"] = first;

        await Assert.That(Locate(bench)).IsEqualTo(inFirst);

        // No claude.cmd on PATH at all: npm's default prefix.
        bench.Variables["PATH"] = string.Empty;
        var inDefault = Fake(Package(DefaultPrefix(bench), "bin", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(inDefault);

        // PATH order, past a claude.cmd with nothing beside it, and before the default prefix.
        var inSecond = Fake(Package(second, "bin", "claude.exe"));
        bench.Variables["PATH"] = string.Join(';', Prefix(bench, "shim-only"), second, first);

        await Assert.That(Locate(bench)).IsEqualTo(inSecond);
    }

    /// <summary>
    /// Before npm runs the package's install script, bin\claude.exe is a shell script with no
    /// version resource. The search then takes the platform package's claude.exe, beside the
    /// package in the enclosing node_modules first and inside the package's own node_modules
    /// second, the two places install.cjs reads; the x64 build before the Arm one. With the
    /// stub alone nothing is found, and the stub is named.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheStubFallsBackToThePlatformPackageBesideTheWrapperOrInsideIt()
    {
        using var bench = Bench.Create("stub");
        var prefix = Prefix(bench, "npm");
        var stub = Stub(Package(prefix, "bin", "claude.exe"));

        bench.Variables["PATH"] = prefix;

        // Where npm 11.20.0 put it for a global install: inside the wrapper.
        var inside = Fake(Package(prefix, "node_modules", "@anthropic-ai", "claude-code-win32-x64", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(inside);

        var beside = Fake(Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code-win32-x64", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(beside);

        File.Delete(beside);
        File.Delete(inside);
        var arm = Fake(Package(prefix, "node_modules", "@anthropic-ai", "claude-code-win32-arm64", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(arm);

        var x64 = Fake(Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code-win32-x64", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(x64);

        File.Delete(x64);
        File.Delete(arm);

        await Assert.That(Locate(bench)).IsNull();
        await Assert.That(NotFound(bench)).Contains($"'{stub}', whose product name could not be read");
    }

    /// <summary>A claude.cmd on PATH with no npm package beside it finds nothing, and the refusal names where it looked.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AClaudeCmdOnPathWithoutThePackageFindsNothing()
    {
        using var bench = Bench.Create("shim");
        var shim = Prefix(bench, "shim");

        bench.Variables["PATH"] = shim;

        await Assert.That(Locate(bench)).IsNull();

        var refusal = NotFound(bench);

        await Assert.That(refusal).Contains($"'{Package(shim)}'");
        await Assert.That(refusal).Contains($"'{Package(DefaultPrefix(bench))}'");
        await Assert.That(refusal).DoesNotContain("Passed over");
    }

    /// <summary>
    /// The extension is the folder extensions.json names, and not a newer-looking one the
    /// .obsolete file lists or one no file names. The identifier is compared without case,
    /// and of two entries the higher version is taken, whichever comes first.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheExtensionIsTheFolderExtensionsJsonNames()
    {
        using var bench = Bench.Create("active");
        bench.Variables["PATH"] = string.Empty;

        var active = Fake(Extension(bench, ActiveFolder));
        var older = Fake(Extension(bench, "anthropic.claude-code-2.1.346-win32-x64"));
        _ = Fake(Extension(bench, "anthropic.claude-code-2.1.350-win32-x64"));
        _ = Fake(Extension(bench, "anthropic.claude-code-2.1.351-win32-x64"));
        Obsolete(bench, "anthropic.claude-code-2.1.350-win32-x64");
        ExtensionsJson(bench, ("anthropic.claude-code", "2.1.347", ActiveFolder));

        await Assert.That(Locate(bench)).IsEqualTo(active);

        ExtensionsJson(bench, ("Anthropic.Claude-Code", "2.1.346", Path.GetFileName(Folder(older))), ("anthropic.claude-code", "2.1.347", ActiveFolder));

        await Assert.That(Locate(bench)).IsEqualTo(active);

        ExtensionsJson(bench, ("anthropic.claude-code", "2.1.347", ActiveFolder), ("ANTHROPIC.CLAUDE-CODE", "2.1.346", Path.GetFileName(Folder(older))));

        await Assert.That(Locate(bench)).IsEqualTo(active);
    }

    /// <summary>
    /// Without an extensions.json that names a folder, the folder taken is the one with the
    /// highest version by number among those the .obsolete file does not list. String order
    /// would take 2.1.9 here; the highest number, 2.1.400, is obsolete.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WithoutAUsableExtensionsJsonTheHighestVersionNotObsoleteIsTaken()
    {
        using var bench = Bench.Create("highest");
        bench.Variables["PATH"] = string.Empty;

        string[] versions = ["2.1.9", "2.1.81", "2.1.400"];

        foreach (var version in versions)
        {
            _ = Fake(Extension(bench, $"anthropic.claude-code-{version}-win32-x64"));
        }

        var highest = Fake(Extension(bench, "anthropic.claude-code-2.1.346-win32-x64"));

        // Another extension whose folder starts the same way.
        _ = Fake(Extension(bench, "anthropic.claude-code-companion-9.9.9-win32-x64"));
        Obsolete(bench, "anthropic.claude-code-2.1.400-win32-x64");

        await Assert.That(Locate(bench)).IsEqualTo(highest);

        string[] unusable =
        [
            "{ not json",
            "[]",
            "{\"identifier\": {\"id\": \"anthropic.claude-code\"}}",
            "[{\"identifier\": {\"id\": \"someone.else\"}, \"version\": \"2.1.9\", \"relativeLocation\": \"anthropic.claude-code-2.1.9-win32-x64\"}]",
            "[{\"identifier\": {\"id\": \"anthropic.claude-code\"}, \"version\": \"2.1.9\"}]",
            "[{\"identifier\": {\"id\": \"anthropic.claude-code\"}, \"version\": \"2.1.9\", \"relativeLocation\": 7}]",
        ];

        foreach (var text in unusable)
        {
            await File.WriteAllTextAsync(Path.Combine(Extensions(bench), "extensions.json"), text);

            await Assert.That(Locate(bench)).IsEqualTo(highest).Because(text);
        }
    }

    /// <summary>
    /// An extensions.json entry that names a folder that is not there, or a path that leaves
    /// the extensions folder, is not taken: the search falls back, and finds nothing when
    /// there is nothing to fall back on.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnExtensionsJsonEntryNamingAMissingFolderOrOneOutsideIsNotTaken()
    {
        using var bench = Bench.Create("outside");
        bench.Variables["PATH"] = string.Empty;

        var parent = Fake(Path.Combine(bench.Profile, ".vscode", "anthropic.claude-code-2.1.900-win32-x64", "resources", "native-binary", "claude.exe"));
        var elsewhere = Fake(bench.Scratch.In("elsewhere", "anthropic.claude-code-2.1.901-win32-x64", "resources", "native-binary", "claude.exe"));
        string[] relatives =
        [
            "anthropic.claude-code-2.1.999-win32-x64",
            @"..\anthropic.claude-code-2.1.900-win32-x64",
            "../anthropic.claude-code-2.1.900-win32-x64",
            Folder(elsewhere),
            ".",
            string.Empty,
        ];

        await Assert.That(File.Exists(parent)).IsTrue();

        foreach (var relative in relatives)
        {
            ExtensionsJson(bench, ("anthropic.claude-code", "2.1.999", relative));

            await Assert.That(Locate(bench)).IsNull().Because(relative);
            await Assert.That(NotFound(bench)).DoesNotContain("Passed over").Because(relative);
        }

        var fallback = Fake(Extension(bench, "anthropic.claude-code-2.1.346-win32-x64"));

        foreach (var relative in relatives)
        {
            ExtensionsJson(bench, ("anthropic.claude-code", "2.1.999", relative));

            await Assert.That(Locate(bench)).IsEqualTo(fallback).Because(relative);
        }
    }

    /// <summary>
    /// A file whose product name is not exactly Claude Code is passed over and named with
    /// what it is: the Claude desktop app's claude.exe names the product Claude, a PE can
    /// carry no version resource, and case counts. Where extensions.json names a folder whose
    /// file is passed over, the highest folder not obsolete is tried next.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ALookAlikeOrAFileWithoutAVersionResourceIsPassedOverAndNamed()
    {
        using var bench = Bench.Create("lookalike");
        bench.Variables["PATH"] = string.Empty;

        var lookAlike = Fake(Extension(bench, ActiveFolder), "Claude");
        ExtensionsJson(bench, ("anthropic.claude-code", "2.1.347", ActiveFolder));

        await Assert.That(FileVersionInfo.GetVersionInfo(lookAlike).ProductName).IsEqualTo("Claude");
        await Assert.That(Locate(bench)).IsNull();
        await Assert.That(NotFound(bench)).Contains($"'{lookAlike}', whose product name is 'Claude'");

        var bare = Fake(Package(DefaultPrefix(bench), "bin", "claude.exe"), productName: null);
        var lowercase = Fake(Package(DefaultPrefix(bench), "node_modules", "@anthropic-ai", "claude-code-win32-x64", "claude.exe"), "claude code");

        await Assert.That(string.IsNullOrEmpty(FileVersionInfo.GetVersionInfo(bare).ProductName)).IsTrue();
        await Assert.That(Locate(bench)).IsNull();

        var refusal = NotFound(bench);

        await Assert.That(refusal).Contains($"'{bare}', whose product name could not be read");
        await Assert.That(refusal).Contains($"'{lowercase}', whose product name is 'claude code'");
        await Assert.That(refusal).Contains($"'{lookAlike}', whose product name is 'Claude'");

        var next = Fake(Extension(bench, "anthropic.claude-code-2.1.348-win32-x64"));

        await Assert.That(Locate(bench)).IsEqualTo(next);
    }

    /// <summary>
    /// PATH comes first and the profile's .local\bin next, before both other routes, and
    /// each takes a claude.exe only when it is Claude Code: a file of another product, or one
    /// with no product name, as an app execution alias has none that can be read, is passed
    /// over, the search goes on, and the refusal names the file. A file --client-exe names is
    /// taken as it is.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task PathAndLocalBinTakeOnlyClaudeCode()
    {
        using var bench = Bench.Create("first");
        var desktop = Fake(bench.Scratch.In("desktop", "claude.exe"), "Claude");
        var script = Stub(bench.Scratch.In("script", "claude.exe"));
        var localBin = Path.Combine(bench.Profile, ".local", "bin", "claude.exe");
        var npm = Fake(Package(DefaultPrefix(bench), "bin", "claude.exe"));
        _ = Fake(Extension(bench, ActiveFolder));
        ExtensionsJson(bench, ("anthropic.claude-code", "2.1.347", ActiveFolder));

        var others = Path.GetDirectoryName(desktop) + ";" + Path.GetDirectoryName(script);
        bench.Variables["PATH"] = others + ";" + bench.Clients;

        await Assert.That(Locate(bench)).IsEqualTo(Path.Combine(bench.Clients, "claude.exe"));

        bench.Variables["PATH"] = others;
        _ = Fake(localBin);

        await Assert.That(Locate(bench)).IsEqualTo(localBin);

        File.Delete(localBin);
        _ = Fake(localBin, "Something else");

        await Assert.That(Locate(bench)).IsEqualTo(npm);

        File.Delete(npm);
        File.Delete(Extension(bench, ActiveFolder));

        await Assert.That(Locate(bench)).IsNull();
        await Assert.That(NotFound(bench)).Contains($" Passed over as not Claude Code: '{desktop}', whose product name is 'Claude'; '{script}', whose product name could not be read; '{localBin}', whose product name is 'Something else'. ");
        await Assert.That(ClientRules.Locate(ClientId.ClaudeCode, Bench.Parse("status", "--name", "demo", "--client-exe", "claude-code=" + script), bench.Machine)).IsEqualTo(script);
    }

    /// <summary>
    /// The npm install comes before the extension, and a refusal names every place looked:
    /// PATH, .local\bin, the package beside each claude.cmd on PATH and in the default prefix,
    /// each once, and the extensions folder.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheNpmInstallComesBeforeTheExtensionAndTheRefusalNamesEveryPlace()
    {
        using var bench = Bench.Create("places");
        var shimA = Prefix(bench, "shim-a");
        var shimB = Prefix(bench, "shim-b");
        var defaultPrefix = DefaultPrefix(bench);

        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(defaultPrefix).FullName, "claude.cmd"), Shim);
        bench.Variables["PATH"] = string.Join(';', shimA, defaultPrefix + @"\", shimB, shimA);

        await Assert.That(Locate(bench)).IsNull();

        var refusal = NotFound(bench);

        await Assert.That(refusal).StartsWith("claude.exe was not found on PATH, in ");
        await Assert.That(refusal).Contains($"'{Path.Combine(bench.Profile, ".local", "bin")}'");
        await Assert.That(refusal).Contains($"'{Path.Combine(bench.Profile, ".vscode", "extensions")}'");
        await Assert.That(refusal).EndsWith("Install it, or name it with --client-exe claude-code=<path>.");

        foreach (var package in new[] { Package(shimA), Package(defaultPrefix), Package(shimB) })
        {
            await Assert.That(Occurrences(refusal, $"'{package}'")).IsEqualTo(1).Because(package);
        }

        await Assert.That(refusal.IndexOf(Package(shimA), StringComparison.Ordinal)).IsLessThan(refusal.IndexOf(Package(defaultPrefix), StringComparison.Ordinal));
        await Assert.That(refusal.IndexOf(Package(defaultPrefix), StringComparison.Ordinal)).IsLessThan(refusal.IndexOf(Package(shimB), StringComparison.Ordinal));

        _ = Fake(Extension(bench, ActiveFolder));
        var npm = Fake(Package(shimB, "bin", "claude.exe"));

        await Assert.That(Locate(bench)).IsEqualTo(npm);
    }

    /// <summary>
    /// describe lists Claude Code's places in the order they are searched: PATH, the
    /// profile's .local\bin, the npm global install, then the VS Code extension, then a word for
    /// all four: a file there counts only with the product name Claude Code.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task DescribeListsThePlacesInTheOrderTheyAreSearched()
    {
        using var output = new MemoryStream();
        using var error = new MemoryStream();

        using (var terminal = new Terminal(output, error))
        {
            Describe.Write(terminal);
        }

        var search = JsonNode.Parse(output.ToArray())!["clients"]!.AsArray()
            .Single(client => (string?)client!["id"] == "claude-code")!["search"]!.AsArray()
            .Select(place => (string)place!)
            .ToList();

        await Assert.That(search.Count).IsEqualTo(4);
        await Assert.That(search[0]).IsEqualTo("PATH, a file whose product name is Claude Code");
        await Assert.That(search[1]).IsEqualTo(@"%USERPROFILE%\.local\bin, a file whose product name is Claude Code");
        await Assert.That(search[2]).StartsWith(@"an npm global install, <prefix>\node_modules\@anthropic-ai\claude-code ");
        await Assert.That(search[2]).Contains(@"%APPDATA%\npm");
        await Assert.That(search[2]).EndsWith("a file whose product name is Claude Code");
        await Assert.That(search[3]).StartsWith(@"the VS Code extension, %USERPROFILE%\.vscode\extensions\");
        await Assert.That(search[3]).Contains("extensions.json");
        await Assert.That(search[3]).Contains(".obsolete");
        await Assert.That(search[3]).EndsWith("a file whose product name is Claude Code");
    }

    private static string? Locate(Bench bench) => ClientRules.Locate(ClientId.ClaudeCode, Plain, bench.Machine);

    private static string NotFound(Bench bench) => ClientRules.NotFound(ClientId.ClaudeCode, Plain, bench.Machine);

    /// <summary>A copy of the fake client's executable whose version resource names the product, or that has none.</summary>
    private static string Fake(string file, string? productName = ClaudeCode) => VersionResources.Write(file, productName);

    /// <summary>The text file npm installs as bin\claude.exe, until the package's install script replaces it.</summary>
    private static string Stub(string file)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "echo \"Error: claude native binary not installed.\" >&2\nexit 126\n");

        return file;
    }

    /// <summary>A folder holding claude.cmd, the way an npm prefix does.</summary>
    private static string Prefix(Bench bench, string name)
    {
        var folder = Directory.CreateDirectory(bench.Scratch.In(name)).FullName;
        File.WriteAllText(Path.Combine(folder, "claude.cmd"), Shim);

        return folder;
    }

    private static string DefaultPrefix(Bench bench) => Path.Combine(bench.Machine.AppData, "npm");

    /// <summary>A path inside the Claude Code npm package of a prefix.</summary>
    private static string Package(string prefix, params string[] parts) =>
        Path.Combine([prefix, "node_modules", "@anthropic-ai", "claude-code", .. parts]);

    private static string Extensions(Bench bench) => Directory.CreateDirectory(Path.Combine(bench.Profile, ".vscode", "extensions")).FullName;

    /// <summary>The bundled claude.exe of an extension folder.</summary>
    private static string Extension(Bench bench, string folder) =>
        Path.Combine(Extensions(bench), folder, "resources", "native-binary", "claude.exe");

    /// <summary>The extension folder a bundled claude.exe is in.</summary>
    private static string Folder(string binary) => Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(binary)))!;

    /// <summary>The extensions folder's index, the way VS Code writes it, with what the search reads of each entry.</summary>
    private static void ExtensionsJson(Bench bench, params (string Id, string Version, string Relative)[] entries) =>
        File.WriteAllText(
            Path.Combine(Extensions(bench), "extensions.json"),
            new JsonArray([.. entries.Select(entry => (JsonNode)new JsonObject
            {
                ["identifier"] = new JsonObject { ["id"] = entry.Id },
                ["version"] = entry.Version,
                ["relativeLocation"] = entry.Relative,
            })]).ToJsonString());

    /// <summary>The folders VS Code has replaced and will delete, the way it lists them.</summary>
    private static void Obsolete(Bench bench, params string[] folders) =>
        File.WriteAllText(
            Path.Combine(Extensions(bench), ".obsolete"),
            new JsonObject([.. folders.Select(folder => new KeyValuePair<string, JsonNode?>(folder, true))]).ToJsonString());

    private static int Occurrences(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;
}
