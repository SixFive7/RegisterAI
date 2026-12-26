// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// DeepSeek Harness, <c>dsh</c>. It has no command that adds a server, so RegisterAI keeps a
/// line of its own in the person's file (<see cref="DeepSeekFile"/>) and has the harness read
/// that file, before and after a change (<see cref="DeepSeekConfig"/>). It runs a server's tools
/// without asking and has no setting for that, so every entry reads as approved.
/// </summary>
/// <remarks>
/// Its command line is a script, run by the desktop app's own program or by <c>node.exe</c> for
/// the npm package. <c>dsh.cmd</c>, the batch file each of the two has for a person, shows where
/// that is and is never started. Without <c>ELECTRON_RUN_AS_NODE=1</c> the app's program opens
/// the app's window, so an app whose own batch file does not set it, or runs another script, is
/// not started. Seen at 0.3.0-rc.5 on 2026-12-25.
/// </remarks>
internal sealed class DeepSeekHarness : Harness
{
    private const string App = "DeepSeek Harness.exe";
    private const string AsNode = "ELECTRON_RUN_AS_NODE";
    private const string AppScript = @"app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
    private const string PackageScript = @"node_modules\@deepseek-ai\dsh\lib\bin.js";

    /// <summary>The app's uninstall record, which its installer writes for one user.</summary>
    private const string Installed = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\1bf39983-50d0-5fe0-9ef4-cece76f67c5e";

    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new(
        "deepseek-harness",
        "DeepSeek Harness",
        "dsh.cmd",
        ("DSH_HOME", ".dsh"),
        "%DSH_HOME%\\cordis.patch.yml when that variable is set, else %USERPROFILE%\\.dsh\\cordis.patch.yml",
        [
            "the DeepSeek Harness app, DeepSeek Harness.exe in the folder its installer noted in the registry and then in %LOCALAPPDATA%\\Programs\\DeepSeek Harness",
            "an npm global install, %APPDATA%\\npm\\dsh.cmd",
        ],
        "A DeepSeek Harness that is running picks this change up within seconds. Start a new session to use it.")
    {
        WritesFile = true,
        Writing = "DeepSeek Harness has no command that adds a server, so RegisterAI writes one line of its own into cordis.patch.yml, once DeepSeek Harness has read a copy of the changed file as asked. It runs a server's tools without asking, and no setting changes that.",
        Settings = [Setting.StartupTimeout, Setting.ToolTimeout],
        KeepsStartPath = true,
        SwitchOn = "take \"disabled\": true or \"enabled\": false out of its row",
    };

    /// <inheritdoc/>
    public override IEnumerable<Place> Places(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        foreach (var folder in new[] { machine.RegistryText(false, Installed, "InstallLocation"), Path.Combine(machine.LocalAppData, "Programs", "DeepSeek Harness") }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return new($"in the app's folder '{folder}'", [Path.Combine(folder, App)]);
        }

        var npm = Path.Combine(machine.AppData, "npm");

        yield return new($"in '{npm}'", [Path.Combine(npm, Info.Executable)]);
    }

    /// <inheritdoc/>
    public override string ConfigFile(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return Path.Combine(DeepSeekFile.Home(machine.Variable(Info.Home.Variable), machine.Profile), DeepSeekFile.FileName);
    }

    /// <summary>The start that goes with the app's program, either batch file or the package's script. Node.js is taken from beside the batch file, as that does, and then from the PATH.</summary>
    /// <param name="file">The file, which exists.</param>
    /// <param name="machine">Where Node.js is looked for.</param>
    /// <returns>The start, or why there is none.</returns>
    public override Launch Launch(string file, Machine machine)
    {
        var folder = Path.GetDirectoryName(file)!;
        var isShim = Is(file, Info.Executable);
        var script = isShim ? Path.Combine(folder, PackageScript) : file;

        if (Path.GetExtension(script) is ".js" && File.Exists(script))
        {
            return Finder.PathFolders(machine).Prepend(folder).Select(each => Path.Combine(each, "node.exe")).FirstOrDefault(each => Path.IsPathFullyQualified(each) && File.Exists(each)) is { } node
                ? new(node) { Leading = [script] }
                : new(file) { Problem = "which runs in Node.js, and there is no node.exe on the PATH" };
        }

        var app = isShim ? Path.GetFullPath(Path.Combine(folder, @"..\..\..\..", App)) : file;

        if (!Is(app, App) || !File.Exists(app))
        {
            return new(file) { Problem = $"which is not DeepSeek Harness: that is the app's '{App}', the '{Info.Executable}' of the app or of npm, or the npm package's 'lib\\bin.js'" };
        }

        var resources = Path.Combine(Path.GetDirectoryName(app)!, "resources");
        var own = Path.Combine(resources, @"runtime\cli\bin", Info.Executable);
        string text;

        try
        {
            text = File.Exists(own) ? File.ReadAllText(own) : string.Empty;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new(file) { Problem = "whose command line could not be read: " + failure.Message.TrimEnd('.') };
        }

        return text.Contains(AsNode + "=1", StringComparison.Ordinal) && text.Contains(AppScript, StringComparison.Ordinal)
            ? new(app) { Leading = ["--expose-internals", Path.Combine(resources, AppScript)], Variables = new Dictionary<string, string> { [AsNode] = "1" } }
            : new(file) { Problem = "a DeepSeek Harness whose command line is started in a way RegisterAI does not know" };
    }

    /// <inheritdoc/>
    public override Task<Reading> ReadAsync(HarnessRun run) => Config(run).ReadAsync();

    /// <inheritdoc/>
    public override Task<string?> AddAsync(HarnessRun run) => Config(run).WriteAsync();

    /// <inheritdoc/>
    public override Task<string?> RemoveAsync(HarnessRun run) => Config(run).RemoveAsync();

    /// <summary>
    /// Writes the time limits asked for into an entry that was kept: any other has them from
    /// its own write. A dry run has the harness try the file that write would make. An approval
    /// that is to be taken away was never RegisterAI's, so nothing is lacking, and it is said.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="result">What was done so far; in a dry run, what would be.</param>
    /// <returns>The result with what this found and did.</returns>
    public override async Task<HarnessResult> SettleAsync(HarnessRun run, HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(result);

        var request = run.Request;
        var isKept = result.Action is Change.None;
        var has = (isKept ? result.After : result.Before).Held.Settings;

        result = isKept ? result with { Error = result.After.Held.Problem } : result;

        if (request.ToolApproval is ApprovalWords.Unset)
        {
            result = result with { Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, $"DeepSeek Harness runs a server's tools without asking and has no setting for that, so {ApprovalWords.Option} {ApprovalWords.Unset} changes nothing there.")] };
        }

        if (isKept ? request.Settings.All(limit => has?[limit.Key] == limit.Value) : !request.DryRun)
        {
            return result;
        }

        if (await (isKept ? Config(run).LimitAsync(result.After.Entry!) : Config(run).WriteAsync()).ConfigureAwait(false) is { } problem)
        {
            return isKept ? result with { Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, problem)], Error = problem } : Refused(result, problem);
        }

        double? limit(Setting which) => request.Settings.TryGetValue(which, out var asked) ? asked : has?[which];

        return result with
        {
            Action = isKept ? Change.Updated : result.Action,
            After = result.After with { Held = new(ApprovalWords.Approve, new(limit(Setting.StartupTimeout), limit(Setting.ToolTimeout))) },
            Advice = [.. isKept ? [new("restart-session", Info.AfterChange)] : Array.Empty<AdviceItem>(), .. result.Advice],
            Error = null,
        };
    }

    /// <summary>A dry run has the harness try the file without the entry.</summary>
    /// <param name="run">The run.</param>
    /// <param name="result">What was done so far; in a dry run, what would be.</param>
    /// <returns>The result.</returns>
    public override async Task<HarnessResult> ForgetAsync(HarnessRun run, HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(result);

        return run.Request.DryRun && result.Action is Change.Removed && await Config(run).RemoveAsync().ConfigureAwait(false) is { } problem ? Refused(result, problem) : result;
    }

    /// <summary>What a dry run says of a write that would fail.</summary>
    private static HarnessResult Refused(HarnessResult result, string problem) =>
        result with { Action = Change.Failed, After = result.Before with { Held = Held.Nothing }, Advice = [], Error = problem };

    private static DeepSeekConfig Config(HarnessRun run) => run.Once(() => new DeepSeekConfig(run));

    private static bool Is(string file, string name) => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase);
}
