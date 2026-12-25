// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses;

/// <summary>
/// One harness: a program that starts MCP servers for a model and keeps a list of them.
/// Every harness gives the abstract members. The bodies of the virtual ones are the answer
/// of a harness that lacks the thing, so the engine never asks which harness it holds.
/// </summary>
/// <remarks>A harness keeps nothing between runs: what belongs to one is in its <see cref="HarnessRun"/>.</remarks>
internal abstract class Harness
{
    /// <summary>What the command line, the help text, <c>describe</c> and the sentences say of it.</summary>
    public abstract HarnessInfo Info { get; }

    /// <summary>Where its installers put its program, after PATH and the profile's <c>.local\bin</c>, in order.</summary>
    /// <param name="machine">Where to look.</param>
    /// <returns>The places. Each is asked for only when those before it held nothing.</returns>
    public abstract IEnumerable<Place> Places(Machine machine);

    /// <summary>The file an entry lives in, whether or not it exists.</summary>
    /// <param name="machine">The machine.</param>
    /// <returns>The file.</returns>
    public abstract string ConfigFile(Machine machine);

    /// <summary>
    /// Reads the entry of the name asked for, from its file or by asking its program. Every
    /// write is judged by this read, so it gives the command, each argument and each
    /// variable's name back exactly.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <returns>The entry; <see cref="Reading.Nothing"/>; why it could not be read; or <see cref="Reading.Unknown"/> when that takes its program, which was not found.</returns>
    public abstract Task<Reading> ReadAsync(HarnessRun run);

    /// <summary>
    /// The arguments that write the entry. They are asked for again with the variables'
    /// values masked, for what is shown. <c>--</c> ends the harness's own options, so a
    /// command or an argument that starts with a dash is not read as one.
    /// </summary>
    /// <param name="request">The name, the variables and the command line.</param>
    /// <returns>The arguments, one element each.</returns>
    public virtual IReadOnlyList<string> AddArguments(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ["mcp", "add", request.Name, .. request.Environment.SelectMany(pair => new[] { "--env", pair.Key + "=" + pair.Value }), "--", request.Command!, .. request.Arguments];
    }

    /// <summary>The arguments that remove the entry.</summary>
    /// <param name="name">The server's name.</param>
    /// <returns>The arguments.</returns>
    public virtual IReadOnlyList<string> RemoveArguments(string name) => ["mcp", "remove", name];

    /// <summary>Writes the entry, over the one there is when <see cref="HarnessInfo.WritesFile"/>. The engine reads it back, whatever this gives.</summary>
    /// <param name="run">The run.</param>
    /// <returns>What went wrong, as a sentence; null when nothing did.</returns>
    public virtual Task<string?> AddAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return run.WriteAsync(AddArguments(run.Request), AddArguments(run.Request.Masked(Redaction.Mark)), "writing");
    }

    /// <summary>Removes the entry. The engine reads that it is gone.</summary>
    /// <param name="run">The run.</param>
    /// <returns>What went wrong, as a sentence; null when nothing did.</returns>
    public virtual Task<string?> RemoveAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var arguments = RemoveArguments(run.Request.Name);

        return run.WriteAsync(arguments, arguments, "removing");
    }

    /// <summary>Why a file with its program's name that was come upon is another program. A file <c>--harness-exe</c> names is not asked about.</summary>
    /// <param name="file">The file, which exists.</param>
    /// <returns>Why, as the words after the file and a comma, or null when it is this harness.</returns>
    public virtual string? NotThisProgram(string file) => null;

    /// <summary>How its program is started from the file that was found or named: that file, or another program with leading arguments and variables of its own.</summary>
    /// <param name="file">The file, which exists.</param>
    /// <param name="machine">Where a second program is looked for.</param>
    /// <returns>The start, or why there is none.</returns>
    public virtual Launch Launch(string file, Machine machine) =>
        new(file) { Problem = HarnessProcess.IsBatchFile(file) ? "a batch file, which RegisterAI does not start" : null };

    /// <summary>A command the way the harness reads it before it starts it.</summary>
    /// <param name="command">The command as the entry spells it.</param>
    /// <param name="variable">Reads a variable.</param>
    /// <returns>The command with what the harness expands expanded.</returns>
    public virtual string Expand(string command, Func<string, string?> variable) => command;

    /// <summary>What goes with the caller's own entry, for status and register, where <see cref="ReadAsync"/> does not give it.</summary>
    /// <param name="run">The run.</param>
    /// <param name="entry">The entry as it was read.</param>
    /// <returns>What goes with it.</returns>
    public virtual Task<Held> HeldAsync(HarnessRun run, Entry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return Task.FromResult(entry.Held);
    }

    /// <summary>Writes the caller's own entry again where it stands, for a harness whose remove and add would lose something.</summary>
    /// <param name="run">The run.</param>
    /// <param name="before">The entry as it was found.</param>
    /// <returns><see cref="Change.Replaced"/> with the entry as it reads back, or <see cref="Change.Failed"/> with why; null when the engine is to remove the entry and add it again.</returns>
    public virtual Task<HarnessResult?> RewriteAsync(HarnessRun run, EntryView before) => Task.FromResult<HarnessResult?>(null);

    /// <summary>Makes the approval and the time limits that go with a registered entry as asked, and says what did not take.</summary>
    /// <param name="run">The run.</param>
    /// <param name="result">What was done so far; in a dry run, what would be.</param>
    /// <returns>The result with what this found and did.</returns>
    public virtual Task<HarnessResult> SettleAsync(HarnessRun run, HarnessResult result)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(result);

        var told = $"RegisterAI knows no way to approve a server's tools in {Info.Name}, so {ApprovalWords.Option} changed nothing there.";

        return Task.FromResult(run.Request.ToolApproval is null ? result : result with
        {
            Advice = [.. result.Advice, new(Vocabulary.SettingsNotSet, told)],
            Error = run.Request.ToolApproval is ApprovalWords.Unset ? null : told,
        });
    }

    /// <summary>Takes out what <see cref="SettleAsync"/> wrote outside the entry, once unregister leaves no entry of the caller's.</summary>
    /// <param name="run">The run.</param>
    /// <param name="result">What was done so far; in a dry run, what would be.</param>
    /// <returns>The result with what this found and did.</returns>
    public virtual Task<HarnessResult> ForgetAsync(HarnessRun run, HarnessResult result) => Task.FromResult(result);
}

/// <summary>What a harness says of itself.</summary>
/// <param name="Id">Its id on the command line and in every document.</param>
/// <param name="Name">Its name in a sentence.</param>
/// <param name="Executable">The file its program is looked for as.</param>
/// <param name="Home">The variable that moves its configuration folder, and that folder in the profile without it.</param>
/// <param name="ConfigText">Where an entry lives, for a person.</param>
/// <param name="SearchText">Where its program is looked for after PATH and <c>.local\bin</c>, for a person.</param>
/// <param name="AfterChange">What a person does to see a change, as sentences.</param>
internal sealed record HarnessInfo(
    string Id,
    string Name,
    string Executable,
    (string Variable, string Folder) Home,
    string ConfigText,
    IReadOnlyList<string> SearchText,
    string AfterChange)
{
    /// <summary>Whether RegisterAI reads an entry from its file, and does not ask its program.</summary>
    public bool ReadsFile { get; init; }

    /// <summary>Whether RegisterAI writes its file itself, because it has no command for that. Such a write also replaces, so nothing is removed first, and no command does the same by hand.</summary>
    public bool WritesFile { get; init; }

    /// <summary>What RegisterAI writes for it beside the entry's command line, and how, as sentences of the help text; null when nothing.</summary>
    public string? Writing { get; init; }

    /// <summary>The words <c>--tool-approval</c> takes for it beside approve and unset, each written as it is.</summary>
    public IReadOnlyList<string> ApprovalWords { get; init; } = [];

    /// <summary>The time limits RegisterAI can write in its entry.</summary>
    public IReadOnlyList<Setting> Settings { get; init; } = [];

    /// <summary>The variable spellings it expands in a command.</summary>
    public IReadOnlyList<string> ExpandsVariables { get; init; } = [];

    /// <summary>Whether it finds a bare command only on the PATH it was started with.</summary>
    public bool KeepsStartPath { get; init; }

    /// <summary>How a person switches an entry on in its file, as the words after "to switch it on,"; null when its entries have no switch.</summary>
    public string? SwitchOn { get; init; }

    /// <summary>Its configuration folder.</summary>
    /// <param name="machine">The machine.</param>
    /// <returns>The folder.</returns>
    public string HomeFolder(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return machine.Variable(Home.Variable) is { Length: > 0 } moved ? moved : Path.Combine(machine.Profile, Home.Folder);
    }
}

/// <summary>One place a harness's program can be in.</summary>
/// <param name="Named">The place in a sentence, after "was not found": <c>in '...'</c>.</param>
/// <param name="Files">The files to try, in order. What has to be read to name them is read here, as they are asked for: a place that cannot be read holds nothing.</param>
internal sealed record Place(string Named, IEnumerable<string> Files);

/// <summary>What is started to run a harness's program.</summary>
/// <param name="Executable">The executable.</param>
internal sealed record Launch(string Executable)
{
    /// <summary>What goes before the arguments of every call.</summary>
    public IReadOnlyList<string> Leading { get; init; } = [];

    /// <summary>The variables of every call, on top of RegisterAI's own.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>Why it cannot be started, as the words after the file and a comma, or null.</summary>
    public string? Problem { get; init; }
}
