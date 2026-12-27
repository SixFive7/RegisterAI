// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.RegularExpressions;

namespace RegisterAI.Tests.Support;

/// <summary>Holds errors and advice to words a person knows. A program can show them to somebody who passed no option and sees no document.</summary>
internal static partial class PersonText
{
    private static readonly string[] Options = [.. CommandLine.Options.Select(option => option.Name)];

    public static async Task<EngineResult> CheckedAsync(Task<EngineResult> run)
    {
        var done = await run;

        foreach (var result in done.Results)
        {
            Check([result.Error, .. result.Advice.Select(advice => advice.Text)]);
        }

        return done;
    }

    public static JsonDocument Checked(JsonDocument document)
    {
        if (document.RootElement.TryGetProperty("results", out var results))
        {
            foreach (var result in results.EnumerateArray())
            {
                Check([result.GetProperty("error").GetString(), .. result.GetProperty("advice").EnumerateArray().Select(advice => advice.GetProperty("text").GetString())]);
            }
        }

        return document;
    }

    private static void Check(IEnumerable<string?> texts)
    {
        foreach (var text in texts.OfType<string>())
        {
            if ((Array.Find(Options, option => Regex.IsMatch(text, $"(?<![\\w-]){option}(?![\\w-])")) ?? (ForACaller().Match(text) is { Success: true } found ? found.Value : null)) is { } word)
            {
                throw new InvalidOperationException($"A text for a person says \"{word}\": {text}");
            }
        }
    }

    [GeneratedRegex(@"'(said|manual|ran|error|advice)'|\b(harnessPath|resolvesTo|toolApproval|exitCode|timedOut)\b|\bcaller\b|\bowned root\b|\bcommand given\b|(?<![\w-])ours(-stale)?(?![\w-])|\b(run|by) (register|unregister|status)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ForACaller();
}
