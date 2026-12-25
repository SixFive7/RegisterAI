// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses;

/// <summary>Finds a harness's program, and says where it looked when there is none.</summary>
internal static class Finder
{
    /// <summary>
    /// The program <c>--harness-exe</c> names, else the first on PATH, in <c>.local\bin</c>
    /// and in the harness's own places that is the harness and can be started.
    /// </summary>
    /// <param name="harness">The harness.</param>
    /// <param name="request">The request, for <c>--harness-exe</c>.</param>
    /// <param name="machine">Where to look.</param>
    /// <returns>A full path, or null.</returns>
    public static string? Locate(Harness harness, Request request, Machine machine) => Search(harness, request, machine, [], []);

    /// <summary>The sentence for a harness that was not found: every place looked, and every file passed over with why.</summary>
    /// <param name="harness">The harness.</param>
    /// <param name="request">The request.</param>
    /// <param name="machine">The machine.</param>
    /// <returns>The sentence.</returns>
    public static string NotFound(Harness harness, Request request, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(harness);
        ArgumentNullException.ThrowIfNull(request);

        var info = harness.Info;
        var consequence = request.Verb is Verb.Status ? $"so what {info.Name} has registered is not known" : $"so nothing was run for {info.Name}";

        if (request.HarnessExecutables.TryGetValue(harness, out var named))
        {
            return $"--harness-exe names '{named}', {(File.Exists(named) ? harness.Launch(named, machine).Problem : "which does not exist")}, {consequence}.";
        }

        var places = new List<string>();
        var passed = new List<string>();

        _ = Search(harness, request, machine, places, passed);

        var over = passed.Count is 0 ? string.Empty : $" Passed over: {string.Join("; ", passed)}.";

        return $"{info.Executable} was not found {string.Join(", ", places.SkipLast(1))} or {places[^1]}, {consequence}.{over} Install it, or name it with --harness-exe {info.Id}=<path>.";
    }

    /// <summary>The entries of this process's PATH, in order, without surrounding quotes.</summary>
    /// <param name="machine">The machine.</param>
    /// <returns>The folders.</returns>
    public static IEnumerable<string> PathFolders(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return (machine.Variable("PATH") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => folder.Trim('"'));
    }

    private static string? Search(Harness harness, Request request, Machine machine, List<string> places, List<string> passed)
    {
        if (request.HarnessExecutables.TryGetValue(harness, out var named))
        {
            return File.Exists(named) && harness.Launch(named, machine).Problem is null ? named : null;
        }

        var executable = harness.Info.Executable;
        var localBin = Path.Combine(machine.Profile, ".local", "bin");
        Place[] first = [new("on PATH", PathFolders(machine).Select(folder => Path.Combine(folder, executable))), new($"in '{localBin}'", [Path.Combine(localBin, executable)])];

        foreach (var place in first.Concat(harness.Places(machine)))
        {
            places.Add(place.Named);

            if (Taken(harness, machine, place, passed) is { } found)
            {
                return found;
            }
        }

        return null;
    }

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
            // A place that cannot be read, or holds something else than its program writes, holds nothing.
        }

        return null;
    }
}
