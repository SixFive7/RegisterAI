// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Globalization;
using System.Text;
using RegisterAI.Harnesses.DeepSeek;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The lock DeepSeek Harness's own writers take: a file with a process id, which is waited for, never written past, and taken over once its process is gone.</summary>
internal sealed class DeepSeekLockTests
{
    // Windows gives out process ids from the lowest free one, and never one this high.
    private const string Gone = "2147483644\n";
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    /// <summary>The lock holds this process's id and a line feed while it is held, and is gone afterwards.</summary>
    /// <returns>The test.</returns>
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

    /// <summary>A lock that is held, or of which nobody can say that its process is gone, is waited for, and the file is not written past it.</summary>
    /// <param name="held">What the lock holds, null for a folder in its place, with <c>own</c> for a process that runs; 4 is Windows' own process, which may not be asked.</param>
    /// <returns>The test.</returns>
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

    /// <summary>A lock whose process is gone is taken over at once, and neither it nor the claim it is taken over with stays. While another program has that claim, the lock is that program's to take.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ALockWhoseProcessIsGoneIsTakenOver()
    {
        using var scratch = Scratch.Create("ds-gone");
        var file = scratch.In("f");
        await File.WriteAllTextAsync(file + ".lock", Gone);

        // The name the harness's own package gives the claim: sixteen digits of the hash of what the lock holds.
        var claim = file + ".lock.takeover-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(Gone)))[..16];
        await File.WriteAllTextAsync(claim, "1\n");

        await Assert.That(await DeepSeekLock.TakeAsync(file + ".lock", Short)).IsNull();
        File.Delete(claim);

        var wrote = await SettingsFile.WriteAsync(file, _ => new Planned("b"u8.ToArray(), null), TimeSpan.FromSeconds(30), lockWait: TimeSpan.Zero, takeLock: DeepSeekLock.TakeAsync);

        await Assert.That(wrote).IsEqualTo(new Wrote(true, null));
        await Assert.That(Directory.GetFileSystemEntries(scratch.Folder)).IsEquivalentTo((string[])[file]);
    }

    /// <summary>A folder the lock cannot be made in is an error of its own, and not a lock somebody holds.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ALockThatCannotBeMadeIsAnErrorOfItsOwn()
    {
        using var scratch = Scratch.Create("ds-none");

        _ = await Assert.That(async () => await DeepSeekLock.TakeAsync(scratch.In("none", "f.lock"), Short)).Throws<DirectoryNotFoundException>();
    }
}
