// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>DeepSeek Harness's command line, found through the app or the npm package and started without its batch file, and never as the app with its window.</summary>
internal sealed class DeepSeekStartTests
{
    private const string AppBatch = "@echo off\r\nset \"ELECTRON_RUN_AS_NODE=1\"\r\n\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" --expose-internals \"%~dp0..\\..\\..\\app.asar\\dsh\\node_modules\\@deepseek-ai\\dsh-desktop-host\\lib\\cli.js\" %*\r\n";

    /// <summary>The app's program and its own <c>dsh.cmd</c> give the same start: that program with its two fixed arguments, and the variable that keeps its window closed.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheAppIsStartedAsNodeWithItsScript()
    {
        using var bench = Bench.Create("ds-app");
        var app = App(bench.Scratch, AppBatch);

        foreach (var file in new[] { app, app.ToUpperInvariant(), bench.Scratch.In("app", "resources", "runtime", "cli", "bin", "dsh.cmd") })
        {
            var start = Bench.DeepSeek.Launch(file, bench.Machine);

            await Assert.That(start.Problem).IsNull();
            await Assert.That(start.Executable).IsEqualTo(app, StringComparison.OrdinalIgnoreCase);
            await Assert.That(string.Join('|', start.Leading)).IsEqualTo("--expose-internals|" + bench.Scratch.In("app", "resources", @"app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js"), StringComparison.OrdinalIgnoreCase);
            await Assert.That(start.Variables["ELECTRON_RUN_AS_NODE"]).IsEqualTo("1");
        }
    }

    /// <summary>An app whose own batch file is gone, does not set the variable or runs another script is not started: nothing would say then that no window opens.</summary>
    /// <param name="batch">What the batch file holds, null for none.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(null)]
    [Arguments("\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" \"%~dp0..\\..\\..\\app.asar\\dsh\\node_modules\\@deepseek-ai\\dsh-desktop-host\\lib\\cli.js\"")]
    [Arguments("set \"ELECTRON_RUN_AS_NODE=1\"\r\n\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" \"%~dp0other.js\"")]
    public async Task AnAppThatIsStartedAnotherWayIsNotStarted(string? batch)
    {
        using var bench = Bench.Create("ds-other");

        await Assert.That(Bench.DeepSeek.Launch(App(bench.Scratch, batch), bench.Machine).Problem!).Contains("in a way RegisterAI does not know");
    }

    /// <summary>An app whose own batch file cannot be read is not started and says why, and the harness beside it gets its entry.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnAppWhoseBatchFileCannotBeReadIsNotStarted()
    {
        using var bench = Bench.Create("ds-held");
        var app = App(bench.Scratch);

        bench.Held.Add(new FileStream(bench.Scratch.In("app", "resources", "runtime", "cli", "bin", "dsh.cmd"), FileMode.Open, FileAccess.Read, FileShare.None));

        var run = await bench.RunAsync("register", "--name", "demo", "--harness", "claude-code", "--harness", "deepseek-harness", "--harness-exe", "deepseek-harness=" + app, "--", bench.Server);

        await Assert.That(string.Join(' ', run.Results.Select(result => result.Action))).IsEqualTo("Added HarnessNotFound");
        await Assert.That(run.Results[1].Error!).StartsWith($"The program given for DeepSeek Harness is '{app}', whose command line could not be read: ");
        await Assert.That(run.Results[1].Error!).EndsWith(", so nothing was run for DeepSeek Harness.");
    }

    /// <summary>The batch file is read when the app is looked for and again when it is started. When it cannot be read any more by then, the app is not started, because nothing would keep its window shut.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnAppWhoseBatchFileIsHeldOnceItIsFoundIsNotStarted()
    {
        using var bench = Bench.Create("ds-late");
        var app = App(bench.Scratch);
        await File.WriteAllTextAsync(bench.DeepSeekFile, "[]\n");
        var run = new HarnessRun(Bench.DeepSeek, Bench.Parse("status", "--name", "demo", "--harness", "deepseek-harness", "--harness-exe", "deepseek-harness=" + app), bench.Machine, bench.Machine.Clock.GetTimestamp());

        await Assert.That(run.Program).IsEqualTo(app);
        bench.Held.Add(new FileStream(bench.Scratch.In("app", "resources", "runtime", "cli", "bin", "dsh.cmd"), FileMode.Open, FileAccess.Read, FileShare.None));

        await Assert.That((await Bench.DeepSeek.ReadAsync(run)).Unreadable!).Contains($"DeepSeek Harness could not be started: '{app}', whose command line could not be read: ");
        await Assert.That(bench.Runner.Calls).IsEmpty();
    }

    /// <summary>npm's <c>dsh.cmd</c> gives Node.js with the package's script: the node.exe beside it before the one on the PATH, as the batch file has it.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheNpmPackageIsStartedInNode()
    {
        using var bench = Bench.Create("ds-npm");
        var folder = bench.Scratch.In("npm");
        var onPath = Made(bench.Scratch, "node", "node.exe");
        FakeHarnesses.LayOutDeepSeek(folder);

        var shim = Path.Combine(folder, "dsh.cmd");
        var script = Path.Combine(folder, "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js");

        await Assert.That(Bench.DeepSeek.Launch(shim, bench.Machine).Problem!).Contains("no node.exe on the PATH");

        bench.Variables["PATH"] = string.Join(';', "relative", bench.Scratch.In("none"), Path.GetDirectoryName(onPath));

        foreach (var file in new[] { shim, script })
        {
            var start = Bench.DeepSeek.Launch(file, bench.Machine);

            await Assert.That((start.Problem, start.Executable, string.Join('|', start.Leading))).IsEqualTo((null, onPath, script));
        }

        var beside = Made(bench.Scratch, "npm", "node.exe");

        await Assert.That(Bench.DeepSeek.Launch(shim, bench.Machine).Executable).IsEqualTo(beside);
    }

    /// <summary>Another file is not taken for it, and the answer says what is.</summary>
    /// <param name="name">The file.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("dsh.cmd")]
    [Arguments("dsh.exe")]
    [Arguments("node.exe")]
    public async Task AnotherFileIsNotTakenForIt(string name)
    {
        using var bench = Bench.Create("ds-not");

        await Assert.That(Bench.DeepSeek.Launch(Made(bench.Scratch, "a", "b", "c", "d", "e", name), bench.Machine).Problem!).StartsWith("which is not DeepSeek Harness: ");
    }

    /// <summary>
    /// The search takes a <c>dsh.cmd</c> on the PATH first, then the app in the folder its
    /// uninstall record names and in its usual one, and then npm's global folder. What is no
    /// DeepSeek Harness is passed over, and all of it is said when there is none.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ItIsLookedForOnThePathThenAsTheAppThenInNpmsFolder()
    {
        using var bench = Bench.Create("ds-find");
        const string Record = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\1bf39983-50d0-5fe0-9ef4-cece76f67c5e\InstallLocation";
        var plain = Bench.Parse("status", "--name", "demo", "--harness", "deepseek-harness");
        var other = Made(bench.Scratch, "harnesses", "dsh.cmd");
        var app = App(bench.Scratch, AppBatch);
        var npm = Path.Combine(bench.Machine.AppData, "npm");
        var usual = Path.Combine(bench.Machine.LocalAppData, "Programs", "DeepSeek Harness");

        string? found() => Finder.Locate(Bench.DeepSeek, plain, bench.Machine);

        await Assert.That(found()).IsNull();

        var told = Finder.NotFound(Bench.DeepSeek, plain, bench.Machine);

        await Assert.That(told).StartsWith($"dsh.cmd was not found on PATH, in '{Path.Combine(bench.Profile, ".local", "bin")}', in the app's folder '{usual}' or in '{npm}', so what DeepSeek Harness has registered is not known. Passed over: '{other}', which is not DeepSeek Harness: ");

        var named = Bench.Parse("status", "--name", "demo", "--harness-exe", "deepseek-harness=" + other);

        await Assert.That(Finder.Locate(Bench.DeepSeek, named, bench.Machine)).IsNull();
        await Assert.That(Finder.NotFound(Bench.DeepSeek, named, bench.Machine)).StartsWith($"The program given for DeepSeek Harness is '{other}', which is not DeepSeek Harness: ");

        FakeHarnesses.LayOutDeepSeek(npm);
        _ = Made(bench.Scratch, Path.Combine(npm, "node.exe"));

        await Assert.That(found()).IsEqualTo(Path.Combine(npm, "dsh.cmd"));

        bench.Registry[Record] = Path.GetDirectoryName(app)!;

        await Assert.That(found()).IsEqualTo(app);

        bench.InstallDeepSeek();

        await Assert.That(found()).IsEqualTo(other);
    }

    /// <summary>The fake opens its window without the variable, as the app does, so every test that starts it proves the variable was there.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheFakeAppOpensItsWindowWithoutTheVariable()
    {
        await Assert.That(DeepSeekModel.Run(app: true, ["--expose-internals", "cli.js", "--version"], _ => null).ExitCode).IsEqualTo(DeepSeekModel.WindowOpened);
    }

    /// <summary>Puts the app's program, an empty file, and its batch file in a scratch folder.</summary>
    /// <param name="scratch">The folder.</param>
    /// <param name="batch">What the batch file holds, null for none.</param>
    /// <returns>The program.</returns>
    internal static string App(Scratch scratch, string? batch = AppBatch)
    {
        var app = Made(scratch, "app", "DeepSeek Harness.exe");

        if (batch is not null)
        {
            File.WriteAllText(Made(scratch, "app", "resources", "runtime", "cli", "bin", "dsh.cmd"), batch);
        }

        return app;
    }

    private static string Made(Scratch scratch, params string[] parts)
    {
        var file = scratch.In(parts);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Empty);

        return file;
    }
}
