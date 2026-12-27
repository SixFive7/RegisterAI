// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

internal sealed class CodexHarnessTests
{
    [Test]
    public async Task TheListMustBeAnArrayOfNamedServers()
    {
        const string Server = @"C:\Apps\Demo\demo-mcp.exe";
        var listed = "[{\"name\":\"demo\",\"enabled\":true,\"transport\":{\"type\":\"stdio\",\"command\":" + JsonSerializer.Serialize(Server) + ",\"args\":[\"--stdio\"],\"env\":{\"A\":\"1\"}}}]";

        var bare = CodexHarness.FromList(listed, "demo");
        var wrapped = CodexHarness.FromList("{\"servers\":" + listed + "}", "demo");

        await Assert.That(bare.Entry!.Command).IsEqualTo(Server);
        await Assert.That(bare.Entry.Arguments).IsEquivalentTo(["--stdio"]);
        await Assert.That(bare.Entry.EnvironmentNames).IsEquivalentTo(["A"]);
        await Assert.That(wrapped.Unreadable).IsNotNull();
        await Assert.That(CodexHarness.FromList(listed, "other").Entry).IsNull();
        await Assert.That(CodexHarness.FromList("not json", "demo").Unreadable).IsNotNull();
        await Assert.That(CodexHarness.FromList("[{\"enabled\": tru, \"env\": {\"TOKEN\": \"S3cret\"}}]", "demo").Unreadable!).Contains("(reading stops at line 1, byte 17)");

        foreach (var other in new[] { "{\"something\": 1}", "[1]", "[{}]" })
        {
            await Assert.That(CodexHarness.FromList(other, "demo").Unreadable).IsEqualTo("'codex mcp list --json' did not print a list of named servers, so what Codex has registered is not known.");
        }

        await Assert.That(CodexHarness.FromList("[{\"name\":\"\\ud800\"}]", "demo").Unreadable).IsNotNull();
    }

    [Test]
    public async Task TheCommandsNameNoScopeAndEndTheOptions()
    {
        var request = Bench.Parse("register", "--name", "demo", "--harness", "codex", "--env", "A=1", "--", "-dash.exe", "--stdio");

        await Assert.That(string.Join(' ', Bench.Codex.AddArguments(request))).IsEqualTo("mcp add demo --env A=1 -- -dash.exe --stdio");
        await Assert.That(string.Join(' ', Bench.Codex.RemoveArguments("demo"))).IsEqualTo("mcp remove demo");
    }

    /// <summary>
    /// PATH goes first, then the profile's .local\bin, the desktop app's package, its manifest and npm. A program that the
    /// caller gives goes before all of them.
    /// </summary>
    [Test]
    public async Task TheSearchOrderHoldsAndTheRefusalNamesEveryPlace()
    {
        using var bench = Bench.Create("search");
        var plain = Bench.Parse("status", "--name", "demo");

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(Path.Combine(bench.Harnesses, "codex.exe"));

        var named = Scratch.Write(bench.Scratch.In("named", "codex.exe"));

        await Assert.That(Finder.Locate(Bench.Codex, Bench.Parse("status", "--name", "demo", "--harness-exe", "codex=" + named), bench.Machine).Program).IsEqualTo(named);

        bench.Variables["PATH"] = string.Empty;

        var localBin = Directory.CreateDirectory(Path.Combine(bench.Profile, ".local", "bin")).FullName;

        // The desktop app names its CLI in a manifest and puts it nowhere on PATH.
        var desktop = Scratch.Write(Path.Combine(bench.Profile, "desktop", "codex.exe"));
        var manifest = Scratch.Write(Manifest(bench), Naming(desktop));

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(desktop);

        // The manifest can name an older copy than the app's package has. A package folder without the program is passed over.
        var newest = Directory.CreateDirectory(Path.Combine(bench.Profile, "package-2")).FullName;
        var older = Scratch.Write(Path.Combine(bench.Profile, "package-1", "app", "resources", "codex.exe"));
        bench.PackageFolders["OpenAI.Codex_2p2nqsd0c76g0"] = [newest, Path.Combine(bench.Profile, "package-1")];

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(older);

        var own = Scratch.Write(Path.Combine(localBin, "codex.exe"));

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(own);

        File.Delete(own);
        File.Delete(manifest);
        bench.PackageFolders.Clear();
        var npm = Scratch.Write(Npm(bench));

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(npm);

        File.Delete(npm);
        var search = Finder.Locate(Bench.Codex, plain, bench.Machine);
        var refusal = search.Problem!;

        await Assert.That(search.Program).IsNull();
        await Assert.That(refusal).Contains("codex.exe was not found on PATH");
        await Assert.That(refusal).Contains(localBin);
        await Assert.That(refusal).Contains("in the Codex desktop app's package 'OpenAI.Codex_2p2nqsd0c76g0'");
        await Assert.That(refusal).Contains(manifest);
        await Assert.That(refusal).Contains(Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex"));
        await Assert.That(refusal).EndsWith(", so what Codex has registered is not known.");
    }

    /// <summary>RegisterAI starts no batch file, because cmd.exe would read the arguments a second time.</summary>
    [Test]
    public async Task ABatchFileTheDesktopManifestNamesIsPassedOver()
    {
        using var bench = Bench.Create("searchbatch");
        var plain = Bench.Parse("status", "--name", "demo");
        var shim = Scratch.Write(Path.Combine(bench.Profile, "desktop", "codex.cmd"), "@\"%~dp0codex.exe\" %*\r\n");
        var npm = Scratch.Write(Npm(bench));

        bench.Variables["PATH"] = string.Empty;
        _ = Scratch.Write(Manifest(bench), Naming(shim));

        await Assert.That(Finder.Locate(Bench.Codex, plain, bench.Machine).Program).IsEqualTo(npm);

        File.Delete(npm);

        var search = Finder.Locate(Bench.Codex, plain, bench.Machine);
        await Assert.That(search.Program).IsNull();
        await Assert.That(search.Problem!).Contains($" Passed over: '{shim}', a batch file, which RegisterAI does not start.");
    }

    [Test]
    [Arguments("{}")]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("{\"entries\":{}}")]
    [Arguments("{\"entries\":[1,{\"paths\":{\"codexCliPath\":\"\\ud800\"}}]}")]
    public async Task ADesktopManifestOfAnotherShapeIsPassedOver(string text)
    {
        using var bench = Bench.Create("searchshape");
        var npm = Scratch.Write(Npm(bench));

        bench.Variables["PATH"] = string.Empty;
        _ = Scratch.Write(Manifest(bench), text);

        await Assert.That(Finder.Locate(Bench.Codex, Bench.Parse("status", "--name", "demo"), bench.Machine).Program).IsEqualTo(npm);
    }

    /// <summary>Versions are compared as numbers, so 26.1218 is above 26.99. A name without a version comes last.</summary>
    [Test]
    public async Task TheNewestStorePackageComesFirst()
    {
        string[] names = ["OpenAI.Codex_26.99.1.0_x64__2p2nqsd0c76g0", "odd", "OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0"];

        await Assert.That(string.Join(' ', StorePackages.NewestFirst(names))).IsEqualTo($"{names[2]} {names[0]} {names[1]}");
    }

    /// <summary>Where the desktop app says which program is its CLI.</summary>
    private static string Manifest(Bench bench) => Path.Combine(bench.Machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");

    private static string Naming(string program) => new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["paths"] = new JsonObject { ["codexCliPath"] = program } }) }.ToJsonString();

    private static string Npm(Bench bench) => Path.Combine(bench.Machine.AppData, "npm", "node_modules", "@openai", "codex", "bin", "codex.exe");
}
