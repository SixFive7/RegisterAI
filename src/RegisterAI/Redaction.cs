// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.RegularExpressions;

namespace RegisterAI;

/// <summary>Takes out of a message what may be a secret: the values of the caller's variables, and text a harness quotes from its file.</summary>
internal static partial class Redaction
{
    public const string Mark = "<redacted>";

    /// <summary>
    /// Replaces every value with <see cref="Mark"/>, as it is and as a message that quotes it
    /// escapes it, the longest first, because one can hold another. A value of more lines is looked
    /// for as a whole and line by line, because what is printed can end them another way. What is
    /// shorter than three characters stays: it would match too much. Call this before the text is cut.
    /// </summary>
    public static string Apply(string text, IEnumerable<string> values) =>
        values
            .SelectMany(value => value.Split(['\r', '\n'], StringSplitOptions.TrimEntries).Append(value.Trim()))
            .Where(part => part.Length >= 3)
            .OrderByDescending(part => part.Length)
            .Aggregate(WithoutFileText(text), (current, part) => current
                .Replace(part.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"), Mark, StringComparison.Ordinal)
                .Replace(part, Mark, StringComparison.Ordinal));

    /// <summary>
    /// Cuts what a message quotes of a harness's own file, which can hold another server's secrets, and keeps
    /// the line number or the type. The last ", expected" ends the quote, because a value can contain one.
    /// </summary>
    private static string WithoutFileText(string text) =>
        WrongKind().Replace(QuotedLine().Replace(text, "$1" + Mark), "$1" + Mark);

    [GeneratedRegex(@"^([ \t]*[0-9]+ \| ?)[^\r\n]+", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLine();

    [GeneratedRegex(@"(invalid (?:type|value): [a-z ]+ )[""`\\](?:[^\r\n]*(?=, expected)|[^\r\n]*)", RegexOptions.CultureInvariant)]
    private static partial Regex WrongKind();
}
