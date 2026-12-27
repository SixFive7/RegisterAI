// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses;

/// <summary>
/// What RegisterAI knows of one harness. Four members have to be written; the others have a default
/// that most harnesses can keep. One instance serves every call, so what belongs to a call is in HarnessRun.
/// </summary>
internal abstract class Harness
{
    public abstract HarnessInfo Info { get; }

    /// <summary>Where its installers put it, in the order to look, after PATH and .local\bin.</summary>
    public abstract IEnumerable<Place> Places(Machine machine);

    /// <summary>The file its entries are in, whether it exists or not.</summary>
    public abstract string ConfigFile(Machine machine);

    /// <summary>
    /// Reads the entry: its command, its arguments in order and the names of its variables, exactly.
    /// Reading.Nothing when there is none, Reading.Unknown when the harness has to be asked and is
    /// not there, and a reason when its file or its answer cannot be read.
    /// </summary>
    public abstract Task<Reading> ReadAsync(HarnessRun run);

    /// <summary>The arguments that add the entry. Also asked for with masked values, to show them.</summary>
    public virtual IReadOnlyList<string> AddArguments(Request request) =>
        ["mcp", "add", request.Name, .. request.Environment.SelectMany(pair => new[] { "--env", pair.Key + "=" + pair.Value }), "--", request.Command!, .. request.Arguments];

    public virtual IReadOnlyList<string> RemoveArguments(string name) => ["mcp", "remove", name];

    /// <summary>Adds the entry. Null, or a sentence that says what went wrong. The engine reads the entry back either way.</summary>
    public virtual Task<string?> AddAsync(HarnessRun run) =>
        run.WriteAsync(AddArguments(run.Request), AddArguments(run.Request.Masked(Redaction.Mark)), "writing");

    public virtual Task<string?> RemoveAsync(HarnessRun run)
    {
        var arguments = RemoveArguments(run.Request.Name);

        return run.WriteAsync(arguments, arguments, "removing");
    }

    /// <summary>Why a file the search found is not this harness, or null. A path the caller gave is not asked about.</summary>
    public virtual string? NotThisProgram(string file) => null;

    /// <summary>What to start for a file that was found, or why it cannot be started.</summary>
    public virtual Launch Launch(string file, Machine machine) =>
        new(file) { Problem = HarnessProcess.IsBatchFile(file) ? "a batch file, which RegisterAI does not start" : null };

    /// <summary>The command with its variables replaced as the harness does it.</summary>
    public virtual string Expand(string command, Func<string, string?> variable) => command;

    /// <summary>Reads the approval and the time limits, for a harness that does not give them with the entry.</summary>
    public virtual Task<Held> ReadSettingsAsync(HarnessRun run, Entry entry) =>
        Task.FromResult(entry.Held);

    /// <summary>
    /// Replaces the caller's own entry in place, for a harness where a remove and an add would lose its
    /// settings, reads it back and returns Replaced or Failed. Null leaves it to remove and add.
    /// </summary>
    public virtual Task<HarnessResult?> RewriteAsync(HarnessRun run, EntryView before) => Task.FromResult<HarnessResult?>(null);

    /// <summary>
    /// Applies the approval and the time limits once the entry is there, also when it was already.
    /// A dry run only says what would change.
    /// </summary>
    public virtual Task<HarnessResult> ApplySettingsAsync(HarnessRun run, HarnessResult result)
    {
        var told = $"RegisterAI knows no way to approve a server's tools in {Info.Name}, so it left that as it was.";

        return Task.FromResult(run.Request.ToolApproval is null ? result : result with
        {
            Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, told)],
            Error = run.Request.ToolApproval is ApprovalWords.Unset ? null : told,
        });
    }

    /// <summary>Takes away what is left of the server once its entry is gone, or says so in a dry run.</summary>
    public virtual Task<HarnessResult> AfterUnregisterAsync(HarnessRun run, HarnessResult result) => Task.FromResult(result);
}

/// <summary>The facts about a harness that the search, the checks of the command line, help and describe share.</summary>
internal sealed record HarnessInfo(
    string Id,
    string Name,
    string Executable,
    (string Variable, string Folder) Home,
    string ConfigText,
    IReadOnlyList<string> SearchText,
    string AfterChange)
{
    public bool ReadsFile { get; init; }

    /// <summary>RegisterAI edits the file itself. A replacement is then one step, and there is no command to do it by hand.</summary>
    public bool WritesFile { get; init; }

    /// <summary>What the help adds about the way it is written.</summary>
    public string? Writing { get; init; }

    /// <summary>The words of --tool-approval that this harness takes beside approve and unset.</summary>
    public IReadOnlyList<string> ApprovalWords { get; init; } = [];

    public IReadOnlyList<Setting> Settings { get; init; } = [];

    public IReadOnlyList<string> ExpandsVariables { get; init; } = [];

    /// <summary>A running harness keeps the PATH it was started with.</summary>
    public bool KeepsStartPath { get; init; }

    /// <summary>How a person switches an entry on, or null where an entry has no switch.</summary>
    public string? SwitchOn { get; init; }

    /// <summary>Its configuration folder. RegisterAI starts it in the profile folder, so a relative one is found from there.</summary>
    public string HomeFolder(Machine machine) => Path.GetFullPath(machine.Variable(Home.Variable) is { Length: > 0 } moved ? moved : Home.Folder, machine.Profile);
}

/// <summary>A place to look: its name for a message, such as "on PATH", and the files that could be the harness.</summary>
internal sealed record Place(string Named, IEnumerable<string> Files);

internal sealed record Launch(string Executable)
{
    /// <summary>Arguments that go before those of every command.</summary>
    public IReadOnlyList<string> Leading { get; init; } = [];

    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>Why the file cannot be started, or null.</summary>
    public string? Problem { get; init; }
}
