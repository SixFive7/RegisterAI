// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses.DeepSeek;

/// <summary>
/// DeepSeek Harness. It has no command that adds a server, so RegisterAI edits its file, after the harness
/// itself has read a copy as asked. It runs tools without asking, and has no setting for that.
/// </summary>
internal sealed class DeepSeekHarness : Harness
{
    private const string App = "DeepSeek Harness.exe";
    private const string AsNode = "ELECTRON_RUN_AS_NODE";
    private const string AppScript = @"app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
    private const string PackageScript = @"node_modules\@deepseek-ai\dsh\lib\bin.js";

    private const string Installed = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\1bf39983-50d0-5fe0-9ef4-cece76f67c5e";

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
        "Start a new DeepSeek Harness session to use the change.")
    {
        WritesFile = true,
        Writing = "DeepSeek Harness: the entry is one line in cordis.patch.yml, which RegisterAI writes once the harness has read a copy as asked. It runs tools without asking, and has no setting for that per server.",
        Settings = [Setting.StartupTimeout, Setting.ToolTimeout],
        KeepsStartPath = true,
        SwitchOn = "take \"disabled\": true or \"enabled\": false out of its row",
    };

    public override IEnumerable<Place> Places(Machine machine)
    {
        foreach (var folder in new[] { machine.RegistryText(false, Installed, "InstallLocation"), Path.Combine(machine.LocalAppData, "Programs", "DeepSeek Harness") }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return new($"in the app's folder '{folder}'", [Path.Combine(folder, App)]);
        }

        var npm = Path.Combine(machine.AppData, "npm");

        yield return new($"in '{npm}'", [Path.Combine(npm, Info.Executable)]);
    }

    public override string ConfigFile(Machine machine) =>
        Path.Combine(DeepSeekFile.Home(machine.Variable(Info.Home.Variable), machine.Profile), DeepSeekFile.FileName);

    /// <summary>
    /// Finds the script behind the dsh.cmd of npm or of the app, and starts that instead of the batch file. The app's own
    /// program opens a window unless ELECTRON_RUN_AS_NODE is set, so it is started only when its launcher does the same.
    /// </summary>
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

    public override Task<Reading> ReadAsync(HarnessRun run) => Config(run).ReadAsync();

    public override Task<string?> AddAsync(HarnessRun run) => Config(run).WriteAsync();

    public override Task<string?> RemoveAsync(HarnessRun run) => Config(run).RemoveAsync();

    /// <summary>
    /// A new entry was written with its limits, so only one that was kept is edited here. In a dry run the
    /// harness reads the proposed file, and what it shows is the prediction.
    /// </summary>
    public override async Task<HarnessResult> ApplySettingsAsync(HarnessRun run, HarnessResult result)
    {
        var request = run.Request;
        var isKept = result.Action is Change.None;
        AdviceItem[] unset = request.ToolApproval is ApprovalWords.Unset
            ? [new(Vocabulary.SettingsNotSet, "DeepSeek Harness runs a server's tools without asking, and has no setting per server for that.")]
            : [];

        if (isKept ? request.Settings.All(limit => result.After.Held.Settings?[limit.Key] == limit.Value) : !request.DryRun)
        {
            return result with { Advice = [.. result.Advice, .. unset], Error = result.After.Held.Problem };
        }

        if (await (isKept ? Config(run).LimitAsync(result.After.Entry!) : Config(run).WriteAsync()) is { } problem)
        {
            return isKept
                ? result with { Advice = [.. result.Advice, .. unset, new(Vocabulary.SettingsNotSet, problem)], Error = problem }
                : Refused(run, result, problem);
        }

        var held = Config(run).Tried.Entry!.Held;
        var after = run.View(Config(run).Tried) with { Held = held };

        return result with
        {
            Action = isKept ? Change.Updated : result.Action,
            After = after,
            Advice = [.. isKept ? [new("restart-session", Info.AfterChange), .. result.Advice] : Engine.Changed(this, run, result.Action, after), .. unset],
            Error = held.Problem,
        };
    }

    /// <summary>In a dry run, has the harness read the file without the entry, because another file can have one too.</summary>
    public override async Task<HarnessResult> AfterUnregisterAsync(HarnessRun run, HarnessResult result)
    {
        if (!run.Request.DryRun || result.Action is not Change.Removed)
        {
            return result;
        }

        if (await Config(run).RemoveAsync() is { } problem)
        {
            return Refused(run, result, problem);
        }

        var tried = Config(run).Tried;
        var left = Engine.NotDone(run, tried);

        return run.Result(result.Before, left is null ? Change.Removed : Change.Failed, run.View(tried)) with
        {
            Advice = left is null ? result.Advice : [],
            Error = left is null ? null : $"Without the line in '{run.Config}', {left}.",
        };
    }

    private static HarnessResult Refused(HarnessRun run, HarnessResult result, string problem) =>
        run.Result(result.Before, Change.Failed, result.Before with { Held = Held.Nothing }) with { Error = problem };

    private static DeepSeekConfig Config(HarnessRun run) => run.Once(() => new DeepSeekConfig(run));

    private static bool Is(string file, string name) => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase);
}
