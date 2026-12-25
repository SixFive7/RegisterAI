// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
    private const string OnePlace = "src/RegisterAI/ClientProcess.cs";

    /// <summary>What a start in the suite holds while it runs, so that no client's pipes are inheritable meanwhile.</summary>
    private const string HeldBy = "lock (ClientProcess.InheritableEnds)";

    /// <summary><c>CREATE_NO_WINDOW</c>, from winbase.h.</summary>
    private const ulong CreateNoWindow = 0x08000000;

    /// <summary><c>PROC_THREAD_ATTRIBUTE_JOB_LIST</c>, from winbase.h.</summary>
    private const ulong JobListAttribute = 0x0002000D;

    /// <summary><c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c>, from winbase.h.</summary>
    private const ulong HandleListAttribute = 0x00020002;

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
    /// No test in the tree carries a skip attribute, and only the real-client harness
    /// skips at run time, for a client this machine does not have.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task NoTestIsSkipped()
    {
        // Composed so that this file does not match its own scan.
        var attribute = "[" + "Skip";
        var call = "Skip" + ".";
        const string Allowed = "tests/RegisterAI.Tests/Support/RealClients.cs";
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
    /// Every process the tree starts is started without a console window and reads
    /// the child's output as UTF-8, and the product's readers turn to no other encoding
    /// for a byte order mark. The product starts its clients in one place,
    /// <c>ClientProcess</c>, with the one <c>CreateProcessW</c> call in the tree, which
    /// passes <c>CREATE_NO_WINDOW</c> and stands beside the job list and the handle list.
    /// </summary>
    /// <remarks>
    /// Redirecting the streams does not suppress the window: from a parent with no
    /// console, a child started without the flag opens a terminal on the screen. And
    /// a child's output decoded with the console code page turns a non-ASCII path
    /// into question marks, which then reads as somebody else's path. A client
    /// started without the job list stays running when RegisterAI is ended, or
    /// suspended for good when that happens during its start, and one started without
    /// the handle list gets every handle RegisterAI may pass on. The product's ban list
    /// refuses <c>Process</c> and <c>ProcessStartInfo</c>, which can start nothing into a
    /// job; what this scan reads is the start that is left.
    /// </remarks>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryProcessLaunchHidesItsWindowAndReadsUtf8()
    {
        var offenders = new List<string>();
        var sites = 0;
        var creations = new List<string>();

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(IsCodeFile))
        {
            var lines = (await RepositoryTree.ReadTextAsync(file) ?? string.Empty).Split('\n');

            foreach (var (line, offence) in LaunchOffences(file, lines))
            {
                sites++;

                if (CreationSite().IsMatch(lines[line - 1]))
                {
                    creations.Add($"{file}:{line}");
                }

                if (offence is not null)
                {
                    offenders.Add($"{file}:{line}: {offence}");
                }
            }
        }

        await Assert.That(string.Join(Environment.NewLine, offenders)).IsEmpty();
        await Assert.That(sites).IsGreaterThan(1);
        await Assert.That(creations.Count).IsEqualTo(1);
        await Assert.That(creations[0]).StartsWith(OnePlace + ":");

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

        // The controls for the product's own start: as it stands, without the flag, the
        // job list, the handle list or the UTF-8 readers, and in another file.
        string[] client =
        [
            "private const uint NoWindow = 0x08000000;",
            "private const nuint JobList = 0x0002000D;",
            "private const nuint HandleList = 0x00020002;",
            "Output = new StreamReader(output, _outputCheck.Utf8, detectEncodingFromByteOrderMarks: false);",
            "_ = UpdateProcThreadAttribute(attributes, 0, HandleList, handles, size, 0, 0);",
            "_ = UpdateProcThreadAttribute(attributes, 0, JobList, jobs, size, 0, 0);",
            "if (!Create" + "ProcessW(application, line, 0, 0, true,",
            "    ExtendedStartupInfo | NoWindow, block, folder, &startup, out var created))",
            "private static partial bool Create" + "ProcessW(string? application, char* line);",
        ];

        string? without(string file, params string[] dropped) =>
            LaunchOffences(file, [.. client.Select(line => dropped.Aggregate(line, (text, part) => text.Replace(part, string.Empty, StringComparison.Ordinal)))]).Single().Offence;

        await Assert.That(without(OnePlace)).IsNull();
        await Assert.That(without(OnePlace, " | NoWindow")!).Contains("CREATE_NO_WINDOW");
        await Assert.That(without(OnePlace, "JobList, ")!).Contains("job");
        await Assert.That(without(OnePlace, "HandleList, ")!).Contains("three");
        await Assert.That(without(OnePlace, ", _outputCheck.Utf8")!).Contains("UTF-8");
        await Assert.That(without(OnePlace, ", detectEncodingFromByteOrderMarks: false")!).Contains("byte order mark");
        await Assert.That(LaunchOffences(OnePlace, [.. client.Select(line => line.Replace("ByteOrderMarks: false", "ByteOrderMarks: true", StringComparison.Ordinal))]).Single().Offence!).Contains("byte order mark");
        await Assert.That(without("src/RegisterAI/Runner.cs")!).Contains(OnePlace);
        await Assert.That(without("tests/A.cs", " | NoWindow")!).Contains("CREATE_NO_WINDOW");
        await Assert.That(without("tests/A.cs", "JobList, ")).IsNull();
        await Assert.That(LaunchOffences("src/RegisterAI/A.cs", ["Shell" + "ExecuteExW(ref info);"]).Single().Offence!).Contains(OnePlace);
    }

    /// <summary>
    /// A start in the suite's own process, which hands its program every handle this process
    /// may hand on, holds <see cref="HeldBy"/>: while a client's start in another test holds
    /// the client's ends of its pipes as inheritable, such a program would take them and
    /// hold that client's output open for as long as it runs. The fake client is a process
    /// of its own and is not read.
    /// </summary>
    /// <remarks>
    /// Each block around a start is read back from the call, through the braces, to the line
    /// that opens it. Not seen: a start in a lambda that runs after the block it is written
    /// in, and one through a <c>Process</c> object's own <c>Start</c>.
    /// </remarks>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryStartInTheSuiteWaitsWhileAClientsPipesCanBeInherited()
    {
        var unheld = new List<string>();
        var starts = 0;

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(file => file.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var lines = (await RepositoryTree.ReadTextAsync(file) ?? string.Empty).Split('\n');

            foreach (var (line, held) in InheritingStarts(file, lines))
            {
                starts++;

                if (!held)
                {
                    unheld.Add($"{file}:{line}: starts a program that may take a client's pipes, outside {HeldBy}");
                }
            }
        }

        await Assert.That(string.Join(Environment.NewLine, unheld)).IsEmpty();
        await Assert.That(starts).IsGreaterThan(1);

        // The controls: a start held, held around a block within, in no lock, in another
        // lock, and one in the fake client, which is not read.
        string[] inLock = [HeldBy, "{", "    process = Process" + ".Start(start);", "}"];
        string[] within = [HeldBy, "{", "    if (ready)", "    {", "        process = Process" + ".Start(start);", "    }", "}"];
        string[] bare = ["try", "{", "    using var process = Process" + ".Start(start);", "}"];
        string[] other = ["lock (gate)", "{", "    process = Process" + ".Start(start);", "}"];

        await Assert.That(InheritingStarts("tests/RegisterAI.Tests/A.cs", inLock).Single().Held).IsTrue();
        await Assert.That(InheritingStarts("tests/RegisterAI.Tests/A.cs", within).Single().Held).IsTrue();
        await Assert.That(InheritingStarts("tests/RegisterAI.Tests/A.cs", bare).Single().Held).IsFalse();
        await Assert.That(InheritingStarts("tests/RegisterAI.Tests/A.cs", other).Single().Held).IsFalse();
        await Assert.That(InheritingStarts("tests/FakeClient/A.cs", bare)).IsEmpty();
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
    /// initializer. A <c>CreateProcess</c> call's flags are read up to the end of the
    /// call, and the job list, the handle list and the UTF-8 readers from the file it
    /// stands in, a byte order mark turning none of them to another encoding; a constant
    /// counts by the value the file gives it. In the product only
    /// <see cref="OnePlace"/> starts a process.
    /// </summary>
    private static List<(int Line, string? Offence)> LaunchOffences(string file, string[] lines)
    {
        var sites = new List<(int, string?)>();
        var product = file.StartsWith("src/", StringComparison.Ordinal);
        var constants = lines
            .Select(line => Constant().Match(line))
            .Where(match => match.Success)
            .GroupBy(match => match.Groups[1].Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => ulong.Parse(group.First().Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture), StringComparer.Ordinal);

        bool names(string text, ulong value) =>
            text.Contains(string.Create(CultureInfo.InvariantCulture, $"0x{value:X8}"), StringComparison.OrdinalIgnoreCase)
            || constants.Any(constant => constant.Value == value && Regex.IsMatch(text, $@"\b{constant.Key}\b"));

        bool attribute(ulong value) =>
            lines.Any(line => line.Contains("UpdateProcThreadAttribute(", StringComparison.Ordinal) && names(line, value));

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];

            if (LaunchSite().IsMatch(line))
            {
                var settings = string.Join('\n', lines.Skip(index).Take(30).TakeWhile((each, offset) => offset is 0 || !each.TrimStart().StartsWith('}')));
                var hidden = settings.Contains("CreateNoWindow = true", StringComparison.Ordinal)
                    || settings.Contains("CreateNoWindow = $true", StringComparison.Ordinal);
                var utf8 = settings.Contains("StandardOutputEncoding = ", StringComparison.Ordinal);

                sites.Add((index + 1, (product, hidden, utf8) switch
                {
                    (true, _, _) => "starts a process in the product, which starts its clients in " + OnePlace + " and nowhere else",
                    (_, false, _) => "starts a process without CreateNoWindow",
                    (_, true, false) => "starts a process without reading its output as UTF-8",
                    _ => null,
                }));
            }
            else if (CreationSite().IsMatch(line) && !Declaration().IsMatch(line))
            {
                var call = new StringBuilder();
                var depth = 0;

                foreach (var each in lines.Skip(index).Take(10))
                {
                    _ = call.Append(each).Append('\n');
                    depth += each.Count(character => character is '(') - each.Count(character => character is ')');

                    if (depth <= 0)
                    {
                        break;
                    }
                }

                var readers = lines.Where(each => each.Contains("new StreamReader(", StringComparison.Ordinal)).ToList();
                string? creation()
                {
                    if (product && file != OnePlace)
                    {
                        return "starts a process in the product, which starts its clients in " + OnePlace + " and nowhere else";
                    }

                    if (!names(call.ToString(), CreateNoWindow))
                    {
                        return "starts a process without CREATE_NO_WINDOW";
                    }

                    if (!product)
                    {
                        return null;
                    }

                    if (!attribute(JobListAttribute))
                    {
                        return "starts a client without the job list, so it outlives RegisterAI";
                    }

                    if (!attribute(HandleListAttribute))
                    {
                        return "starts a client without the handle list, so it gets more than its three handles";
                    }

                    if (readers.Count is 0 || readers.Any(each => !each.Contains("Utf8", StringComparison.Ordinal)))
                    {
                        return "starts a client without reading its output as UTF-8";
                    }

                    return readers.Any(each => !each.Contains("detectEncodingFromByteOrderMarks: false)", StringComparison.Ordinal))
                        ? "starts a client whose output a byte order mark would turn to another encoding"
                        : null;
                }

                sites.Add((index + 1, creation()));
            }
            else if (product && OtherStart().IsMatch(line))
            {
                sites.Add((index + 1, "starts a process in the product, which starts its clients in " + OnePlace + " and nowhere else"));
            }
        }

        return sites;
    }

    /// <summary>
    /// Each start in the test project, whose process is the suite's own, with whether a
    /// block it stands in is opened by <see cref="HeldBy"/>: the block's line is the brace's
    /// own, or the one above a brace that stands alone.
    /// </summary>
    private static List<(int Line, bool Held)> InheritingStarts(string file, string[] lines)
    {
        var starts = new List<(int, bool)>();

        if (!file.StartsWith("tests/RegisterAI.Tests/", StringComparison.Ordinal))
        {
            return starts;
        }

        for (var index = 0; index < lines.Length; index++)
        {
            if (!InheritingStart().IsMatch(lines[index]))
            {
                continue;
            }

            var held = false;
            var depth = 0;

            for (var back = index - 1; back >= 0 && !held; back--)
            {
                for (var at = lines[back].Length - 1; at >= 0 && !held; at--)
                {
                    if (lines[back][at] is '}')
                    {
                        depth++;
                    }
                    else if (lines[back][at] is '{' && depth > 0)
                    {
                        depth--;
                    }
                    else if (lines[back][at] is '{')
                    {
                        var opener = lines[back].Trim() is "{" && back > 0 ? lines[back - 1] : lines[back];

                        held = opener.Contains(HeldBy, StringComparison.Ordinal);
                    }
                }
            }

            starts.Add((index + 1, held));
        }

        return starts;
    }

    [GeneratedRegex(@"\bProcess\.Start\s*\(")]
    private static partial Regex InheritingStart();

    [GeneratedRegex(@"new\s+ProcessStartInfo\b|ProcessStartInfo\]::new\(")]
    private static partial Regex LaunchSite();

    [GeneratedRegex(@"\bCreateProcess\w*\s*\(")]
    private static partial Regex CreationSite();

    [GeneratedRegex(@"\b(partial|extern)\b")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\b(ShellExecute\w*|WinExec)\s*\(|\bProcess\.Start\s*\(")]
    private static partial Regex OtherStart();

    [GeneratedRegex(@"\bconst\s+\w+\s+(\w+)\s*=\s*0x([0-9A-Fa-f]+)\s*;")]
    private static partial Regex Constant();

    [GeneratedRegex(@"\b(Reg(Set|Create|Delete|Copy|Load|Unload|Restore|Save|Replace|Rename|Override)\w*|SH(Set|Delete|Copy|RegSet|RegWrite|RegCreate|RegDelete)\w*|(Nt|Zw)(SetValue|Create|Delete|DeleteValue|Rename|Load|Restore|Save|Replace)Key)\b")]
    private static partial Regex NativeRegistryWriter();

    [GeneratedRegex(@"<(NoWarn|WarningsNotAsErrors)\b|<TreatWarningsAsErrors>\s*false", RegexOptions.IgnoreCase)]
    private static partial Regex SuppressionInBuildFile();
}
