// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>How DeepSeek Harness's command line is started without its batch file. The app's program opens a window unless ELECTRON_RUN_AS_NODE is set.</summary>
internal sealed class DeepSeekStartTests
{
    private const string AppBatch = "@echo off\r\nset \"ELECTRON_RUN_AS_NODE=1\"\r\n\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" --expose-internals \"%~dp0..\\..\\..\\app.asar\\dsh\\node_modules\\@deepseek-ai\\dsh-desktop-host\\lib\\cli.js\" %*\r\n";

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

    /// <summary>The app's own batch file is gone, does not set the variable or runs another script. Nothing then says that no window opens.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" \"%~dp0..\\..\\..\\app.asar\\dsh\\node_modules\\@deepseek-ai\\dsh-desktop-host\\lib\\cli.js\"")]
    [Arguments("set \"ELECTRON_RUN_AS_NODE=1\"\r\n\"%~dp0..\\..\\..\\..\\DeepSeek Harness.exe\" \"%~dp0other.js\"")]
    public async Task AnAppThatIsStartedAnotherWayIsNotStarted(string? batch)
    {
        using var bench = Bench.Create("ds-other");

        await Assert.That(Bench.DeepSeek.Launch(App(bench.Scratch, batch), bench.Machine).Problem!).Contains("in a way RegisterAI does not know");
    }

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

    /// <summary>The batch file is read when the app is looked for, and again when it is started.</summary>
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

    /// <summary>A node.exe beside npm's dsh.cmd goes before the one on the PATH, as that batch file has it.</summary>
    [Test]
    public async Task TheNpmPackageIsStartedInNode()
    {
        using var bench = Bench.Create("ds-npm");
        var folder = bench.Scratch.In("npm");
        var onPath = Scratch.Write(bench.Scratch.In("node", "node.exe"));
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

        var beside = Scratch.Write(bench.Scratch.In("npm", "node.exe"));

        await Assert.That(Bench.DeepSeek.Launch(shim, bench.Machine).Executable).IsEqualTo(beside);
    }

    [Test]
    [Arguments("dsh.cmd")]
    [Arguments("dsh.exe")]
    [Arguments("node.exe")]
    public async Task AnotherFileIsNotTakenForIt(string name)
    {
        using var bench = Bench.Create("ds-not");

        await Assert.That(Bench.DeepSeek.Launch(Scratch.Write(bench.Scratch.In("a", "b", "c", "d", "e", name)), bench.Machine).Problem!).StartsWith("which is not DeepSeek Harness: ");
    }

    /// <summary>The app is looked for in the folder that its uninstall record names, and then in its usual one.</summary>
    [Test]
    public async Task ItIsLookedForOnThePathThenAsTheAppThenInNpmsFolder()
    {
        using var bench = Bench.Create("ds-find");
        const string Record = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\1bf39983-50d0-5fe0-9ef4-cece76f67c5e\InstallLocation";
        var plain = Bench.Parse("status", "--name", "demo", "--harness", "deepseek-harness");
        var other = Scratch.Write(bench.Scratch.In("harnesses", "dsh.cmd"));
        var app = App(bench.Scratch, AppBatch);
        var npm = Path.Combine(bench.Machine.AppData, "npm");
        var usual = Path.Combine(bench.Machine.LocalAppData, "Programs", "DeepSeek Harness");

        string? found() => Finder.Locate(Bench.DeepSeek, plain, bench.Machine).Program;

        var search = Finder.Locate(Bench.DeepSeek, plain, bench.Machine);
        await Assert.That(search.Program).IsNull();
        await Assert.That(search.Problem!).StartsWith($"dsh.cmd was not found on PATH, in '{Path.Combine(bench.Profile, ".local", "bin")}', in the app's folder '{usual}' or in '{npm}', so what DeepSeek Harness has registered is not known. Passed over: '{other}', which is not DeepSeek Harness: ");

        var named = Bench.Parse("status", "--name", "demo", "--harness-exe", "deepseek-harness=" + other);

        var given = Finder.Locate(Bench.DeepSeek, named, bench.Machine);
        await Assert.That(given.Program).IsNull();
        await Assert.That(given.Problem!).StartsWith($"The program given for DeepSeek Harness is '{other}', which is not DeepSeek Harness: ");

        FakeHarnesses.LayOutDeepSeek(npm);
        _ = Scratch.Write(bench.Scratch.In(npm, "node.exe"));

        await Assert.That(found()).IsEqualTo(Path.Combine(npm, "dsh.cmd"));

        bench.Registry[Record] = Path.GetDirectoryName(app)!;

        await Assert.That(found()).IsEqualTo(app);

        bench.InstallDeepSeek();

        await Assert.That(found()).IsEqualTo(other);
    }

    /// <summary>The fake does here what the app does, so a test that starts it fails when the variable was not set.</summary>
    [Test]
    public async Task TheFakeAppOpensItsWindowWithoutTheVariable()
    {
        await Assert.That(DeepSeekModel.Run(app: true, ["--expose-internals", "cli.js", "--version"], _ => null).ExitCode).IsEqualTo(DeepSeekModel.WindowOpened);
    }

    /// <summary>Makes the app's program, an empty file, and its batch file unless that is null.</summary>
    internal static string App(Scratch scratch, string? batch = AppBatch)
    {
        var app = Scratch.Write(scratch.In("app", "DeepSeek Harness.exe"));

        if (batch is not null)
        {
            _ = Scratch.Write(scratch.In("app", "resources", "runtime", "cli", "bin", "dsh.cmd"), batch);
        }

        return app;
    }
}
