// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>A harness with a command, a JSON file and nothing else. docs/adding-a-harness.md shows this class.</summary>
internal sealed class SampleHarness : Harness
{
    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new(
        "sample",
        "Sample",
        "sample.exe",
        ("SAMPLE_HOME", ".sample"),
        "%SAMPLE_HOME%\\settings.json when that variable is set, else %USERPROFILE%\\.sample\\settings.json",
        ["an npm global install, %APPDATA%\\npm\\node_modules\\sample\\bin"],
        "Sample reads its servers when it starts. Start it again to use this one.")
    {
        ReadsFile = true,
    };

    /// <inheritdoc/>
    public override IEnumerable<Place> Places(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var folder = Path.Combine(machine.AppData, "npm", "node_modules", "sample", "bin");

        yield return new($"in '{folder}'", [Path.Combine(folder, Info.Executable)]);
    }

    /// <inheritdoc/>
    public override string ConfigFile(Machine machine) => Path.Combine(Info.HomeFolder(machine), "settings.json");

    /// <inheritdoc/>
    public override Task<Reading> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return Task.FromResult(Entries.FromJsonFile(run.Config, "mcpServers", run.Request.Name));
    }

    /// <inheritdoc/>
    public override IReadOnlyList<string> AddArguments(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ["mcp", "add", .. request.Environment.SelectMany(pair => new[] { "-e", pair.Key + "=" + pair.Value }), request.Name, "--", request.Command!, .. request.Arguments];
    }
}
