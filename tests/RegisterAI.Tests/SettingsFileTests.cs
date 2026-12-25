// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// A settings file written in one step beside the client that writes it too: the client's
/// lock waited for, taken over when it is old and written past when the wait is over, the
/// file planned again when it moved, and nothing left behind, as Claude Code 2.1.353 was
/// measured to do on 2026-12-21.
/// </summary>
internal sealed class SettingsFileTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    /// <summary>A lock somebody holds is waited for, and the write follows its release and leaves no lock of its own.</summary>
    /// <returns>The test.</returns>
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

    /// <summary>A lock still held after the wait is written past, as Claude Code itself does, and left in place.</summary>
    /// <param name="kind">A folder, as the client's lock is, or a file in its place.</param>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// A lock beside a file whose path is longer than Windows' old limit of 260 characters is
    /// taken and waited for as any other: the lock is made in the long form of the path, and
    /// one that is held is waited for, written past and left.
    /// </summary>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// A file Claude Code writes without a lock, as it writes a project's settings.local.json,
    /// is written without one: a lock folder beside it is neither waited for nor touched,
    /// and none is made.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileWrittenWithoutALockNeitherWaitsForOneNorTouchesIt()
    {
        using var scratch = Scratch.Create("lock-none");
        var file = Seeded(scratch);
        var held = Directory.CreateDirectory(file + ".lock");
        var wait = TimeSpan.FromSeconds(20);
        var clock = Stopwatch.StartNew();

        var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget, locked: false, lockWait: wait);

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(clock.Elapsed).IsLessThan(wait);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a b");
        await Assert.That(Directory.Exists(held.FullName)).IsTrue();

        held.Delete();
        await Assert.That(await SettingsFile.WriteAsync(file, Plus("c"), Budget, locked: false)).IsEqualTo(new Wrote(true, null));
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    /// <summary>A lock older than the client's stale time is taken over at once, and the write removes the lock it took.</summary>
    /// <returns>The test.</returns>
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

    /// <summary>A file that another program changes between the plan and the rename is planned again from what it then holds, so neither change is lost.</summary>
    /// <returns>The test.</returns>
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
    /// A program that holds the file without letting it be deleted, and saves into it in
    /// place while the rename waits for it, keeps its save: the file is read again before
    /// each try of the rename, and planned again from what it then holds. A save that lands
    /// and is let go between one read and the rename after it is not seen; the holder here
    /// lets go 30 ms after its save.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ASaveThatLandsWhileTheRenameWaitsIsPlannedAgain()
    {
        using var scratch = Scratch.Create("rename-waits");
        var file = Seeded(scratch);
        var holder = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 4096, FileOptions.Asynchronous);
        Task<Wrote> writing;

        await using (holder.ConfigureAwait(false))
        {
            writing = SettingsFile.WriteAsync(file, Plus("b"), Budget);

            while (!writing.IsCompleted && !Directory.EnumerateFiles(scratch.Folder, "settings.json.registerai-*.tmp").Any())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(5));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
            await Assert.That(writing.IsCompleted).IsFalse();
            holder.SetLength(0);
            await holder.WriteAsync("a saved"u8.ToArray());
            await holder.FlushAsync();

            // The save is on the disk a while before the file is let go, longer than the time
            // from one read of the file to the rename after it, which no read can guard.
            await Task.Delay(TimeSpan.FromMilliseconds(30));
        }

        var wrote = await writing;

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a saved b");
        await Assert.That(Listed(scratch)).IsEqualTo("settings.json");
    }

    /// <summary>
    /// A file that cannot be replaced, such as a read-only one, is left as it was, and the
    /// reason is a clause without a full stop of its own, which the sentence it goes into
    /// ends: Windows' own message ends in one.
    /// </summary>
    /// <returns>The test.</returns>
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

    /// <summary>A file that keeps moving is given up after a bounded number of plans, and nothing is written over it.</summary>
    /// <returns>The test.</returns>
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

    /// <summary>A file that does not exist is written with its folder, and a plan that changes nothing writes nothing.</summary>
    /// <returns>The test.</returns>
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

    /// <summary>A plan's refusal is passed on, and the file is not touched.</summary>
    /// <returns>The test.</returns>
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
    /// A temporary file a run left beside the file when it was ended before its rename is
    /// removed by the next write: one named for a process that was ended, whether or not a
    /// handle to it is still open, and one named for a process that started after the file
    /// was made, which therefore did not make it. One named for a process that runs and is
    /// older than the file stays, and so does one of another file, or of another form.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ATemporaryFileARunLeftIsRemovedByTheNextWriteOnceItsRunHasEnded()
    {
        using var scratch = Scratch.Create("leftover");
        var file = Seeded(scratch);

        // Each made while its process runs, as a run's own is; the first process stays open
        // until the write is over, so its number is not given to another, and the second
        // is let go, so its number is free.
        using var held = Running();
        using var closed = Running();
        var mine = Environment.ProcessId;

        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{held.Id}-0000000a.tmp"), "ended, held");
        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{closed.Id}-0000000b.tmp"), "ended, let go");
        await File.WriteAllTextAsync(scratch.In($"other.json.registerai-{held.Id}-0000000d.tmp"), "another file");
        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{held.Id}-e.tmp"), "another form");

        foreach (var process in new[] { held, closed })
        {
            process.Kill();
            await process.WaitForExitAsync();
        }

        closed.Dispose();

        var younger = scratch.In($"settings.json.registerai-{mine}-0000000f.tmp");
        await File.WriteAllTextAsync(younger, "younger");
        File.SetCreationTimeUtc(younger, Process.GetCurrentProcess().StartTime.ToUniversalTime() - TimeSpan.FromHours(1));
        await File.WriteAllTextAsync(scratch.In($"settings.json.registerai-{mine}-0000000c.tmp"), "running");

        var wrote = await SettingsFile.WriteAsync(file, Plus("b"), Budget);
        string[] kept = ["settings.json", $"settings.json.registerai-{mine}-0000000c.tmp", $"other.json.registerai-{held.Id}-0000000d.tmp", $"settings.json.registerai-{held.Id}-e.tmp"];

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(Listed(scratch)).IsEqualTo(string.Join(' ', kept.Order(StringComparer.Ordinal)));
    }

    /// <summary>A process that runs until it is ended: the fake client's stand-in for git, without a window.</summary>
    private static Process Running()
    {
        var start = new ProcessStartInfo(FakeClients.Executable, AppServerModel.StandInArgument)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Child.Utf8,
            StandardErrorEncoding = Child.Utf8,
        };

        lock (ClientProcess.InheritableEnds)
        {
            return Process.Start(start)!;
        }
    }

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
