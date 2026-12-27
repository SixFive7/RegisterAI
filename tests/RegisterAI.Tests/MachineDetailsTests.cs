// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Security.Principal;
using System.Text;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// What build\Find-MachineDetails.ps1 finds in the repository, the published executable and files that a test plants. What
/// is planted is put together from this machine, so that this file does not hold it.
/// </summary>
internal sealed class MachineDetailsTests
{
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Git takes these before the address on its command line.</summary>
    private static readonly Dictionary<string, string?> Nobody = new() { ["GIT_AUTHOR_EMAIL"] = null, ["GIT_COMMITTER_EMAIL"] = null };

    [Test]
    [Arguments("-WorkingTree")]
    [Arguments("-History")]
    public async Task TheRepositoryNamesNoMachine(string what) => await Assert.That(await FoundAsync(RepositoryTree.Root, what)).IsEmpty();

    [Test]
    public async Task ThePublishedExecutableNamesNoMachine()
    {
        var executable = Published.Require();

        await Assert.That(await FoundAsync(RepositoryTree.Root, "-Path", executable)).IsEmpty();
        await Assert.That(Encoding.Latin1.GetString(await File.ReadAllBytesAsync(executable))).DoesNotContain(RepositoryTree.Root);
    }

    [Test]
    public async Task EachRuleFindsWhatItIsForInFilesAndInTheHistory()
    {
        using var scratch = Scratch.Create("details");
        var repository = Directory.CreateDirectory(scratch.In("repository")).FullName;

        await GitAsync(repository, "init", "-q");
        await File.WriteAllLinesAsync(Path.Combine(repository, "planted.txt"),
        [
            Profile,
            Profile.Replace(@"\", @"\\", StringComparison.Ordinal),
            Profile.Replace('\\', '/'),
            "/home/" + Environment.UserName + "/x",
            "built on " + Environment.MachineName + " today",
            WindowsIdentity.GetCurrent().User!.Value,
            "someone" + "@contoso.com",
            "Q" + @":\Private\notes.txt",
        ]);
        await File.WriteAllLinesAsync(Path.Combine(repository, "allowed.txt"),
        [
            @"C:\Apps\Demo\demo-mcp.exe",
            @"C:\\Tools\\codex.exe",
            @"C:\Users\<you>\.claude.json",
            "D:/Other/demo-mcp.exe",
            "someone@example.com",
            "Copyright 2026 " + Environment.UserName + " Somebody",
        ]);

        const string Planted = "planted.txt:1: profile-path, planted.txt:1: user-name, planted.txt:1: drive-path, "
            + "planted.txt:2: profile-path, planted.txt:2: user-name, planted.txt:2: drive-path, "
            + "planted.txt:3: profile-path, planted.txt:3: user-name, planted.txt:3: drive-path, "
            + "planted.txt:4: user-name, planted.txt:5: machine-name, planted.txt:6: account-sid, planted.txt:7: mail-address, planted.txt:8: drive-path";

        await Assert.That(Places(await FoundAsync(repository, "-WorkingTree"))).IsEqualTo(Planted);
        await Assert.That(await FoundAsync(repository)).IsEmpty();

        await GitAsync(repository, "add", ".");
        await Assert.That(Places(await FoundAsync(repository))).IsEqualTo(Planted);

        await GitAsync(repository, "commit", "-q", "-m", "planted");
        await GitAsync(repository, "rm", "-q", "planted.txt");
        await GitAsync(repository, "commit", "-q", "-m", "removed");
        await Assert.That(await FoundAsync(repository)).IsEmpty();
        await Assert.That(await FoundAsync(repository, "-History")).Contains(" planted.txt: mail-address: someone" + "@contoso.com");
    }

    /// <summary>Whoever commits has an address, which is no finding. The name of the machine in it is one, for the author and for the committer.</summary>
    [Test]
    public async Task TheMachineInACommittersAddressIsFound()
    {
        using var scratch = Scratch.Create("details");

        await GitAsync(scratch.Folder, "init", "-q");
        await GitAsync(scratch.Folder, "commit", "-q", "--allow-empty", "-m", "here");
        await GitAsync(scratch.Folder, "-c", "user.email=tests@" + Environment.MachineName + ".local", "commit", "-q", "--allow-empty", "-m", "there");

        await Assert.That((await FoundAsync(scratch.Folder, "-History")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split(": ", 2)[^1])).IsEquivalentTo(["machine-name: " + Environment.MachineName, "machine-name: " + Environment.MachineName]);
    }

    /// <summary>A program holds text in UTF-16 as well, and bytes that only look like an address or a path.</summary>
    [Test]
    public async Task AProgramIsReadAsBytes()
    {
        using var scratch = Scratch.Create("details");
        var program = scratch.In("program.bin");

        await File.WriteAllBytesAsync(program, [0, 1, .. Encoding.Unicode.GetBytes(Profile), 0, 0, 3]);
        await Assert.That(await FoundAsync(scratch.Folder, "-Path", program)).Contains(": profile-path: ");

        // What stands right before a text in UTF-16 must not take its first letter.
        await File.WriteAllBytesAsync(program, [.. "abc"u8, .. Encoding.Unicode.GetBytes("Q" + @":\Private\notes.txt")]);
        await Assert.That(await FoundAsync(scratch.Folder, "-Path", program)).Contains(": drive-path: ");

        await File.WriteAllBytesAsync(program, [0, .. "Y@System.GC.HeapAffinitizeRanges"u8, 0, .. "(p:/2)"u8, 0]);
        await Assert.That(await FoundAsync(scratch.Folder, "-Path", program)).IsEmpty();
    }

    /// <summary>The findings without the text that was found.</summary>
    private static string Places(string found) =>
        string.Join(", ", found.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => string.Join(':', line.Split(':').Take(3))));

    private static async Task<string> FoundAsync(string repository, params string[] arguments)
    {
        var script = Path.Combine(RepositoryTree.Root, "build", "Find-MachineDetails.ps1");
        var run = await Child.RunAsync("pwsh", ["-NoProfile", "-File", script, "-Repository", repository, .. arguments], TimeSpan.FromMinutes(2));

        return run.ExitCode == (run.Output.Length is 0 ? 0 : 1) ? run.Output : throw new InvalidOperationException($"The scan ended with exit code {run.ExitCode}: {run.Error}");
    }

    private static async Task GitAsync(string repository, params string[] arguments)
    {
        var run = await Child.RunAsync("git", ["-C", repository, "-c", "user.name=Tests", "-c", "user.email=tests@example.com", .. arguments], TimeSpan.FromMinutes(1), environment: Nobody);

        await Assert.That(run.Error).IsEmpty();
        await Assert.That(run.ExitCode).IsEqualTo(0);
    }
}
