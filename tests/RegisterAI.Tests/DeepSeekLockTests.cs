// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Text;
using RegisterAI.Harnesses.DeepSeek;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The lock that DeepSeek Harness's own writers take: a file with the id of the process that holds it.</summary>
internal sealed class DeepSeekLockTests
{
    // Windows gives out the lowest process ids that are free, and never one this high.
    private const string Gone = "2147483644\n";
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Test]
    public async Task TheLockNamesThisProcessAndGoesWithIt()
    {
        using var scratch = Scratch.Create("ds-lock");
        var path = scratch.In("f.lock");

        using (await DeepSeekLock.TakeAsync(path, Short))
        {
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}\n"));
        }

        await Assert.That(File.Exists(path)).IsFalse();
    }

    /// <summary>
    /// A lock counts as held unless it has the id of a process that is gone, with a line feed behind it. "own" stands for this
    /// process, 4 is a process of Windows that may not be asked, and null puts a folder in the place of the lock.
    /// </summary>
    [Test]
    [Arguments("own\n")]
    [Arguments("own")]
    [Arguments("")]
    [Arguments("0\n")]
    [Arguments("4\n")]
    [Arguments("2147483644")]
    [Arguments("4294967295\n")]
    [Arguments("999999999 \n")]
    [Arguments(null)]
    public async Task NothingIsWrittenPastALockThatIsHeld(string? held)
    {
        using var scratch = Scratch.Create("ds-held");
        var file = scratch.In("f");
        await File.WriteAllTextAsync(file, "a");

        if (held is null)
        {
            _ = Directory.CreateDirectory(file + ".lock");
        }
        else
        {
            await File.WriteAllTextAsync(file + ".lock", held.Replace("own", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        var clock = Stopwatch.StartNew();
        var wrote = await SettingsFile.WriteAsync(file, _ => new Planned("b"u8.ToArray(), null), TimeSpan.FromSeconds(30), lockWait: Short, takeLock: DeepSeekLock.TakeAsync);

        await Assert.That(wrote.Written).IsFalse();
        await Assert.That(wrote.Problem!).Contains($"its lock '{file}.lock'");
        await Assert.That(clock.Elapsed).IsGreaterThanOrEqualTo(Short);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("a");
        await Assert.That(Directory.GetFileSystemEntries(scratch.Folder).Length).IsEqualTo(2);
    }

    /// <summary>A lock is taken over under a claim, which is a file beside it. While another program has the claim, the lock is left to that program.</summary>
    [Test]
    public async Task ALockWhoseProcessIsGoneIsTakenOver()
    {
        using var scratch = Scratch.Create("ds-gone");
        var file = scratch.In("f");
        await File.WriteAllTextAsync(file + ".lock", Gone);

        // The harness's own package names the claim by the first sixteen digits of a hash of the lock's text.
        var claim = file + ".lock.takeover-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(Gone)))[..16];
        await File.WriteAllTextAsync(claim, "1\n");

        await Assert.That(await DeepSeekLock.TakeAsync(file + ".lock", Short)).IsNull();
        File.Delete(claim);

        var wrote = await SettingsFile.WriteAsync(file, _ => new Planned("b"u8.ToArray(), null), TimeSpan.FromSeconds(30), lockWait: TimeSpan.Zero, takeLock: DeepSeekLock.TakeAsync);

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(Directory.GetFileSystemEntries(scratch.Folder)).IsEquivalentTo((string[])[file]);
    }

    [Test]
    public async Task ALockThatCannotBeMadeIsAnErrorOfItsOwn()
    {
        using var scratch = Scratch.Create("ds-none");

        _ = await Assert.That(async () => await DeepSeekLock.TakeAsync(scratch.In("none", "f.lock"), Short)).Throws<DirectoryNotFoundException>();
    }
}
