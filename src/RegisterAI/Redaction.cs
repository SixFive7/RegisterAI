// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>Takes the values given with --env out of a client's words.</summary>
internal static class Redaction
{
    /// <summary>What a value is replaced with.</summary>
    public const string Mark = "<redacted>";

    /// <summary>
    /// Replaces every value of three characters or more with <see cref="Mark"/>, as it is
    /// and as a message that repeats it inside quotes writes it, with each backslash and
    /// each double quote escaped by a backslash, which is how Codex's messages quote a
    /// string. Shorter values are left, because they would match too much.
    /// </summary>
    /// <param name="text">The words.</param>
    /// <param name="values">The values.</param>
    /// <returns>The words without the values.</returns>
    public static string Apply(string text, IEnumerable<string> values) =>
        values
            .Where(value => value.Length >= 3)
            .Aggregate(text, (current, value) => current
                .Replace(Escaped(value), Mark, StringComparison.Ordinal)
                .Replace(value, Mark, StringComparison.Ordinal));

    private static string Escaped(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
