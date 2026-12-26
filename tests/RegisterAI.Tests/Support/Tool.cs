// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>
/// Runs the published RegisterAI.exe the way a caller does, in an environment that
/// points every harness at scratch folders.
/// </summary>
internal static class Tool
{
    /// <summary>How long one run of the tool may take before the test calls it hung.</summary>
    public static TimeSpan Budget { get; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// The variables every run gets: each harness's configuration folder, the profile
    /// variables and the temporary folder point into the scratch folder, so neither the
    /// tool nor a harness it starts can reach a real configuration through them.
    /// </summary>
    /// <param name="scratch">The test's scratch folder.</param>
    /// <returns>The variables.</returns>
    public static Dictionary<string, string?> Sandbox(Scratch scratch)
    {
        ArgumentNullException.ThrowIfNull(scratch);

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

    /// <summary>Runs the published executable.</summary>
    /// <param name="environment">The variables, from <see cref="Sandbox"/>.</param>
    /// <param name="arguments">The command line.</param>
    /// <returns>What it did.</returns>
    public static Task<ChildResult> RunAsync(IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        Child.RunAsync(Published.Require(), arguments, Budget, environment: environment);

    /// <summary>Starts the published executable and returns while it runs.</summary>
    /// <param name="environment">The variables, from <see cref="Sandbox"/>.</param>
    /// <param name="arguments">The command line.</param>
    /// <returns>The running tool.</returns>
    public static RunningChild Start(IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        Child.Start(Published.Require(), arguments, environment: environment);

    /// <summary>
    /// Reads stdout as exactly one JSON document: UTF-8 with no byte order mark, LF
    /// line ends, one trailing line feed, and nothing before or after it. What its results say
    /// to a person is checked as well.
    /// </summary>
    /// <param name="result">The run.</param>
    /// <returns>The document.</returns>
    public static JsonDocument Document(ChildResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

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

        // JsonDocument refuses anything after the first document, so a second
        // document or a stray line is an exception here and not a pass.
        return PersonText.Checked(JsonDocument.Parse(bytes));
    }
}
