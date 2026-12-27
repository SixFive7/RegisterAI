// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>Parts of a result document as short text, so that one assertion holds their order.</summary>
internal static class ResultText
{
    /// <summary>
    /// The approval and the two time limits of an entry or a status result, with - for one that is not set. Or "null" where it
    /// has no settings, or why they could not be read.
    /// </summary>
    public static string Settings(JsonElement holder)
    {
        var settings = holder.GetProperty("settings");

        if (settings.ValueKind is JsonValueKind.Null)
        {
            return "null";
        }

        if (settings.GetProperty("error").GetString() is { } error)
        {
            return "unread: " + error;
        }

        var approval = holder.GetProperty("toolApproval").GetString();

        return string.Join(' ', approval is "none" ? "-" : approval, of("startupTimeout"), of("toolTimeout"));

        string of(string name) => settings.GetProperty(name) is { ValueKind: JsonValueKind.Number } number ? number.GetDouble().ToString(CultureInfo.InvariantCulture) : "-";
    }

    /// <summary>A line for each harness: what was done, the state, the approval with the time limits, and whether something was not set.</summary>
    public static string PerHarness(JsonDocument document)
    {
        return string.Join('\n', document.RootElement.GetProperty("results").EnumerateArray().Select(result =>
        {
            var isChange = result.TryGetProperty("after", out var after);
            var entry = isChange ? after : result;

            return $"{result.GetProperty("harnessName").GetString()}: {(isChange ? result.GetProperty("action").GetString() + " " : string.Empty)}{entry.GetProperty("state").GetString()} "
                + (entry.GetProperty("settings").ValueKind is JsonValueKind.Null ? entry.GetProperty("toolApproval").GetString() ?? "-" : Settings(entry))
                + (Advice(result, "settings-not-set") is null ? string.Empty : ", settings-not-set");
        }));
    }

    /// <summary>Every text of a result, its commands included, for a test that looks for a value that must not be there.</summary>
    public static string All(HarnessResult result) =>
        string.Join('\n', [result.Said, result.Error, result.Manual, result.Before.Held.Settings?.Error, result.After.Held.Settings?.Error, .. result.Advice.Select(item => item.Text), .. result.Ran.SelectMany(ran => ran.Argv)]);

    /// <summary>The verb of each harness command that ran, or its last argument, such as app-server.</summary>
    public static string Ran(JsonElement result) =>
        string.Join(' ', result.GetProperty("ran").EnumerateArray().Select(ran =>
        {
            var argv = ran.GetProperty("argv").EnumerateArray().Select(part => part.GetString()!).ToList();
            var mcp = argv.IndexOf("mcp");

            return mcp >= 0 && mcp + 1 < argv.Count ? argv[mcp + 1] : argv[^1];
        }));

    public static string? Advice(JsonElement result, string code) =>
        result.GetProperty("advice").EnumerateArray()
            .Where(advice => advice.GetProperty("code").GetString() == code)
            .Select(advice => advice.GetProperty("text").GetString())
            .FirstOrDefault();
}
