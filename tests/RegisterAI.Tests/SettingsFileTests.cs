// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;
using RegisterAI.FakeHarness;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>A settings file that its harness writes too. Claude Code 2.1.353 was measured on 2026-12-21 to handle its lock the same way.</summary>
internal sealed class SettingsFileTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    [Test]
    public async Task ALockSomebodyHoldsIsWaitedForAndTheWriteFollowsItsRelease()
    {
        using var scratch = Scratch.Create("lock-held");
        var file = Seeded(scratch);
        var held = Directory.CreateDirectory(file + ".lock");
        var clock = Stopwatch.StartNew();
        var writing = SettingsFile.WriteAsync(file, Plus("b"), Budget, lockWait: TimeSpan.FromSeconds(20));

        await Task.Delay(TimeSpan.FromMilliseconds(400));
        await Assert.That(writing.IsCompleted).IsFalse();
        held.Delete();

        var wrote = await writing;

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(clock.Elapsed).IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(400));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a b");
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    /// <summary>Claude Code itself writes past such a lock too. Its own lock is a folder, and a file in that place counts the same.</summary>
    [Test]
    [Arguments("folder")]
    [Arguments("file")]
    public async Task ALockStillHeldAfterTheWaitIsWrittenPastAndLeft(string kind)
    {
        using var scratch = Scratch.Create("lock-past");
        var file = Seeded(scratch);

        if (kind is "folder")
        {
            _ = Directory.CreateDirectory(file + ".lock");
        }
        else
        {
            await File.WriteAllTextAsync(file + ".lock", "12345");
        }

        var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget, lockWait: TimeSpan.FromMilliseconds(300));

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a b");
        await Assert.That(Path.Exists(file + ".lock")).IsTrue();
    }

    /// <summary>The path is longer than Windows' old limit of 260 characters, so the lock is made through the long form of it.</summary>
    [Test]
    public async Task ALockOnALongPathIsTakenAndWaitedForAsAnyOther()
    {
        using var scratch = Scratch.Create("lock-long");
        var folder = Directory.CreateDirectory(Path.Combine(scratch.Folder, new string('d', 120), new string('e', 120))).FullName;
        var file = Path.Combine(folder, "settings.json");
        await File.WriteAllTextAsync(file, "a");

        await Assert.That((file + ".lock").Length).IsGreaterThan(260);

        var free = await SettingsFile.WriteAsync(file, Plus("b"), Budget);

        await Assert.That(free).IsEqualTo(new Wrote(true, null));
        await Assert.That(Path.Exists(file + ".lock")).IsFalse();

        _ = Directory.CreateDirectory(file + ".lock");
        var wait = TimeSpan.FromMilliseconds(400);
        var clock = Stopwatch.StartNew();
        var held = await SettingsFile.WriteAsync(file, Plus("c"), Budget, lockWait: wait);

        await Assert.That(held).IsEqualTo(new Wrote(true, null));
        await Assert.That(clock.Elapsed).IsGreaterThanOrEqualTo(wait);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a b c");
        await Assert.That(Path.Exists(file + ".lock")).IsTrue();
    }

    [Test]
    public async Task AnOldLockIsTakenOver()
    {
        using var scratch = Scratch.Create("lock-stale");
        var file = Seeded(scratch);
        var stale = Directory.CreateDirectory(file + ".lock");
        stale.LastWriteTimeUtc = DateTime.UtcNow - TimeSpan.FromMinutes(1);
        var wait = TimeSpan.FromSeconds(20);
        var clock = Stopwatch.StartNew();

        var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget, lockWait: wait);

        // Taken over, not waited out.
        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(clock.Elapsed).IsLessThan(wait);
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    [Test]
    public async Task AFileThatMovesWhileItIsWrittenIsPlannedAgain()
    {
        using var scratch = Scratch.Create("moved");
        var file = Seeded(scratch);
        var plans = 0;

        Planned plan(byte[]? current)
        {
            plans++;

            // Another writer lands between this plan and the write it asks for.
            if (plans is 1)
            {
                File.WriteAllText(file, "a other");
            }

            return new Planned(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(current!) + " b"), null);
        }

        var wrote = await SettingsFile.WriteAsync(file, plan, Budget);

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(plans).IsEqualTo(2);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a other b");
    }

    /// <summary>
    /// The file is read again before each try of the rename. A save between that read and the rename is not seen, so the holder
    /// here keeps the file open until a plan was made from its save.
    /// </summary>
    [Test]
    public async Task ASaveThatLandsWhileTheRenameWaitsIsPlannedAgain()
    {
        using var scratch = Scratch.Create("rename-waits");
        var file = Seeded(scratch);
        var holder = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 4096, FileOptions.Asynchronous);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Wrote> writing;

        Planned plan(byte[]? current)
        {
            if (current.AsSpan().SequenceEqual("a saved"u8))
            {
                _ = seen.TrySetResult();
            }

            return Plus("b")(current);
        }

        await using (holder)
        {
            writing = SettingsFile.WriteAsync(file, plan, Budget);

            while (!writing.IsCompleted && !Directory.EnumerateFiles(scratch.Folder, "settings.json.registerai-*.tmp").Any())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(5));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
            await Assert.That(writing.IsCompleted).IsFalse();
            holder.SetLength(0);
            await holder.WriteAsync("a saved"u8.ToArray());
            await holder.FlushAsync();
            await seen.Task.WaitAsync(Budget);
        }

        var wrote = await writing;

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a saved b");
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    /// <summary>The reason goes into a sentence with a full stop of its own, and Windows' message ends in one too.</summary>
    [Test]
    public async Task AFileThatCannotBeReplacedGivesAReasonWithoutAFullStopOfItsOwn()
    {
        using var scratch = Scratch.Create("read-only");
        var file = Seeded(scratch);
        File.SetAttributes(file, FileAttributes.ReadOnly);

        try
        {
            var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget);

            await Assert.That(wrote.Written).IsFalse();
            await Assert.That(wrote.Problem!).StartsWith($"'{file}' could not be replaced: ");
            await Assert.That(wrote.Problem!).DoesNotEndWith(".");
            await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a");
            await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    [Test]
    public async Task AFileThatKeepsMovingIsGivenUp()
    {
        using var scratch = Scratch.Create("moving");
        var file = Seeded(scratch);
        var plans = 0;

        Planned plan(byte[]? current)
        {
            File.WriteAllText(file, "moved " + ++plans);

            return new Planned(Encoding.UTF8.GetBytes("mine"), null);
        }

        var wrote = await SettingsFile.WriteAsync(file, plan, Budget);

        await Assert.That(wrote.Written).IsFalse();
        await Assert.That(wrote.Problem!).Contains("kept changing");
        await Assert.That(plans).IsEqualTo(SettingsFile.Attempts);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("moved " + SettingsFile.Attempts);
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    [Test]
    public async Task ANewFileIsWrittenWithItsFolderAndNothingIsWrittenWhenNothingChanges()
    {
        using var scratch = Scratch.Create("new");
        var file = scratch.In("config", "settings.json");

        var wrote = await SettingsFile.WriteAsync(file, current => new Planned(current is null ? Encoding.UTF8.GetBytes("new") : null, null), Budget);

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("new");

        var unchanged = await SettingsFile.WriteAsync(file, _ => Planned.Unchanged, Budget);

        await Assert.That(unchanged).IsEqualTo(new Wrote(false, null));
        await Assert.That(string.Join(' ', Directory.GetFileSystemEntries(scratch.In("config")).Select(Path.GetFileName))).IsEqualTo("settings.json");
    }

    [Test]
    public async Task APlansRefusalIsPassedOn()
    {
        using var scratch = Scratch.Create("refused");
        var file = Seeded(scratch);

        var wrote = await SettingsFile.WriteAsync(file, _ => Planned.Refused("it is of another kind"), Budget);

        await Assert.That(wrote).IsEqualTo(new Wrote(false, "it is of another kind"));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a");
    }

    /// <summary>
    /// The name of a temporary file has the id of the process that made it. The file goes when that process has ended, and also
    /// when the process with that id started after the file was made, because it is then another one.
    /// </summary>
    [Test]
    public async Task ATemporaryFileARunLeftIsRemovedByTheNextWriteOnceItsRunHasEnded()
    {
        using var scratch = Scratch.Create("leftover");
        var file = Seeded(scratch);

        // Each file is made while its process runs, as in a real run. The first process is held until the write is over, so that no
        // other one gets its id.
        using var held = Running();
        var mine = Environment.ProcessId;

        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{held.Id}-0000000a.tmp"), "ended, held");
        await File.WriteAllTextAsync(scratch.In($"other.json.registerai-{held.Id}-0000000d.tmp"), "another file");
        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{held.Id}-e.tmp"), "another form");
        await held.KillAsync();

        using (var closed = Running())
        {
            await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{closed.Id}-0000000b.tmp"), "ended, let go");
        }

        var younger = scratch.In($"settings.json.registerai-{mine}-0000000f.tmp");
        await File.WriteAllTextAsync(younger, "younger");
        File.SetCreationTimeUtc(younger, Process.GetCurrentProcess().StartTime.ToUniversalTime() - TimeSpan.FromHours(1));
        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{mine}-0000000c.tmp"), "running");

        var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget);
        string[] kept = ["settings.json", $"settings.json.registerai-{mine}-0000000c.tmp", $"other.json.registerai-{held.Id}-0000000d.tmp", $"settings.json.registerai-{held.Id}-e.tmp"];

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(Listed(scratch)).IsEqualTo(string.Join(' ', kept.Order(StringComparer.Ordinal)));
    }

    /// <summary>A process that runs longer than the test.</summary>
    private static RunningChild Running() => Child.Start(FakeHarnesses.Executable, [AppServerModel.StandInArgument]);

    private static string Seeded(Scratch scratch)
    {
        var file = scratch.In("settings.json");
        File.WriteAllText(file, "a");

        return file;
    }

    private static Func<byte[]?, Planned> Plus(string word) =>
        current => new Planned(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(current ?? []) + " " + word), null);

    private static string Listed(Scratch scratch) =>
        string.Join(' ', Directory.GetFileSystemEntries(scratch.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
}
