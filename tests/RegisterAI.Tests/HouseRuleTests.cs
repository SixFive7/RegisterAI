// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.RegularExpressions;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The rules of AGENTS.md that hold for the text of the repository's files.</summary>
internal sealed partial class HouseRuleTests
{
    private const string HarnessFolders = "src/RegisterAI/Harnesses/";

    [Test]
    public async Task EverySourceFileHasTheLicenseHeader()
    {
        await Assert.That(await WrongAsync(isSource, text => Header().IsMatch(text) ? [] : ["no header"])).IsEmpty();

        static bool isSource(string file) =>
            Path.GetExtension(file) is ".cs" or ".ps1" or ".csproj" or ".props" or ".slnx"
            || Path.GetFileName(file) is "BannedSymbols.txt" or "pre-commit" or ".editorconfig" or ".gitattributes" or ".gitignore" or "nuget.config";
    }

    [Test]
    public async Task NoTextFileHasACharacterNobodyTypes()
    {
        await Assert.That(await WrongAsync(_ => true, Untyped)).IsEmpty();
        await Assert.That(Untyped("one\ntwo\u2014three \u201Cfour\u201D")).IsEquivalentTo(["2: U+2014", "2: U+201C", "2: U+201D"]);
    }

    [Test]
    public async Task NoBuildFileSuppressesAWarning()
    {
        await Assert.That(await WrongAsync(file => Path.GetExtension(file) is ".csproj" or ".props", text => Suppression().Matches(text).Select(found => found.Value))).IsEmpty();
        await Assert.That(Suppression().IsMatch("<NoWarn>CA1000</NoWarn>")).IsTrue();
    }

    /// <summary>A harness is named in its own folder and in the list, and nowhere else in the product: not in code, a text or a comment.</summary>
    [Test]
    public async Task GeneralCodeNamesNoHarness()
    {
        foreach (var harness in HarnessList.All)
        {
            await Assert.That(await WrongAsync(
                file => file.StartsWith("src/", StringComparison.Ordinal) && !file.StartsWith($"{HarnessFolders}{Folder(harness)}/", StringComparison.Ordinal) && file is not HarnessFolders + "HarnessList.cs",
                text => Naming(text, harness))).IsEmpty();
        }

        await Assert.That(Naming("/// one\n/// Claude Code keeps a lock.\n", Bench.Claude)).IsEquivalentTo(["2: Claude Code"]);
        await Assert.That(Naming("_readCodexSettings(\"codex.exe\")", Bench.Codex)).IsEquivalentTo(["1: Codex", "1: codex"]);
        await Assert.That(Naming("A harness's codexes and an excluded code.", Bench.Codex)).IsEmpty();
    }

    [Test]
    public async Task EveryHarnessHasItsFolderItsLineAndItsPage()
    {
        var files = await RepositoryTree.FilesAsync();
        var folders = files.Where(file => file.StartsWith(HarnessFolders, StringComparison.Ordinal)).Select(file => file[HarnessFolders.Length..].Split('/')).Where(parts => parts.Length > 1).Select(parts => parts[0]).Distinct();

        await Assert.That(folders).IsEquivalentTo(HarnessList.All.Select(Folder));

        foreach (var harness in HarnessList.All)
        {
            await Assert.That(await RepositoryTree.ReadTextAsync($"docs/harnesses/{harness.Info.Id}.md")).StartsWith($"# {harness.Info.Name}\n");
        }
    }

    /// <summary>The folder a harness's class is in, which the build holds its namespace to.</summary>
    private static string Folder(Harness harness) => harness.GetType().Namespace!.Split('.')[^1];

    private static IEnumerable<string> Untyped(string text) => Found(text, UntypedCharacter()).Select(found => $"{found.Line}: U+{(int)found.Text[0]:X4}");

    /// <summary>Where a text has the folder, id, name or program of a harness, as a word or as a part of an identifier.</summary>
    private static IEnumerable<string> Naming(string text, Harness harness)
    {
        string[] words = [Folder(harness), harness.Info.Id, harness.Info.Name, Path.GetFileNameWithoutExtension(harness.Info.Executable)];
        var parts = words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]);
        var named = new Regex($"(?<![A-Za-z])(?i:{string.Join('|', words)})(?![a-z])|(?<=[a-z0-9])(?:{string.Join('|', parts)})(?![a-z])", RegexOptions.CultureInvariant);

        return Found(text, named).Select(found => $"{found.Line}: {found.Text}");
    }

    private static IEnumerable<(int Line, string Text)> Found(string text, Regex what) =>
        text.Split('\n').SelectMany((line, index) => what.Matches(line).Select(found => (index + 1, found.Value)));

    /// <summary>What is wrong in the text files of the repository, a line for each.</summary>
    private static async Task<string> WrongAsync(Func<string, bool> isRead, Func<string, IEnumerable<string>> wrong)
    {
        var lines = new List<string>();
        var read = 0;

        foreach (var file in (await RepositoryTree.FilesAsync()).Where(isRead))
        {
            if (await RepositoryTree.ReadTextAsync(file) is { } text)
            {
                read++;
                lines.AddRange(wrong(text).Select(each => $"{file}: {each}"));
            }
        }

        return read is 0 ? "No file was read." : string.Join('\n', lines);
    }

    [GeneratedRegex(@"\A(?:.*\n)?.*SPDX-FileCopyrightText: 2026 Jori Huisman.*\n.*SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1\.1-MIT-5yr")]
    private static partial Regex Header();

    /// <summary>The en and em dash, the ellipsis, curly quotes, the no-break and the zero-width space, and the byte order mark.</summary>
    [GeneratedRegex(@"[\u2013\u2014\u2026\u2018\u2019\u201C\u201D\u00A0\u200B\uFEFF]")]
    private static partial Regex UntypedCharacter();

    [GeneratedRegex(@"<(NoWarn|WarningsNotAsErrors)\b|<TreatWarningsAsErrors>\s*false", RegexOptions.IgnoreCase)]
    private static partial Regex Suppression();
}
