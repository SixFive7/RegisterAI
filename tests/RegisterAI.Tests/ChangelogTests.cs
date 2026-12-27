// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.RegularExpressions;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>CHANGELOG.md has the shape that build\New-ReleaseNotes.ps1 makes a release page of.</summary>
internal sealed partial class ChangelogTests
{
    private const string Legend = """
        | Icon | Meaning | Icon | Meaning |
        |---|---|---|---|
        | ✨ | new capability | 🐛 | fix |
        | 🔧 | behaviour or configuration change | 🔒 | security or permissions |
        | 🗑️ | removal or deprecation | 💥 | breaking, or the reader must act |
        | 📝 | documentation | ✅ | tests and the gate |
        | 📦 | packaging, installer, release pipeline | ⚡ | performance |
        | ♻️ | refactor with no behaviour change | ⬆️ | dependency move |
        """;

    private const string Right = $"""
        # Changelog

        {Legend}

        ## [Unreleased]

        ## [9.9.9] - 2026-01-01

        The first paragraph.

        The second one,
        on two lines.

        ### Added

        - ✨ **A thing was added in 1.2.3.** It is new.

        - ✅ **A test holds it.**
          The rest is
          on more lines.

        ### Fixed

        - 🐛 **A thing was fixed.** It was broken.

        ## [9.9.8] - 2025-12-31

        The release before.
        """;

    private static readonly string[] Icons = [.. Legend.Split('\n').Skip(2).Select(line => line.Split('|', StringSplitOptions.TrimEntries)).SelectMany(cells => new[] { cells[1], cells[3] })];

    private static readonly string[] Groups = ["Added", "Changed", "Deprecated", "Removed", "Fixed", "Security"];

    [Test]
    public async Task TheChangelogHasItsShape()
    {
        var text = await File.ReadAllTextAsync(Path.Combine(RepositoryTree.Root, "CHANGELOG.md"));

        await Assert.That(string.Join('\n', Wrong(text))).IsEmpty();
        await Assert.That(string.Join('\n', Wrong(Right))).IsEmpty();
    }

    [Test]
    [Arguments("✨ **A thing", "🎉 **A thing")]
    [Arguments("- ✨ **A thing", "- **A thing")]
    [Arguments("- ✨ **A thing", "- fix **A thing")]
    [Arguments("**A thing was added in 1.2.3.**", "A thing was added in 1.2.3.")]
    [Arguments("in 1.2.3.**", "in 1.2.3**")]
    [Arguments("in 1.2.3.**", "in 1.2.3. It is new.**")]
    [Arguments("in 1.2.3.**", "in 1.2.3, which is a sentence that goes on for much longer than a headline on a release page may.**")]
    [Arguments("| fix |", "| repair |")]
    [Arguments("## [Unreleased]\n\n", "")]
    [Arguments("## [9.9.9] - 2026-01-01", "## [v9.9.9] - 2026-01-01")]
    [Arguments("## [9.9.9] - 2026-01-01", "## [9.9.9]")]
    [Arguments("## [9.9.8] - 2025-12-31", "## [9.9.9] - 2025-12-31")]
    [Arguments("The release before.", "### Added")]
    [Arguments("### Fixed", "### Improved")]
    [Arguments("### Fixed", "### Added")]
    [Arguments("### Added", "### Security")]
    public async Task AMistakeInTheChangelogIsFound(string right, string wrong) =>
        await Assert.That(Wrong(Right.Replace(right, wrong, StringComparison.Ordinal))).HasSingleItem();

    [Test]
    public async Task TheReleasePageHasALineForEachEntry()
    {
        const string Source = "https://github.com/SixFive7/RegisterAI/blob/v9.9.9/CHANGELOG.md";
        using var scratch = Scratch.Create("notes");

        await File.WriteAllTextAsync(scratch.In("CHANGELOG.md"), Right);

        var run = await NotesAsync(scratch, "9.9.9");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(scratch.In("page.md"))).IsEqualTo($"""
            The first paragraph.

            The second one, on two lines.

            ### Added

            - ✨ **A thing was added in 1.2.3.** [read more]({Source}?plain=1#L23-L23)
            - ✅ **A test holds it.** [read more]({Source}?plain=1#L25-L27)

            ### Fixed

            - 🐛 **A thing was fixed.** [read more]({Source}?plain=1#L31-L31)

            ---

            {Legend}

            The full changelog for this release: [CHANGELOG.md]({Source}#999---2026-01-01)

            """);
    }

    [Test]
    public async Task AVersionWithoutASectionGetsNoReleasePage()
    {
        using var scratch = Scratch.Create("notes");

        await File.WriteAllTextAsync(scratch.In("CHANGELOG.md"), Right);

        var run = await NotesAsync(scratch, "9.9.7");

        await Assert.That(run.ExitCode).IsNotEqualTo(0);
        await Assert.That(run.Error).Contains("no '## [9.9.7]' section");
        await Assert.That(File.Exists(scratch.In("page.md"))).IsFalse();
    }

    private static Task<ChildResult> NotesAsync(Scratch scratch, string version) => Child.RunAsync(
        "pwsh",
        ["-NoProfile", "-File", Path.Combine(RepositoryTree.Root, "build", "New-ReleaseNotes.ps1"), "-Version", version, "-Changelog", scratch.In("CHANGELOG.md"), "-Destination", scratch.In("page.md")],
        TimeSpan.FromMinutes(1));

    private static List<string> Wrong(string changelog)
    {
        var sections = SectionStart().Split(changelog);
        var wrong = new List<string>();

        if (!sections[0].Contains(Legend, StringComparison.Ordinal))
        {
            wrong.Add("The legend is not the table of the twelve icons.");
        }

        if (!sections[1].StartsWith("## [Unreleased]\n", StringComparison.Ordinal))
        {
            wrong.Add("The first section is not [Unreleased].");
        }

        wrong.AddRange(sections.Skip(1).Where(section => !section.StartsWith("## [Unreleased]\n", StringComparison.Ordinal) && !Released().IsMatch(section))
            .Select(section => $"This is not '## [1.2.3] - 2026-01-01' with a paragraph below it: {section.Split('\n')[0]}"));

        wrong.AddRange(Version().Matches(changelog).CountBy(found => found.Value).Where(found => found.Value > 1)
            .Select(found => $"This version has more than one section: {found.Key}"));

        foreach (var section in sections.Skip(1))
        {
            var groups = Group().Matches(section).Select(group => Array.IndexOf(Groups, group.Groups[1].Value)).ToList();

            if (!groups.SequenceEqual(groups.Where(group => group >= 0).Distinct().Order()))
            {
                wrong.Add($"The groups of this section are not those of Keep a Changelog, in order, once each: {section.Split('\n')[0]}");
            }
        }

        wrong.AddRange(changelog.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Where(line =>
            !(Entry().Match(line) is { Success: true } entry && Icons.Contains(entry.Groups[1].Value) && entry.Groups[2].Length <= 100))
            .Select(line => $"This entry does not open with an icon of the legend and a bold headline of one sentence and at most 100 characters: {line}"));

        return wrong;
    }

    [GeneratedRegex("^(?=## )", RegexOptions.Multiline)]
    private static partial Regex SectionStart();

    [GeneratedRegex(@"^## \[\d+\.\d+\.\d+\] - \d{4}-\d{2}-\d{2}\n\n[^#\s-]")]
    private static partial Regex Released();

    [GeneratedRegex(@"^## \[[^]]*\]", RegexOptions.Multiline)]
    private static partial Regex Version();

    [GeneratedRegex("^### (.*)$", RegexOptions.Multiline)]
    private static partial Regex Group();

    /// <summary>A full stop inside the headline has no blank after it, as in a version or a file name.</summary>
    [GeneratedRegex(@"^- (\S+) \*\*((?:[^*.!?]|[.!?](?! ))+\.)\*\*")]
    private static partial Regex Entry();
}
