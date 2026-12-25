// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>Parts of a published result document as short text, for assertions that hold their order.</summary>
internal static class ResultText
{
    private static readonly string[] Members = ["toolApproval", "startupTimeout", "toolTimeout"];

    /// <summary>
    /// The <c>codex</c> member of an entry or a status result as its three settings in
    /// order, '-' for one that is not set, <c>null</c> for none, or why they could not be
    /// read.
    /// </summary>
    /// <param name="holder">The entry or the result.</param>
    /// <returns>The text.</returns>
    public static string Codex(JsonElement holder)
    {
        var codex = holder.GetProperty("codex");

        if (codex.ValueKind is JsonValueKind.Null)
        {
            return "null";
        }

        if (codex.GetProperty("error").ValueKind is JsonValueKind.String)
        {
            return "unread: " + codex.GetProperty("error").GetString();
        }

        return string.Join(' ', Members.Select(name => codex.GetProperty(name) switch
        {
            { ValueKind: JsonValueKind.Null } => "-",
            { ValueKind: JsonValueKind.Number } number => number.GetDouble().ToString(CultureInfo.InvariantCulture),
            var word => word.GetString()!,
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
