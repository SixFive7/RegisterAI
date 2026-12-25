// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json.Nodes;
using RegisterAI.Harnesses;

namespace RegisterAI.Tests.Support;

/// <summary>
/// A harness without a command for MCP servers, found as a batch file: another program is
/// started with a script beside that file, its file is written here, and one read of the
/// entry gives what goes with it.
/// </summary>
internal sealed class FiledHarness : Harness
{
    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new("filed", "Filed", "filed.cmd", ("FILED_HOME", ".filed"), "servers.json", [], "Start Filed again.")
    {
        ReadsFile = true,
        WritesFile = true,
    };

    /// <summary>What <see cref="AddAsync"/> says went wrong, after it wrote.</summary>
    public string? Problem { get; set; }

    /// <summary>The command of the entry a person made elsewhere, which shows once RegisterAI's own is gone.</summary>
    public string? Elsewhere { get; set; }

    /// <inheritdoc/>
    public override IEnumerable<Place> Places(Machine machine) => [];

    /// <inheritdoc/>
    public override string ConfigFile(Machine machine) => Path.Combine(Info.HomeFolder(machine), "servers.json");

    /// <inheritdoc/>
    public override Launch Launch(string file, Machine machine)
    {
        var script = Path.ChangeExtension(file, ".js");

        return new(Path.Combine(Path.GetDirectoryName(file)!, "node.exe"))
        {
            Leading = [script],
            Variables = new Dictionary<string, string> { ["FILED_MODE"] = "always", ["FILED_CALL"] = "every" },
            Problem = File.Exists(script) ? null : "which has no script beside it",
        };
    }

    /// <inheritdoc/>
    public override async Task<Reading> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        _ = await run.RunAsync(["check"], variables: new Dictionary<string, string> { ["FILED_CALL"] = "this one" });

        var reading = Entries.FromJsonFile(run.Config, "servers", run.Request.Name);

        return reading switch
        {
            { Entry: { } entry } => reading with { Entry = entry with { Held = new("approve", new EntrySettings(60, null)) } },
            _ when Elsewhere is not null => new Reading(new Entry(Elsewhere, [], [], IsStdio: true), null),
            _ => reading,
        };
    }

    /// <inheritdoc/>
    public override async Task<string?> AddAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var entry = new JsonObject { ["command"] = run.Request.Command, ["args"] = new JsonArray([.. run.Request.Arguments.Select(argument => (JsonNode)argument)]) };

        await File.WriteAllTextAsync(run.Config, new JsonObject { ["servers"] = new JsonObject { [run.Request.Name] = entry } }.ToJsonString());

        return Problem;
    }

    /// <inheritdoc/>
    public override async Task<string?> RemoveAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        await File.WriteAllTextAsync(run.Config, "{}");

        return null;
    }
}
