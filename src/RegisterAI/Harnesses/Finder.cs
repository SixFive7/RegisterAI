// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses;

internal static class Finder
{
    /// <summary>The harness's program, or why it was not found. A path the caller gave takes the place of the search.</summary>
    public static (string? Program, string? Problem) Locate(Harness harness, Request request, Machine machine)
    {
        var info = harness.Info;
        var consequence = request.Verb is Verb.Status ? $"so what {info.Name} has registered is not known" : $"so nothing was run for {info.Name}";

        if (request.HarnessExecutables.TryGetValue(harness, out var named))
        {
            var problem = File.Exists(named) ? harness.Launch(named, machine).Problem : "which does not exist";

            return problem is null ? (named, null) : (null, $"The program given for {info.Name} is '{named}', {problem}, {consequence}.");
        }

        var places = new List<string>();
        var passed = new List<string>();
        var executable = info.Executable;
        var localBin = Path.Combine(machine.Profile, ".local", "bin");
        Place[] first = [new("on PATH", PathFolders(machine).Select(folder => Path.Combine(folder, executable))), new($"in '{localBin}'", [Path.Combine(localBin, executable)])];

        foreach (var place in first.Concat(harness.Places(machine)))
        {
            places.Add(place.Named);

            if (Taken(harness, machine, place, passed) is { } found)
            {
                return (found, null);
            }
        }

        var over = passed.Count is 0 ? string.Empty : $" Passed over: {string.Join("; ", passed)}.";

        return (null, $"{info.Executable} was not found {string.Join(", ", places.SkipLast(1))} or {places[^1]}, {consequence}.{over}");
    }

    public static IEnumerable<string> PathFolders(Machine machine) =>
        (machine.Variable("PATH") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => folder.Trim('"'));

    private static string? Taken(Harness harness, Machine machine, Place place, List<string> passed)
    {
        try
        {
            foreach (var file in place.Files.Where(file => Path.IsPathFullyQualified(file) && File.Exists(file)).Select(Path.GetFullPath))
            {
                if ((harness.NotThisProgram(file) ?? harness.Launch(file, machine).Problem) is not { } why)
                {
                    return file;
                }

                if (!passed.Exists(told => told.StartsWith($"'{file}'", StringComparison.OrdinalIgnoreCase)))
                {
                    passed.Add($"'{file}', {why}");
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            // A folder that cannot be opened, or an installer's file that cannot be read, gives no candidate.
        }

        return null;
    }
}
