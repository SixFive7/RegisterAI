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
    /// Replaces every value with <see cref="Mark"/>, the longest first, because one can be part
    /// of another: as it is, and escaped, as a message that repeats it inside quotes writes it.
    /// A value of more lines is looked for line by line, because what is printed can end them
    /// another way. Blanks around a line are not looked for, because what is printed can lose
    /// them, and a line shorter than three characters is left, because it would match too much.
    /// What the message repeats of a file goes before that.
    /// </summary>
    /// <param name="text">The words, whole and with their line ends: a cut or a joined line hides a value from this.</param>
    /// <param name="values">The values.</param>
    /// <returns>The words without the values.</returns>
    public static string Apply(string text, IEnumerable<string> values) =>
        values
            .SelectMany(value => value.Split(['\r', '\n'], StringSplitOptions.TrimEntries))
            .Where(line => line.Length >= 3)
            .OrderByDescending(line => line.Length)
            .Aggregate(WithoutFileText(text), (current, line) => current
                .Replace(line.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t"), Mark, StringComparison.Ordinal)
                .Replace(line, Mark, StringComparison.Ordinal));

    /// <summary>
    /// Replaces with <see cref="Mark"/> what an error repeats of a file that cannot be read:
    /// the text of the line it stopped at, <c>4 | TOKEN = "..."</c>, whose number stays, and a
    /// value of a wrong kind, <c>invalid type: integer `4`, expected a string</c>, whose kind
    /// stays. Either can hold a value RegisterAI was never given: the entry's old one, or one
    /// of another server.
    /// </summary>
    /// <param name="text">The words, with their line ends.</param>
    /// <returns>The words without it.</returns>
    /// <remarks>
    /// A value is taken out up to the last <c>, expected</c> of its line, because it can hold
    /// those words itself.
    /// </remarks>
    private static string WithoutFileText(string text) =>
        WrongKind().Replace(QuotedLine().Replace(text, "$1" + Mark), "$1" + Mark);

    [GeneratedRegex(@"^([ \t]*[0-9]+ \| ?)[^\r\n]+", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLine();

    [GeneratedRegex(@"(invalid (?:type|value): [a-z ]+ )[""`\\](?:[^\r\n]*(?=, expected)|[^\r\n]*)", RegexOptions.CultureInvariant)]
    private static partial Regex WrongKind();
}
