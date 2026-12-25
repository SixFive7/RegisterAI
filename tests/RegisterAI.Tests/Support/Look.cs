// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>What the fake harness found around itself, as <see cref="FakeHarness.FirstLook"/> wrote it.</summary>
/// <param name="Pid">Its process id.</param>
/// <param name="Arguments">Its argument vector.</param>
/// <param name="Directory">The folder it runs in.</param>
/// <param name="Environment">Its variables, each value as a digest.</param>
/// <param name="JobLimits">The limit flags of the innermost job it is in, or null when it is in none.</param>
/// <param name="OnConsole">How many processes share its console, itself included.</param>
internal sealed record Look(
    int Pid,
    IReadOnlyList<string> Arguments,
    string Directory,
    IReadOnlyDictionary<string, string> Environment,
    uint? JobLimits,
    uint OnConsole)
{
    /// <summary>The looks in a file, in the order the processes started.</summary>
    /// <param name="file">The file <c>FAKEHARNESS_LOOK</c> named.</param>
    /// <returns>The looks.</returns>
    public static async Task<List<Look>> ReadAsync(string file)
    {
        // Whoever gave the file its name may still have it open for a moment, to rename it.
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);

        return [.. (await reader.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse)];
    }

    /// <summary>The one look in a file that a process left behind is still to write.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The look.</returns>
    public static async Task<Look> WaitAsync(string file)
    {
        using var limit = new CancellationTokenSource(Tool.Budget);

        while (!File.Exists(file))
        {
            await Task.Delay(50, limit.Token);
        }

        return (await ReadAsync(file)).Single();
    }

    private static Look Parse(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        var limits = root.GetProperty("jobLimits");

        return new Look(
            root.GetProperty("pid").GetInt32(),
            [.. root.GetProperty("argv").EnumerateArray().Select(argument => argument.GetString()!)],
            root.GetProperty("cwd").GetString()!,
            root.GetProperty("environment").EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.GetString()!, StringComparer.OrdinalIgnoreCase),
            limits.ValueKind is JsonValueKind.Null ? null : limits.GetUInt32(),
            root.GetProperty("onConsole").GetUInt32());
    }
}
