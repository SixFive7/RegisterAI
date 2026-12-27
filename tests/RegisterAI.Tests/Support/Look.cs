// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>
/// What the fake harness found around itself, as its FirstLook wrote it, with a digest for the value of each variable.
/// JobLimits are the flags of the innermost job it is in, or null when it is in none. OnConsole counts the processes on its
/// console, itself included.
/// </summary>
internal sealed record Look(
    int Pid,
    IReadOnlyList<string> Arguments,
    string Directory,
    IReadOnlyDictionary<string, string> Environment,
    uint? JobLimits,
    uint OnConsole)
{
    /// <summary>The looks in the order in which the processes started.</summary>
    public static async Task<List<Look>> ReadAsync(string file)
    {
        // The process that gave the file its name can still have it open for a moment.
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);

        return [.. (await reader.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse)];
    }

    /// <summary>Waits for the look of a process that a harness left behind.</summary>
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
