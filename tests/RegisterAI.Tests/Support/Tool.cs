// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>Runs the published executable as a caller does, with every harness pointed at scratch folders.</summary>
internal static class Tool
{
    /// <summary>How long one run may take before a test calls it hung.</summary>
    public static TimeSpan Budget { get; } = TimeSpan.FromSeconds(90);

    /// <summary>Points the profile, the folder for temporary files and the configuration of each harness into the scratch folder, so that no run reaches a real one through them.</summary>
    public static Dictionary<string, string?> Sandbox(Scratch scratch)
    {
        var profile = Directory.CreateDirectory(scratch.In("profile")).FullName;
        var temp = Directory.CreateDirectory(scratch.In("profile", "AppData", "Local", "Temp")).FullName;

        var variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["USERPROFILE"] = profile,
            ["HOME"] = profile,
            ["TEMP"] = temp,
            ["TMP"] = temp,
            ["APPDATA"] = Path.Combine(profile, "AppData", "Roaming"),
            ["LOCALAPPDATA"] = Path.Combine(profile, "AppData", "Local"),
            ["DISABLE_AUTOUPDATER"] = "1",
        };

        foreach (var (variable, folder) in HarnessList.All.Select(harness => harness.Info.Home))
        {
            variables[variable] = Directory.CreateDirectory(scratch.In("profile", folder)).FullName;
        }

        return variables;
    }

    public static Task<ChildResult> RunAsync(IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        Child.RunAsync(Published.Require(), arguments, Budget, environment: environment);

    public static RunningChild Start(IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        Child.Start(Published.Require(), arguments, environment: environment);

    /// <summary>
    /// Reads stdout as one JSON document in UTF-8 without a byte order mark, with one line feed at its end, no carriage return
    /// and nothing else. What its results say to a person is checked as well.
    /// </summary>
    public static JsonDocument Document(ChildResult result)
    {
        var bytes = result.OutputBytes;

        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            throw new InvalidOperationException("stdout starts with a byte order mark.");
        }

        if (bytes.Contains((byte)'\r'))
        {
            throw new InvalidOperationException("stdout carries a carriage return.");
        }

        if (bytes is not [.., (byte)'}', (byte)'\n'])
        {
            throw new InvalidOperationException($"stdout does not end in '}}' and one line feed: {result.Output}");
        }

        // JsonDocument refuses anything after the first document.
        return PersonText.Checked(JsonDocument.Parse(bytes));
    }
}
