// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.RegularExpressions;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The house rules a build can hold, read from the tree as text. Each test carries a
/// positive control, because a scan that matches nothing reports a clean tree whether
/// or not the tree is clean.
/// </summary>
internal sealed partial class HouseRuleTests
{
    /// <summary>The licence identifier every source file names.</summary>
    private const string LicenseLine = "SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr";

    /// <summary>The one file in the product that starts a process.</summary>
    private const string OnePlace = "src/RegisterAI/HarnessProcess.cs";

    /// <summary>Where each harness has a folder of its own.</summary>
    private const string HarnessFolders = "src/RegisterAI/Harnesses/";

    /// <summary>Extensions that carry the header.</summary>
    private static readonly string[] HeaderedExtensions = [".cs", ".ps1", ".csproj", ".props", ".targets", ".slnx"];

    /// <summary>File names that carry the header whatever their extension.</summary>
    private static readonly string[] HeaderedNames =
        ["BannedSymbols.txt", "pre-commit", ".editorconfig", ".gitattributes", ".gitignore", "nuget.config"];

    /// <summary>
    /// Characters a person does not type on a keyboard and a text generator does:
    /// the en and em dash, the ellipsis, curly quotes of both kinds, the no-break
    /// space, the zero-width space and the byte order mark. Built from code points so
    /// this file does not carry what it forbids.
    /// </summary>
    private static readonly char[] UntypedCharacters =
        [.. new[] { 0x2013, 0x2014, 0x2026, 0x2018, 0x2019, 0x201C, 0x201D, 0x00A0, 0x200B, 0xFEFF }.Select(code => (char)code)];

    /// <summary>Every source file carries the two-line SPDX header in its first five lines.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EverySourceFileCarriesTheTwoLineSpdxHeader()
    {
        var offenders = new List<string>();
        var checkedFiles = 0;

        foreach (var file in await RepositoryTree.FilesAsync())
        {
            var name = Path.GetFileName(file);

            if (!HeaderedExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)
                && !HeaderedNames.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            checkedFiles++;

            if (!HasHeader(await RepositoryTree.ReadTextAsync(file) ?? string.Empty))
            {
                offenders.Add(file);
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(checkedFiles).IsGreaterThan(10);

        // The control: the predicate refuses a file without the header, and one
        // whose header is below the fifth line.
        await Assert.That(HasHeader("namespace X;\n")).IsFalse();
        await Assert.That(HasHeader("1\n2\n3\n4\n5\n// SPDX-FileCopyrightText: 2026 Jori Huisman\n// " + LicenseLine + "\n")).IsFalse();
        await Assert.That(HasHeader("// SPDX-FileCopyrightText: 2026 Jori Huisman\n// " + LicenseLine + "\n")).IsTrue();
    }

    /// <summary>
    /// No test in the tree carries a skip attribute, and only the real-harness harness
    /// skips at run time, for a harness this machine does not have.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NoTestIsSkipped()
    {
        // Composed so that this file does not match its own scan.
        var attribute = "[" + "Skip";
        var call = "Skip" + ".";
        const string Allowed = "tests/RegisterAI.Tests/Support/RealHarnesses.cs";
        var offenders = new List<string>();

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(file => file.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var text = await RepositoryTree.ReadTextAsync(file) ?? string.Empty;

            if (text.Contains(attribute, StringComparison.Ordinal) || (file != Allowed && text.Contains(call, StringComparison.Ordinal)))
            {
                offenders.Add(file);
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(("    " + attribute + "(\"later\")]").Contains(attribute, StringComparison.Ordinal)).IsTrue();
        await Assert.That((await RepositoryTree.ReadTextAsync(Allowed))!).Contains(call + "Test(");
    }

    /// <summary>No text file carries a character a person does not type.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NoTextFileCarriesACharacterAPersonDoesNotType()
    {
        var offenders = new List<string>();
        var textFiles = 0;

        foreach (var file in await RepositoryTree.FilesAsync())
        {
            if (await RepositoryTree.ReadTextAsync(file) is not { } text)
            {
                continue;
            }

            textFiles++;
            offenders.AddRange(UntypedIn(text).Select(where => $"{file}:{where}"));
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(textFiles).IsGreaterThan(10);

        // The control: each forbidden character is found where it was planted.
        foreach (var character in UntypedCharacters)
        {
            var planted = "line one\nso" + character + " it goes\n";

            await Assert.That(UntypedIn(planted)).IsEquivalentTo([string.Create(CultureInfo.InvariantCulture, $"2: U+{(int)character:X4}")]);
        }

        await Assert.That(UntypedIn("plain -- text, 'quoted' and \"quoted\"...\n")).IsEmpty();
    }

    /// <summary>
    /// Every process the tree starts is started without a console window and reads the
    /// child's output as UTF-8, and the product starts its harnesses in one place,
    /// <c>HarnessProcess</c>, which reads bytes and decodes them itself.
    /// </summary>
    /// <remarks>
    /// Redirecting the streams does not suppress the window: from a parent with no
    /// console, a child started without the flag opens a terminal on the screen. And
    /// a child's output decoded with the console code page turns a non-ASCII path
    /// into question marks, which then reads as somebody else's path.
    /// </remarks>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryProcessLaunchHidesItsWindowAndReadsUtf8()
    {
        var offenders = new List<string>();
        var sites = new List<string>();

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(IsCodeFile))
        {
            var lines = (await RepositoryTree.ReadTextAsync(file) ?? string.Empty).Split('\n');

            foreach (var (line, offence) in LaunchOffences(file, lines))
            {
                sites.Add(file);

                if (offence is not null)
                {
                    offenders.Add($"{file}:{line}: {offence}");
                }
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(sites.Count).IsGreaterThan(1);
        await Assert.That(sites.Count(file => file is OnePlace)).IsEqualTo(1);

        // The controls, one per missing setting and one with both.
        string[] bare = ["var start = new Process" + "StartInfo(\"git\")", "{", "    UseShellExecute = false,", "};"];
        string[] windowOnly = ["var start = new Process" + "StartInfo(\"git\")", "{", "    CreateNoWindow = true,", "};"];
        string[] both = ["var start = new Process" + "StartInfo(\"git\")", "{", "    CreateNoWindow = true,", "    StandardOutputEncoding = Utf8,", "};"];
        string[] script = ["$start = [System.Diagnostics.Process" + "StartInfo]::new('git')", "$start.UseShellExecute = $false"];

        await Assert.That(LaunchOffences("tests/A.cs", bare).Single().Offence).IsNotNull();
        await Assert.That(LaunchOffences("tests/A.cs", windowOnly).Single().Offence!).Contains("UTF-8");
        await Assert.That(LaunchOffences("tests/A.cs", both).Single().Offence).IsNull();
        await Assert.That(LaunchOffences("build/A.ps1", script).Single().Offence).IsNotNull();
        await Assert.That(LaunchOffences("src/RegisterAI/A.cs", both).Single().Offence!).Contains(OnePlace);

        await Assert.That(LaunchOffences(OnePlace, windowOnly).Single().Offence).IsNull();
        await Assert.That(LaunchOffences(OnePlace, bare).Single().Offence).IsNotNull();
        await Assert.That(LaunchOffences("src/RegisterAI/A.cs", ["Process" + ".Start(start);"]).Single().Offence!).Contains(OnePlace);
        await Assert.That(LaunchOffences("tests/A.cs", ["Create" + "ProcessW(application, line);"]).Single().Offence).IsNotNull();
        await Assert.That(LaunchOffences(OnePlace, ["Shell" + "ExecuteExW(ref info);"]).Single().Offence).IsNotNull();
    }

    /// <summary>Warnings are errors, and no build file suppresses one.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WarningsAreErrorsAndNoBuildFileSuppressesOne()
    {
        var props = await File.ReadAllTextAsync(Path.Combine(RepositoryTree.Root, "Directory.Build.props"));

        await Assert.That(props).Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>");
        await Assert.That(props).Contains("build\\BannedSymbols.txt");

        var offenders = new List<string>();
        var buildFiles = 0;

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(IsBuildFile))
        {
            buildFiles++;

            var text = await RepositoryTree.ReadTextAsync(file) ?? string.Empty;

            if (SuppressionInBuildFile().IsMatch(text))
            {
                offenders.Add(file);
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(buildFiles).IsGreaterThanOrEqualTo(3);

        // The control.
        await Assert.That(SuppressionInBuildFile().IsMatch("<PropertyGroup><NoWarn>CA1000</NoWarn></PropertyGroup>")).IsTrue();
        await Assert.That(SuppressionInBuildFile().IsMatch("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>")).IsTrue();
    }

    /// <summary>
    /// RegisterAI writes nothing in the registry. The product's ban list refuses every
    /// managed member that writes a key or a value, or opens one for writing; this test
    /// holds that the list keeps them, and reads the product for a native registry
    /// writer, which no analyzer sees.
    /// </summary>
    /// <remarks>
    /// Not seen: a writer reached through COM or WMI, and a function name put together
    /// at run time.
    /// </remarks>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheProductWritesNothingInTheRegistry()
    {
        var bans = await RepositoryTree.ReadTextAsync("src/RegisterAI/BannedSymbols.txt") ?? string.Empty;

        foreach (var member in new[]
        {
            "M:Microsoft.Win32.RegistryKey.SetValue(", "M:Microsoft.Win32.RegistryKey.CreateSubKey(", "M:Microsoft.Win32.RegistryKey.DeleteSubKey(",
            "M:Microsoft.Win32.RegistryKey.DeleteSubKeyTree(", "M:Microsoft.Win32.RegistryKey.DeleteValue(", "M:Microsoft.Win32.RegistryKey.SetAccessControl(",
            "M:Microsoft.Win32.RegistryKey.OpenSubKey(System.String,System.Boolean)", "M:Microsoft.Win32.Registry.SetValue(",
            "M:System.Environment.SetEnvironmentVariable(System.String,System.String,System.EnvironmentVariableTarget)",
        })
        {
            await Assert.That(bans).Contains(member);
        }

        var offenders = new List<string>();
        var files = 0;

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(file => file.StartsWith("src/", StringComparison.Ordinal) && file.EndsWith(".cs", StringComparison.Ordinal)))
        {
            files++;

            var lines = (await RepositoryTree.ReadTextAsync(file) ?? string.Empty).Split('\n');

            for (var index = 0; index < lines.Length; index++)
            {
                if (NativeRegistryWriter().Match(lines[index]) is { Success: true } found)
                {
                    offenders.Add($"{file}:{index + 1}: {found.Value}, a native registry writer");
                }
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(files).IsGreaterThan(10);

        // The controls: a native writer as a declaration, an entry point and a call, and
        // what reads or only looks alike.
        string[] writers =
        [
            "private static partial int RegSetValueExW(nint key, string name, int reserved, int kind, byte* data, int size);",
            "[LibraryImport(\"advapi32.dll\", EntryPoint = \"RegCreateKeyExW\")]",
            "_ = SHSetValueW(key, sub, name, kind, data, size);",
            "_ = RegDeleteTreeW(key, null);",
            "private static extern int NtSetValueKey(nint key);",
        ];
        string[] readers =
        [
            "using var opened = hive.OpenSubKey(key);",
            "_ = RegQueryValueExW(key, name, 0, out var kind, data, ref size);",
            "public static int RegisterAll()",
            "var options = RegexOptions.IgnoreCase;",
        ];

        foreach (var line in writers)
        {
            await Assert.That(NativeRegistryWriter().IsMatch(line)).IsTrue();
        }

        foreach (var line in readers)
        {
            await Assert.That(NativeRegistryWriter().IsMatch(line)).IsFalse();
        }
    }

    /// <summary>
    /// The product names a harness in its own folder and in the list, and nowhere else: not in
    /// code, a text or a comment. A fact about one stands in its folder.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task GeneralCodeNamesNoHarness()
    {
        var offenders = new List<string>();
        var files = 0;

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(file => file.StartsWith("src/", StringComparison.Ordinal) && file is not HarnessFolders + "HarnessList.cs"))
        {
            files++;

            var others = HarnessList.All.Where(harness => !file.StartsWith($"{HarnessFolders}{FolderOf(harness)}/", StringComparison.Ordinal));

            offenders.AddRange(Naming(await RepositoryTree.ReadTextAsync(file) ?? string.Empty, others).Select(where => $"{file}:{where}"));
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(files).IsGreaterThan(10);

        // The controls: a comment, a text, an identifier and a variable, and words that only look alike.
        await Assert.That(Naming("/// one\n/// Claude Code keeps a lock.\n", HarnessList.All)).IsEquivalentTo(["2: Claude Code"]);
        await Assert.That(Naming("var text = \"in codex.exe\";", HarnessList.All)).IsEquivalentTo(["1: codex"]);
        await Assert.That(Naming("var asked = _readCodexSettings;", HarnessList.All)).IsEquivalentTo(["1: Codex"]);
        await Assert.That(Naming("machine.Variable(\"CLAUDE_CONFIG_DIR\")", HarnessList.All)).IsEquivalentTo(["1: CLAUDE"]);
        await Assert.That(Naming("Codex reads it.", [Bench.Claude])).IsEmpty();
        await Assert.That(Naming("A harness's codexes, a handshake and an excluded code.", HarnessList.All)).IsEmpty();
    }

    /// <summary>A harness is a folder, a line in the list and a page: no folder is left out of the list, and no harness in it lacks its page.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryHarnessHasItsFolderItsLineAndItsPage()
    {
        const string Pages = "docs/harnesses/";
        var files = await RepositoryTree.FilesAsync();
        var folders = files.Where(file => file.StartsWith(HarnessFolders, StringComparison.Ordinal)).Select(file => file[HarnessFolders.Length..].Split('/')).Where(parts => parts.Length > 1).Select(parts => parts[0]);

        await Assert.That(string.Join(' ', folders.Distinct())).IsEqualTo(string.Join(' ', HarnessList.All.Select(FolderOf).Order(StringComparer.Ordinal)));

        // docs/clients.md is the one page of before; the pages of each harness take its place.
        if (!files.Contains("docs/clients.md"))
        {
            var titles = await Task.WhenAll(files.Where(file => file.StartsWith(Pages, StringComparison.Ordinal)).Select(async file => (await RepositoryTree.ReadTextAsync(file))?.Split('\n')[0].TrimEnd()));

            await Assert.That(string.Join(Environment.NewLine, HarnessList.All.Select(harness => "# " + harness.Info.Name).Except(titles))).IsEmpty();
        }
    }

    /// <summary>The folder a harness's class is in, which the build holds its namespace to.</summary>
    private static string FolderOf(Harness harness) => harness.GetType().Namespace!.Split('.')[^1];

    /// <summary>Each line that has a harness's folder, id, name or program as a word or as a part of an identifier.</summary>
    private static List<string> Naming(string text, IEnumerable<Harness> harnesses)
    {
        var words = harnesses
            .SelectMany(harness => new[] { FolderOf(harness), harness.Info.Id, harness.Info.Name, Path.GetFileNameWithoutExtension(harness.Info.Executable) })
            .Select(Regex.Escape)
            .ToList();
        var parts = words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]);
        var named = new Regex($"(?<![A-Za-z])(?i:{string.Join('|', words)})(?![a-z])|(?<=[a-z0-9])(?:{string.Join('|', parts)})(?![a-z])", RegexOptions.CultureInvariant);

        return [.. text.Split('\n').Select((line, index) => (Number: index + 1, Found: named.Match(line))).Where(each => each.Found.Success).Select(each => $"{each.Number}: {each.Found.Value}")];
    }

    private static bool HasHeader(string text)
    {
        var head = string.Join('\n', text.Split('\n').Take(5));

        return head.Contains("SPDX-FileCopyrightText: ", StringComparison.Ordinal)
            && head.Contains(LicenseLine, StringComparison.Ordinal);
    }

    private static List<string> UntypedIn(string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n');

        for (var index = 0; index < lines.Length; index++)
        {
            foreach (var character in lines[index].Where(character => UntypedCharacters.Contains(character)).Distinct())
            {
                found.Add(string.Create(CultureInfo.InvariantCulture, $"{index + 1}: U+{(int)character:X4}"));
            }
        }

        return found;
    }

    private static bool IsCodeFile(string file) =>
        file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".ps1", StringComparison.Ordinal);

    private static bool IsBuildFile(string file) =>
        file.EndsWith(".props", StringComparison.Ordinal)
        || file.EndsWith(".targets", StringComparison.Ordinal)
        || file.EndsWith(".csproj", StringComparison.Ordinal);

    /// <summary>
    /// Each place a process start is configured, with what it lacks, or null when it
    /// lacks nothing. A <c>ProcessStartInfo</c>'s settings are read up to the end of its
    /// initializer. Windows' own calls for a start are used nowhere, and in the product only
    /// <see cref="OnePlace"/> starts a process.
    /// </summary>
    private static List<(int Line, string? Offence)> LaunchOffences(string file, string[] lines)
    {
        const string Elsewhere = "starts a process in the product, which starts its harnesses in " + OnePlace + " and nowhere else";
        var sites = new List<(int, string?)>();
        var product = file.StartsWith("src/", StringComparison.Ordinal);

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];

            if (LaunchSite().IsMatch(line))
            {
                var settings = string.Join('\n', lines.Skip(index).Take(30).TakeWhile((each, offset) => offset is 0 || !each.TrimStart().StartsWith('}')));
                var hidden = settings.Contains("CreateNoWindow = true", StringComparison.Ordinal)
                    || settings.Contains("CreateNoWindow = $true", StringComparison.Ordinal);
                var utf8 = product || settings.Contains("StandardOutputEncoding = ", StringComparison.Ordinal);

                sites.Add((index + 1, (product && file is not OnePlace, hidden, utf8) switch
                {
                    (true, _, _) => Elsewhere,
                    (_, false, _) => "starts a process without CreateNoWindow",
                    (_, true, false) => "starts a process without reading its output as UTF-8",
                    _ => null,
                }));
            }
            else if (NativeStart().IsMatch(line))
            {
                sites.Add((index + 1, "starts a process past ProcessStartInfo"));
            }
            else if (product && file is not OnePlace && ManagedStart().IsMatch(line))
            {
                sites.Add((index + 1, Elsewhere));
            }
        }

        return sites;
    }

    [GeneratedRegex(@"new\s+ProcessStartInfo\b|ProcessStartInfo\]::new\(")]
    private static partial Regex LaunchSite();

    [GeneratedRegex(@"\b(CreateProcess\w*|ShellExecute\w*|WinExec)\s*\(")]
    private static partial Regex NativeStart();

    [GeneratedRegex(@"\bProcess\.Start\s*\(")]
    private static partial Regex ManagedStart();

    [GeneratedRegex(@"\b(Reg(Set|Create|Delete|Copy|Load|Unload|Restore|Save|Replace|Rename|Override)\w*|SH(Set|Delete|Copy|RegSet|RegWrite|RegCreate|RegDelete)\w*|(Nt|Zw)(SetValue|Create|Delete|DeleteValue|Rename|Load|Restore|Save|Replace)Key)\b")]
    private static partial Regex NativeRegistryWriter();

    [GeneratedRegex(@"<(NoWarn|WarningsNotAsErrors)\b|<TreatWarningsAsErrors>\s*false", RegexOptions.IgnoreCase)]
    private static partial Regex SuppressionInBuildFile();
}
