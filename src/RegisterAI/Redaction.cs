// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.RegularExpressions;

namespace RegisterAI;

/// <summary>Takes the values given with --env, and what a harness repeats of a file it cannot read, out of a harness's words.</summary>
internal static partial class Redaction
{
    /// <summary>What a value is replaced with.</summary>
    public const string Mark = "<redacted>";

    /// <summary>
    /// Replaces every value of three characters or more with <see cref="Mark"/>, as it is
    /// and as a message that repeats it inside quotes writes it, with each backslash and
    /// each double quote escaped by a backslash, which is how Codex's messages quote a
    /// string. Shorter values are left, because they would match too much. What the message
    /// repeats of a file goes first, as <see cref="WithoutFileText"/> says.
    /// </summary>
    /// <param name="text">The words.</param>
    /// <param name="values">The values.</param>
    /// <returns>The words without the values.</returns>
    public static string Apply(string text, IEnumerable<string> values) =>
        values
            .Where(value => value.Length >= 3)
            .Aggregate(WithoutFileText(text), (current, value) => current
                .Replace(Escaped(value), Mark, StringComparison.Ordinal)
                .Replace(value, Mark, StringComparison.Ordinal));

    /// <summary>
    /// Replaces with <see cref="Mark"/> what Codex's error repeats of a config.toml it cannot
    /// read: the text of the line it stopped at, <c>4 | TOKEN = "..."</c>, whose number stays,
    /// and a value of a wrong kind, <c>invalid type: integer `4`, expected a string</c>, whose
    /// kind stays. Either can hold a value RegisterAI was never given: the entry's old one, or
    /// one of another server.
    /// </summary>
    /// <param name="text">The words, with their line ends.</param>
    /// <returns>The words without it.</returns>
    /// <remarks>
    /// Measured 2026-12-25 at codex-cli 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 with
    /// <c>mcp list --json</c>, <c>mcp get</c> and the app-server, for 11 kinds of damage. A
    /// value is taken out up to the last <c>, expected</c> of its line, because it can hold
    /// those words itself.
    /// </remarks>
    public static string WithoutFileText(string text) =>
        WrongKind().Replace(QuotedLine().Replace(text, "$1" + Mark), "$1" + Mark);

    [GeneratedRegex(@"^([ \t]*[0-9]+ \| ?)[^\r\n]+", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLine();

    [GeneratedRegex(@"(invalid (?:type|value): [a-z ]+ )[""`\\](?:[^\r\n]*(?=, expected)|[^\r\n]*)", RegexOptions.CultureInvariant)]
    private static partial Regex WrongKind();

    private static string Escaped(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
