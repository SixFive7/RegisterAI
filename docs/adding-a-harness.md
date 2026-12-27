# Adding a harness

In the program, one more harness is one folder with one class, and one line in a list. The engine, the
command line and the output stay as they are.

You do not have to write code to help. The facts of step 1, tried out well, are half of the work, and an
[issue](https://github.com/SixFive7/RegisterAI/issues/new?template=harness.yml) is the place for them. If
you want to write the code, open that issue first as well.

## Can it be supported?

A harness fits when all of these hold:

- it runs on Windows x64 and starts local MCP servers;
- an entry can belong to the user, and not only to one project;
- an entry can be read back exactly: the command, each argument and the name of each variable. A table made
  for people, with the arguments joined, is not enough;
- it has a command that adds and removes a server without a question and without a window. If it has none,
  it needs a file that RegisterAI can change safely: the harness has to be able to try a changed copy first.

## 1. Find out the facts

Work in scratch: point the harness's own configuration variable, `USERPROFILE`, `HOME` and the folders for
application data and temporary files at an empty folder. Write down the version and the day of each fact.

| Question | What it decides |
|---|---|
| What is its program called, and where do its installers put it? Is there another program of that name? | `Places`, `NotThisProgram`; `Launch` when it is a batch file |
| Which command adds a server for the user, and in which order do name, variables and command go? | `AddArguments` |
| What happens when the name exists already, and when there is nothing to remove? | `RewriteAsync`: whether a remove and an add lose something |
| Which command or file shows an entry? Does it show the values of variables? | `ReadAsync`. When the harness prints stars in place of a value, set `HasValue` of the entry to null, or every write with a variable fails |
| Which file holds the entries, and which variable moves it? | `ConfigFile`, `Info.Home` and the tests |
| Do quotes, `%`, `$`, a backslash at the end and an accented letter come back unchanged? | Whether it can be supported |
| Does it replace variables in a command, and in which spelling? | `Expand` |
| Does it ask before it runs a tool? What stops that for one server, and what wins over it? | `ReadSettingsAsync`, `ApplySettingsAsync` |
| Has it time limits for a start and for a tool, and what are they when none is set? | `Info.Settings` |
| Can an entry be switched off, and does the harness say so? | `ReadAsync`, and `Info.SwitchOn` |
| When does an open session see a change? | `Info.AfterChange` |
| What does a project's entry of the same name do? | Its page |
| How long does a write take, and what is left when it is cut off? | Whether [3 seconds](reference/rules.md#a-write-starts-only-while-there-is-time) are enough. If not, say so in the issue |

## 2. Write the class

Start from [the sample](../tests/RegisterAI.Tests/Support/SampleHarness.cs), a whole harness that the tests
run. Copy it to `src/RegisterAI/Harnesses/<Name>/<Name>Harness.cs`, give it the namespace
`RegisterAI.Harnesses.<Name>`, and add `new <Name>.<Name>Harness(),` to
[the list](../src/RegisterAI/Harnesses/HarnessList.cs). Nothing else in the program names your harness, and
a test holds that.

[`Harness`](../src/RegisterAI/Harnesses/Harness.cs) has four members that you have to write:

| Member | What it answers |
|---|---|
| `Info` | Its id, name and program, the variable and the folder of its configuration, the texts for `describe`, and what a person does after a change |
| `Places(machine)` | Where its installers put the program, in the order to look, after the PATH and `.local\bin` |
| `ConfigFile(machine)` | The file its entries are in, whether it exists or not |
| `ReadAsync(run)` | The entry; or that there is none; or why it could not be read; or, when the harness has to be asked and is not there, that it is not known |

The others have an answer already, the one of a harness that lacks the thing. Override one only when yours
has it:

| Member | Without it |
|---|---|
| `AddArguments`, `RemoveArguments` | `mcp add <name> --env KEY=VALUE -- <command> <args>` and `mcp remove <name>` |
| `AddAsync`, `RemoveAsync` | Those two commands are run. Yours returns what went wrong as a sentence, or null |
| `RewriteAsync` | An entry that has to change is removed and added again |
| `NotThisProgram` | Any file of the right name is taken |
| `Launch` | The file that was found is started, and a batch file is refused. Yours can name another program, arguments that go first, and variables |
| `Expand` | Variables in a command stay as they are |
| `ReadSettingsAsync` | The approval and the time limits are those that `ReadAsync` gave with the entry |
| `ApplySettingsAsync` | No approval or time limit is written, and an advice says so |
| `AfterUnregisterAsync` | Nothing is left outside the entry after `unregister` |

`Info` has more, such as `Settings` for the time limits it takes and `WritesFile` for a harness without a
command. Set what holds for yours.

- **Run every command through the `HarnessRun` you are given:** `RunAsync` to read and `WriteAsync` to
  change. It keeps the time, records each command for the answer and takes values out of it. Give
  `WriteAsync` a masked copy of the arguments to show.
- **Take folders, registry values and the PATH from `run.Machine`.** The tests give their own.
- **Keep nothing in the class itself**, because one object serves every call. `run.Once` keeps what one
  call reads in one step and needs in the next.
- **Write every error and advice for a person** who sees it in the window of some program. Say what happened
  and name the harness. Do not name an option of RegisterAI or a key of the document: the tests look for
  those.

## 3. Teach the fake harness

The tests run against `tests/FakeHarness`, one program that plays every harness: a copy that is named like
the harness's program answers as that harness. Add `<Name>Model.cs` there, and one line to `Models` in
`HarnessModel.cs`. Let it answer what you saw the real one answer, mistakes included, and nothing you did
not see.

## 4. Test it

Add `tests/RegisterAI.Tests/<Name>HarnessTests.cs` for all that is special about this harness. Some tests
name every harness on purpose, so yours goes in there too:

- `EngineTests` has the list of ids, and `Golden/status.json` a whole `status`;
- `EndToEndTests` and `RealHarnessTests` have calls for every harness;
- `FailureTests` holds that no run fails in silence: add a row for each failure of yours, with its exit code;
- `Support/RealHarnesses.cs` finds the real program and knows a person's own files, which a test looks at
  last to show that it left nothing there.

[Build and test](../CONTRIBUTING.md#build-and-test) says how to run them. Then try the real program, with
its folders in scratch. RegisterAI asks Windows for the profile and does not look at `USERPROFILE`, so set the
harness's own variable too.

## 5. Write its page

Copy the page of the harness that is most like yours to `docs/harnesses/<id>.md`. Its first line is `# ` and
the name in `Info`. Every page has these headings in this order. Write "None" where there is nothing.

1. **At a glance**: the id, the program and the files.
2. **Where RegisterAI looks for it**: every place, in order, and what is passed over.
3. **How an entry is written**: the commands, and what a project's own entry does.
4. **Tool approval**: where it is kept, what each option writes and what wins over it.
5. **Time limits**: what they are when you set none.
6. **What a person does next**: how a change becomes visible.
7. **When something fails**: what only this harness does then.
8. **By hand**: the same without RegisterAI.
9. **What RegisterAI relies on**: the facts, with the version and the day they were seen.
10. **Not covered**: what RegisterAI does not look at, or nobody has tried.

Then add a row and a column to [the list of harnesses](harnesses/README.md), a row to the
[README](../README.md#supported-harnesses), a line to the
[form for a problem](../.github/ISSUE_TEMPLATE/problem.yml) and an entry to the
[changelog](../CHANGELOG.md).

## Done when

- `register`, `status` and `unregister` work with the real program, and every test passes.
- Every fact on its page has a version and a day.
- A call for every harness does the same as before for the other ones.
