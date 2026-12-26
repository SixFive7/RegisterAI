// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>Parts of a published result document as short text, for assertions that hold their order.</summary>
internal static class ResultText
{
    /// <summary>
    /// How the tools of an entry or a status result are approved and its two time limits, in
    /// that order, '-' for one that is not set, <c>null</c> where it has no settings, or why
    /// they could not be read.
    /// </summary>
    /// <param name="holder">The entry or the result.</param>
    /// <returns>The text.</returns>
    public static string Settings(JsonElement holder)
    {
        var settings = holder.GetProperty("settings");

        if (settings.ValueKind is JsonValueKind.Null)
        {
            return "null";
        }

        if (settings.GetProperty("error").ValueKind is JsonValueKind.String)
        {
            return "unread: " + settings.GetProperty("error").GetString();
        }

        var approval = holder.GetProperty("toolApproval").GetString();

        return string.Join(' ', approval is "none" ? "-" : approval, of("startupTimeout"), of("toolTimeout"));

        string of(string name) => settings.GetProperty(name) is { ValueKind: JsonValueKind.Number } number ? number.GetDouble().ToString(CultureInfo.InvariantCulture) : "-";
    }

    /// <summary>
    /// Every result as a line: the harness's name, what was done, the state, the approval with
    /// the time limits where the harness has them, and the advice that something was not set.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The lines.</returns>
    public static string PerHarness(JsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return string.Join('\n', document.RootElement.GetProperty("results").EnumerateArray().Select(result =>
        {
            var isChange = result.TryGetProperty("after", out var after);
            var entry = isChange ? after : result;

            return $"{result.GetProperty("harnessName").GetString()}: {(isChange ? result.GetProperty("action").GetString() + " " : string.Empty)}{entry.GetProperty("state").GetString()} "
                + (entry.GetProperty("settings").ValueKind is JsonValueKind.Null ? entry.GetProperty("toolApproval").GetString() ?? "-" : Settings(entry))
                + (Advice(result, "settings-not-set") is null ? string.Empty : ", settings-not-set");
        }));
    }

    /// <summary>Each harness command a result ran, as its verb, or <c>app-server</c>.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The verbs in order.</returns>
    public static string Ran(JsonElement result) =>
        string.Join(' ', result.GetProperty("ran").EnumerateArray().Select(ran =>
        {
            var argv = ran.GetProperty("argv").EnumerateArray().Select(part => part.GetString()!).ToList();
            var mcp = argv.IndexOf("mcp");

            return mcp >= 0 && mcp + 1 < argv.Count ? argv[mcp + 1] : argv[^1];
        }));

    /// <summary>The text of a result's advice with a code, or null when it has none.</summary>
    /// <param name="result">The result.</param>
    /// <param name="code">The code.</param>
    /// <returns>The text.</returns>
    public static string? Advice(JsonElement result, string code) =>
        result.GetProperty("advice").EnumerateArray()
            .Where(advice => advice.GetProperty("code").GetString() == code)
            .Select(advice => advice.GetProperty("text").GetString())
            .FirstOrDefault();
}
