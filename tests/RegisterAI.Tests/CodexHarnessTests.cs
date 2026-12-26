// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>What only Codex does: where it is found, how its commands are spelled and how its list is read.</summary>
internal sealed class CodexHarnessTests
{
    /// <summary>Codex's list is read as a bare array and inside a wrapper; another server's entry is none, and what is no list is not taken for an empty one.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheListIsReadInBothItsShapes()
    {
        const string Server = @"C:\Apps\Demo\demo-mcp.exe";
        var listed = "[{\"name\":\"demo\",\"enabled\":true,\"transport\":{\"type\":\"stdio\",\"command\":" + JsonSerializer.Serialize(Server) + ",\"args\":[\"--stdio\"],\"env\":{\"A\":\"1\"}}}]";

        var bare = CodexHarness.FromList(listed, "demo");
        var wrapped = CodexHarness.FromList("{\"servers\":" + listed + "}", "demo");

        await Assert.That(bare.Entry!.Command).IsEqualTo(Server);
        await Assert.That(bare.Entry.Arguments).IsEquivalentTo(["--stdio"]);
        await Assert.That(bare.Entry.EnvironmentNames).IsEquivalentTo(["A"]);
        await Assert.That(wrapped.Entry!.Command).IsEqualTo(Server);
        await Assert.That(CodexHarness.FromList(listed, "other").Entry).IsNull();
        await Assert.That(CodexHarness.FromList("not json", "demo").Unreadable).IsNotNull();
        await Assert.That(CodexHarness.FromList("[{\"enabled\": tru, \"env\": {\"TOKEN\": \"S3cret\"}}]", "demo").Unreadable!).Contains("(reading stops at line 1, byte 17)");
        await Assert.That(CodexHarness.FromList("{\"something\": 1}", "demo").Unreadable).IsNotNull();
        await Assert.That(CodexHarness.FromList("[{\"name\":\"\\ud800\"}]", "demo").Unreadable).IsNotNull();
    }

    /// <summary>Codex's own commands: no scope, and the separator.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCommandsNameNoScopeAndEndTheOptions()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "codex", "--env", "A=1", "--", "-dash.exe", "--stdio");

        await Assert.That(string.Join(' ', Bench.Codex.AddArguments(request))).IsEqualTo("mcp add demo --env A=1 -- -dash.exe --stdio");
        await Assert.That(string.Join(' ', Bench.Codex.RemoveArguments("demo"))).IsEqualTo("mcp remove demo");
    }

    /// <summary>
    /// The search takes a named executable first, then PATH, then the profile's
    /// .local\bin, then the Codex desktop app's own package, its manifest and the npm
    /// layout; the refusal names every place it looked.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheSearchOrderHoldsAndTheRefusalNamesEveryPlace()
    {
        using var bench = Bench.Create("search");
        var plain = Bench.Parse("status", "--name", "demo");

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(Path.Combine(bench.Harnesses, "codex.exe"));

        var named = Path.Combine(bench.Scratch.In("named"), "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(named)!);
        await File.WriteAllTextAsync(named, "named");

        await Assert.That(Finder.Locate(Bench.Codex, Bench.Parse("status", "--name", "demo", "--harness-exe", "codex=" + named), bench.Machine)).IsEqualTo(named);

        bench.Variables["PATH"] = string.Empty;

        var localBin = Directory.CreateDirectory(Path.Combine(bench.Profile, ".local", "bin")).FullName;

        // The desktop app names its CLI in a manifest, and puts it nowhere on PATH.
        var desktop = Path.Combine(bench.Profile, "desktop", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(desktop)!);
        await File.WriteAllTextAsync(desktop, "desktop");
        var manifest = Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        await File.WriteAllTextAsync(manifest, new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["paths"] = new JsonObject { ["codexCliPath"] = desktop } }) }.ToJsonString());

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(desktop);

        // The app's own package holds the command-line tool the app runs, and the manifest
        // can name an older copy. A package folder without the file is passed by.
        var newest = Directory.CreateDirectory(Path.Combine(bench.Profile, "package-2")).FullName;
        var older = Path.Combine(bench.Profile, "package-1", "app", "resources", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(older)!);
        await File.WriteAllTextAsync(older, "the app's own");
        bench.PackageFolders["OpenAI.Codex_2p2nqsd0c76g0"] = [newest, Path.Combine(bench.Profile, "package-1")];

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(older);

        await File.WriteAllTextAsync(Path.Combine(localBin, "codex.exe"), "the person's own");
        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(Path.Combine(localBin, "codex.exe"));
        File.Delete(Path.Combine(localBin, "codex.exe"));

        bench.PackageFolders.Clear();
        File.Delete(manifest);
        var npm = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
        await File.WriteAllTextAsync(npm, "npm");

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(npm);

        File.Delete(npm);
        var refusal = Finder.NotFound(Bench.Codex, plain, bench.Machine);

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsNull();
        await Assert.That(refusal).Contains("codex.exe was not found on PATH");
        await Assert.That(refusal).Contains(localBin);
        await Assert.That(refusal).Contains("in the Codex desktop app's package 'OpenAI.Codex_2p2nqsd0c76g0'");
        await Assert.That(refusal).Contains(manifest);
        await Assert.That(refusal).Contains(Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex"));
        await Assert.That(refusal).EndsWith(", so what Codex has registered is not known.");
    }

    /// <summary>
    /// A batch file the Codex desktop manifest names is passed over, as the search passes
    /// over every batch file, because cmd.exe would read the harness's arguments a second
    /// time. The search goes on to npm, and the refusal names the file and why.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ABatchFileTheDesktopManifestNamesIsPassedOver()
    {
        using var bench = Bench.Create("searchbatch");
        var plain = Bench.Parse("status", "--name", "demo");
        var shim = Path.Combine(bench.Profile, "desktop", "codex.cmd");
        var manifest = Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");
        var npm = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");

        bench.Variables["PATH"] = string.Empty;
        _ = Directory.CreateDirectory(Path.GetDirectoryName(shim)!);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
        await File.WriteAllTextAsync(shim, "@\"%~dp0codex.exe\" %*\r\n");
        await File.WriteAllTextAsync(manifest, new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["paths"] = new JsonObject { ["codexCliPath"] = shim } }) }.ToJsonString());
        await File.WriteAllTextAsync(npm, "npm");

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsEqualTo(npm);

        File.Delete(npm);

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine)).IsNull();
        await Assert.That(Finder.NotFound(Bench.Codex, plain, bench.Machine)).Contains($" Passed over: '{shim}', a batch file, which RegisterAI does not start.");
    }

    /// <summary>A desktop manifest of another shape than the app writes holds nothing, and the search goes on to npm.</summary>
    /// <param name="text">The manifest.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{}")]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("{\"entries\":{}}")]
    [Arguments("{\"entries\":[1,{\"paths\":{\"codexCliPath\":\"\\ud800\"}}]}")]
    public async Task ADesktopManifestOfAnotherShapeIsPassedOver(string text)
    {
        using var bench = Bench.Create("searchshape");
        var manifest = Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");
        var npm = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");

        bench.Variables["PATH"] = string.Empty;
        _ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(npm)!);
        await File.WriteAllTextAsync(manifest, text);
        await File.WriteAllTextAsync(npm, "npm");

        await Assert.That(Finder.Locate(Bench.Codex, Bench.Parse("status", "--name", "demo"), bench.Machine)).IsEqualTo(npm);
    }

    /// <summary>
    /// A package's version is compared as numbers, so 26.1218 is above 26.99, and a name
    /// without one comes last.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheNewestStorePackageComesFirst()
    {
        string[] names = ["OpenAI.Codex_26.99.1.0_x64__2p2nqsd0c76g0", "odd", "OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0"];

        await Assert.That(string.Join(' ', StorePackages.NewestFirst(names))).IsEqualTo($"{names[2]} {names[0]} {names[1]}");
    }
}
