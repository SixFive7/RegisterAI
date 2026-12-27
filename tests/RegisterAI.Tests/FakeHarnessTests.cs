// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The fake answers as each harness was measured to. RealHarnessTests holds the real ones to the same facts, so that a harness that changes makes a test fail.</summary>
internal sealed class FakeHarnessTests
{
    [Test]
    public async Task AnEntryIsAddedListedAndRemovedAsMeasured()
    {
        using var scratch = Scratch.Create("fake-entry");

        await Assert.That(await EntryDialect.HeardAsync(FakeHarnesses.Install(scratch), scratch)).IsEqualTo(EntryDialect.Expected);
    }

    [Test]
    public async Task CodexTakesSettingsThroughAppServerAndPrintsThemInGet()
    {
        using var scratch = Scratch.Create("fake-settings");

        await Assert.That(await CodexDialect.SettingsHeardAsync(FakeHarnesses.Install(scratch).Codex, scratch)).IsEqualTo(CodexDialect.Expected);
    }

    [Test]
    public async Task CodexRefusesAHomeThatDoesNotExist()
    {
        using var scratch = Scratch.Create("fake-home");
        var missing = scratch.In("no-such-home");
        var sandbox = Tool.Sandbox(scratch);

        sandbox["CODEX_HOME"] = missing;

        var refused = await Child.RunAsync(FakeHarnesses.Install(scratch).Codex, ["mcp", "list", "--json"], Tool.Budget, scratch.Folder, sandbox);

        await Assert.That(refused.ExitCode).IsEqualTo(1);
        await Assert.That(refused.Error).Contains("does not exist");
        await Assert.That(Directory.Exists(missing)).IsFalse();
    }
}
