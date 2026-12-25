// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Tests.Support;

/// <summary>What the fake client found around itself, as <see cref="FakeClient.FirstLook"/> wrote it.</summary>
/// <param name="Pid">Its process id.</param>
/// <param name="CommandLine">Its command line as Windows holds it, the executable included.</param>
/// <param name="Arguments">Its argument vector.</param>
/// <param name="Directory">The folder it runs in.</param>
/// <param name="Environment">Its variables, each value as a digest.</param>
/// <param name="JobLimits">The limit flags of the innermost job it is in, or null when it is in none.</param>
/// <param name="OnConsole">How many processes share its console, itself included.</param>
/// <param name="Inheritable">Every handle it has that carries the inherit flag, which are the ones it was given.</param>
/// <param name="Standard">Its standard input, output and error.</param>
internal sealed record Look(
    int Pid,
    string CommandLine,
    IReadOnlyList<string> Arguments,
    string Directory,
    IReadOnlyDictionary<string, string> Environment,
    uint? JobLimits,
    uint OnConsole,
    IReadOnlyList<long> Inheritable,
    IReadOnlyList<long> Standard)
{
    /// <summary>The looks in a file, in the order the processes started.</summary>
    /// <param name="file">The file <c>FAKECLIENT_LOOK</c> named.</param>
    /// <returns>The looks.</returns>
    public static async Task<List<Look>> ReadAsync(string file) =>
        [.. (await File.ReadAllLinesAsync(file)).Select(Parse)];

    private static Look Parse(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        var limits = root.GetProperty("jobLimits");

        return new Look(
            root.GetProperty("pid").GetInt32(),
            root.GetProperty("commandLine").GetString()!,
            [.. root.GetProperty("argv").EnumerateArray().Select(argument => argument.GetString()!)],
            root.GetProperty("cwd").GetString()!,
            root.GetProperty("environment").EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.GetString()!, StringComparer.OrdinalIgnoreCase),
            limits.ValueKind is JsonValueKind.Null ? null : limits.GetUInt32(),
            root.GetProperty("onConsole").GetUInt32(),
            [.. root.GetProperty("inheritable").EnumerateArray().Select(handle => handle.GetInt64())],
            [.. root.GetProperty("standard").EnumerateArray().Select(handle => handle.GetInt64())]);
    }
}
