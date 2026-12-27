# Adding a harness

In the program, one more harness is one folder with one class, and one line in a list. The
engine, the command line and the output stay as they are.

You do not have to write code to help. The facts of step 1, tried out well, are half of the
work, and an [issue](https://github.com/SixFive7/RegisterAI/issues/new?template=harness.yml)
is the place for them. If you do want to write the code, open that issue first as well.

- [Can it be supported?](#can-it-be-supported)
- [1. Find out the facts](#1-find-out-the-facts)
- [2. Write the class](#2-write-the-class)
- [3. Teach the fake harness](#3-teach-the-fake-harness)
- [4. Test it](#4-test-it)
- [5. Write its page](#5-write-its-page)
- [Done when](#done-when)

## Can it be supported?

A harness fits when all of these hold:

- it runs on Windows x64 and starts local MCP servers;
- an entry can belong to the user, and not only to one project;
- an entry can be read back exactly: the command, each argument and each variable's name. A
  table made for people, with the arguments joined, is not enough;
- it has a command that adds and removes a server without asking anything and without a
  window. A harness without one needs a file that RegisterAI can change safely, which means
  that the harness can try a changed copy first. Open an issue before you start on one.

## 1. Find out the facts

Work in scratch: point the harness's configuration folder, `USERPROFILE` and `HOME` at an
empty folder. Write down the version and the day of each fact.

| Question | What it decides |
|---|---|
| What is its program called, and where do its installers put it? Is there another program of that name? | `Places`, `NotThisProgram`; `Launch` when it is a batch file |
| Which command adds a server for the user, and in which order do name, variables and command go? | `AddArguments` |
| What happens when the name exists already, and when there is nothing to remove? | `RewriteAsync`: whether a remove and an add lose something |
| Which command or file shows an entry? Does it show the values of variables? | `ReadAsync`, and `HasValue` of the entry, which `Entries.FromJson` fills in by itself: set it to null when the harness prints stars in place of a value, or every write with a variable fails. `File`, when the harness has more than one file |
| Do quotes, `%`, `$`, a backslash at the end and an accented letter come back unchanged? | Whether it can be supported |
| Which file holds the entries, and which variable moves it? | `ConfigFile`, and the tests |
| Does it replace variables in a command, and in which spelling? | `Expand` |
| Does it ask before it runs a tool? What stops that for one server, and what wins over it? | `ReadSettingsAsync`, `ApplySettingsAsync` |
| Has it time limits for a start and for a tool, and what are they when none is set? | `Settings` |
| Can an entry be switched off, and does the harness say so? | `ReadAsync`, and `SwitchOn` in `Info` |
| When does an open session see a change? | The last text of `Info` |
| What does a project's entry of the same name do? | Its page |
| How long does a write take, and what is left when it is cut off? | Whether 3 seconds is enough. If not, say so in the issue |

## 2. Write the class

Make `src/RegisterAI/Harnesses/<Name>/<Name>Harness.cs`, with a class that derives from
`Harness`. Add a line to the list in `src/RegisterAI/Harnesses/HarnessList.cs`. For the class
below, that line is `new Sample.SampleHarness(),`. Nothing else in the program names your harness,
and a test holds that.

**Four members every harness gives:**

| Member | What it answers |
|---|---|
| `Info` | Its id, name and program; the variable and the folder of its configuration; two texts for `describe`, on where the entries are and where the program is looked for; and what a person does after a change |
| `Places(machine)` | Where its installers put the program, after the PATH and `.local\bin`, in order |
| `ConfigFile(machine)` | The file an entry lives in, whether or not it exists |
| `ReadAsync(run)` | The entry of the name asked for; or nothing; or why it could not be read; or, when only its program can tell and that was not found, that it is not known |

This is a whole harness. It has `mcp add` and `mcp remove`, keeps its entries in a JSON file,
and spells the option for a variable `-e`:

```csharp
// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI.Harnesses.Sample;

/// <summary>A harness with a command, a JSON file and nothing else.</summary>
internal sealed class SampleHarness : Harness
{
    /// <inheritdoc/>
    public override HarnessInfo Info { get; } = new(
        "sample",
        "Sample",
        "sample.exe",
        ("SAMPLE_HOME", ".sample"),
        "%SAMPLE_HOME%\\settings.json when that variable is set, else %USERPROFILE%\\.sample\\settings.json",
        ["an npm global install, %APPDATA%\\npm\\node_modules\\sample\\bin"],
        "Sample reads its servers when it starts. Start it again to use this one.")
    {
        ReadsFile = true,
    };

    /// <inheritdoc/>
    public override IEnumerable<Place> Places(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var folder = Path.Combine(machine.AppData, "npm", "node_modules", "sample", "bin");

        yield return new($"in '{folder}'", [Path.Combine(folder, Info.Executable)]);
    }

    /// <inheritdoc/>
    public override string ConfigFile(Machine machine) => Path.Combine(Info.HomeFolder(machine), "settings.json");

    /// <inheritdoc/>
    public override Task<Reading> ReadAsync(HarnessRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return Task.FromResult(Entries.FromJsonFile(run.Config, "mcpServers", run.Request.Name));
    }

    /// <inheritdoc/>
    public override IReadOnlyList<string> AddArguments(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ["mcp", "add", .. request.Environment.SelectMany(pair => new[] { "-e", pair.Key + "=" + pair.Value }), request.Name, "--", request.Command!, .. request.Arguments];
    }
}
```

`ReadsFile` says that the entry is read from its file, so no program is needed for that. For a
harness that shows its entries through a command, look at a class in `Harnesses/` without it.

**The other members have an answer already**, the one of a harness that lacks the thing.
Override one only when yours has it:

| Member | Without it |
|---|---|
| `AddArguments`, `RemoveArguments` | `mcp add <name> --env KEY=VALUE -- <command> <args>`, `mcp remove <name>` |
| `NotThisProgram(file)` | Any file of the right name is taken |
| `Launch(file, machine)` | The file that was found is started, and a batch file is refused. Yours can name another program, arguments that go first, and variables |
| `Expand(command, variable)` | Variables in a command stay as they are |
| `ReadSettingsAsync(run, entry)` | The approval and the time limits are those `ReadAsync` gave with the entry, if any |
| `ApplySettingsAsync(run, result)` | No approval or time limit is written. With `--tool-approval` the advice says so, and `approve` gives exit code 6. A time limit that is not in `Settings` gets its advice from RegisterAI itself |
| `AfterUnregisterAsync(run, result)` | Nothing is left outside the entry after `unregister` |
| `RewriteAsync(run, before)` | An entry that has to change is removed and added again |
| `AddAsync(run)`, `RemoveAsync(run)` | The two commands above are run. Yours gives what went wrong as a sentence, or null; RegisterAI reads the entry back whatever it gives |

More of `Info`, each left out when it does not hold:

| In `Info` | What it says |
|---|---|
| `Settings` | The time limits RegisterAI can set in its entry |
| `ApprovalWords` | Its own words for `--tool-approval` |
| `ExpandsVariables` | The spellings of a variable it replaces in a command |
| `KeepsStartPath` | It finds a bare command only on the PATH it was started with |
| `SwitchOn` | How a person switches an entry on |
| `WritesFile` | It has no command, so RegisterAI writes its file: in one step, also over an old entry |
| `Writing` | A sentence for `help`, on what RegisterAI writes beside the entry, and how |

**Use the supplied `HarnessRun` for every command.** Use `RunAsync` to read. Pass
`home: folder` to read with an isolated configuration folder. Use `WriteAsync` to change an
entry and pass a masked copy of the arguments for the log. Only writes contribute to `said`.
Both methods share the deadline. Use `run.Config` for the file and `run.Machine` for
folders, registry values and PATH. The tests supply their own machine.

Keep the harness stateless. If several methods share data, `run.Once` caches one object
per harness per run. Use the same type at every call site.

**Write every error and advice for a person** who sees it in the window of some program: say what
happened in your harness, name it, and name no option of RegisterAI and no key of the document. The
tests look for those in every result they get.

## 3. Teach the fake harness

The tests run against `tests/FakeHarness`, one program that plays every harness: a copy named
like the harness's program answers as that harness. Add `<Name>Model.cs` there, and one line in
the table `Models` of `HarnessModel.cs`. Let it say what you saw the real one say, mistakes
included, and nothing you did not see.

## 4. Test it

Add `tests/RegisterAI.Tests/<Name>HarnessTests.cs`, for all that is special about this harness.
These tests name every harness on purpose, so yours goes in there too:

- `EngineTests` has the list of published ids;
- `Golden/status.json` is a whole `status`, with a result for each harness;
- `EndToEndTests` and `RealHarnessTests` have calls that name no harness, and what each harness
  answers;
- `FailureTests` holds that no run fails in silence. Add a row for each failure of yours, with
  the exit code it has to give, and look at the rows that use `all`.

[Build and test](../CONTRIBUTING.md#build-and-test) says how to run them. Then try the real
program, with its folders in scratch. RegisterAI asks Windows for the profile and does not look at
`USERPROFILE`, so set the variable that moves the harness's own folder too. A test never touches a
person's own configuration; [Contributing](../CONTRIBUTING.md#rules-for-a-change) has the rules.

## 5. Write its page

Copy the page of the harness that is most like yours to `docs/harnesses/<name>.md`. Its first
line is `# ` and the name in `Info`, which a test looks for; the file may have a shorter name.
Keep [its headings in their order](harnesses/README.md#what-every-harness-page-holds). Write
"None" where there is nothing. Then add:

- a row and a column in [the list of harnesses](harnesses/README.md), and a row in the
  [README](../README.md#supported-harnesses);
- a line in the [index](README.md) and in the
  [form for a problem](../.github/ISSUE_TEMPLATE/problem.yml);
- an entry in the [changelog](../CHANGELOG.md), under `[Unreleased]`.

The quick start of the [README](../README.md) and [the page for installers](installers.md) show
output with a line for each harness, so yours goes there too. The other pages stay as they are.

## Done when

- `register`, `status` and `unregister` work with the real program, and the whole suite passes.
- Its page has no empty heading, and every fact in it has a version and a day.
- A call for all harnesses does the same as before for the other ones.
