// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses.Codex;

/// <summary>
/// OpenAI's Codex. Its command writes, removes and lists an entry; the entry's settings are
/// read with <c>codex mcp get</c> and written through <c>codex app-server</c>, as is the
/// caller's own entry when it has to change (<see cref="CodexWriter"/>).
/// </summary>
/// <remarks>
/// <para>
/// It takes no scope and writes the configuration <c>CODEX_HOME</c> points at, which is the
/// user's own, so RegisterAI leaves that variable as the caller has it. It exits 0 when it
/// removes something that was not there.
/// </para>
/// <para>
/// Measured 2026-12-21: a write took 0.08 to 0.34 s in 45 tries, and a conversation with
/// app-server less than 3 s in 49 of 51 and 3.75 s and 10.36 s in the other two
/// (docs/harnesses/codex.md).
/// </para>
/// <para>
/// Its errors quote a string with each backslash and each double quote escaped, and repeat
/// what they stopped at in a config.toml they cannot read, which <see cref="Redaction"/>
/// takes out: measured 2026-12-25 at 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 with
/// <c>mcp list --json</c>, <c>mcp get</c> and the app-server, for 11 kinds of damage.
/// </para>
/// </remarks>
internal sealed class CodexHarness : Harness
{
    /// <summary>The desktop app's package family name in the Microsoft Store.</summary>
    private const string PackageFamily = "OpenAI.Codex_2p2nqsd0c76g0";

    private static readonly string[] Wrappers = ["servers", "mcp_servers", "mcpServers"];

    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new(
        "codex",
        "Codex",
        "codex.exe",
        ("CODEX_HOME", ".codex"),
        "%CODEX_HOME%\\config.toml when that variable is set, else %USERPROFILE%\\.codex\\config.toml",
        [
            "the Codex desktop app's package OpenAI.Codex_2p2nqsd0c76g0, <install folder>\\app\\resources\\codex.exe",
            "the Codex desktop app's manifest, %LOCALAPPDATA%\\OpenAI\\Codex\\chrome-native-hosts-v2.json",
            "an npm global install, %APPDATA%\\npm\\node_modules\\@openai\\codex",
        ],
        "Codex does not pick up this change in a thread that is already open. Start a new thread to use it.")
    {
        Writing = "Codex keeps a server's approval and time limits in its entry, as default_tools_approval_mode, startup_timeout_sec and tool_timeout_sec. RegisterAI has Codex's own app-server write them, and reads them back.",
        ApprovalWords = ["auto", "prompt", "writes"],
        Settings = [Setting.StartupTimeout, Setting.ToolTimeout],
        KeepsStartPath = true,
        SwitchOn = "set enabled = true for it",
    };

    /// <summary>
    /// The CLI inside the desktop app's own package, which is the one the app itself runs, and
    /// whose folder changes with every update, so Windows is asked for it; the one the app
    /// names in its native-host manifest, which can be an older copy; and npm's.
    /// </summary>
    /// <param name="machine">Where to look.</param>
    /// <returns>The places.</returns>
    public override IEnumerable<Place> Places(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        yield return new($"in the Codex desktop app's package '{PackageFamily}'", machine.PackageFolders(PackageFamily).Select(folder => Path.Combine(folder, "app", "resources", "codex.exe")));

        var manifest = Path.Combine(machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");

        yield return new($"in the app's manifest '{manifest}'", InManifest(manifest));

        var package = Path.Combine(machine.AppData, "npm", "node_modules", "@openai", "codex");

        yield return new($"under '{package}'", InPackage(package));
    }

    /// <inheritdoc/>
    public override string ConfigFile(Machine machine) => Path.Combine(Info.HomeFolder(machine), "config.toml");

    /// <inheritdoc/>
    public override async Task<Reading> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (run.Program is null)
        {
            return Reading.Unknown;
        }

        var listed = await run.RunAsync(["mcp", "list", "--json"]).ConfigureAwait(false);

        return listed.Answered
            ? FromList(listed.Printed, run.Request.Name)
            : new Reading(null, $"What Codex has registered is not known: 'codex mcp list --json' {listed.Ending}{run.Saying(listed.Beside)}.");
    }

    /// <inheritdoc/>
    public override Task<Held> HeldAsync(HarnessRun run, Entry entry) => CodexSettings.ReadAsync(run);

    /// <inheritdoc/>
    public override async Task<HarnessResult?> RewriteAsync(HarnessRun run, EntryView before) =>
        await new CodexWriter(this, run).RewriteAsync(before).ConfigureAwait(false);

    /// <inheritdoc/>
    public override Task<HarnessResult> SettleAsync(HarnessRun run, HarnessResult result) => new CodexWriter(this, run).SettleAsync(result);

    /// <summary>Reads the answer to <c>mcp list --json</c>.</summary>
    /// <param name="json">What Codex printed.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>What Codex holds.</returns>
    /// <remarks>
    /// A bare array is the shape measured; an object wrapping the array under
    /// <c>servers</c>, <c>mcp_servers</c> or <c>mcpServers</c> is accepted as well, so
    /// that a harness release which adds a wrapper reads as a change of shape and not as
    /// an empty configuration.
    /// </remarks>
    public static Reading FromList(string json, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            JsonElement? servers = root.ValueKind is JsonValueKind.Array ? root : null;

            if (root.ValueKind is JsonValueKind.Object)
            {
                foreach (var wrapper in Wrappers)
                {
                    if (root.TryGetProperty(wrapper, out var wrapped) && wrapped.ValueKind is JsonValueKind.Array)
                    {
                        servers = wrapped;
                        break;
                    }
                }
            }

            if (servers is not { } list)
            {
                return new Reading(null, "'codex mcp list --json' printed JSON without a list of servers, so what Codex has registered is not known.");
            }

            foreach (var server in list.EnumerateArray())
            {
                if (server.ValueKind is JsonValueKind.Object
                    && server.TryGetProperty("name", out var listed)
                    && listed.ValueKind is JsonValueKind.String
                    && string.Equals(listed.GetString(), name, StringComparison.Ordinal))
                {
                    return new Reading(Listed(server), null);
                }
            }

            return Reading.Nothing;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return new Reading(null, $"'codex mcp list --json' did not print readable JSON ({Json.Why(failure)}), so what Codex has registered is not known.");
        }
    }

    private static Entry Listed(JsonElement server) =>
        Entries.FromJson(server.TryGetProperty("transport", out var transport) && transport.ValueKind is JsonValueKind.Object ? transport : server) with
        {
            Enabled = server.TryGetProperty("enabled", out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False ? enabled.GetBoolean() : null,
            DisabledReason = Entries.Text(server, "disabled_reason") is { } reason and not "unknown" ? reason : null,
        };

    /// <summary>The files the desktop app's manifest names. It can name any file, a batch file included.</summary>
    private static IEnumerable<string> InManifest(string manifest)
    {
        using var document = Entries.Open(manifest);

        foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            if (entry.ValueKind is JsonValueKind.Object && entry.TryGetProperty("paths", out var paths) && paths.ValueKind is JsonValueKind.Object && Entries.Text(paths, "codexCliPath") is { } file)
            {
                yield return file;
            }
        }
    }

    private static IEnumerable<string> InPackage(string package)
    {
        foreach (var file in Directory.EnumerateFiles(package, "codex.exe", SearchOption.AllDirectories))
        {
            yield return file;
        }
    }
}
