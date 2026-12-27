# Adding a harness

Open an [issue](https://github.com/SixFive7/RegisterAI/issues/new?template=harness.yml) first. You can
help with just the checks in step 1. Adding support to the program takes one folder and one line in a
list. The engine, command line and output stay the same.

## Can it be supported?

The harness must run on Windows x64 and start local MCP servers for a user across projects.
RegisterAI needs to read back the exact command, each argument separately and each variable name.
The harness must either add and remove entries without prompting or opening a window, or be able to
check an edited copy of its file before RegisterAI replaces the original.

## 1. Find out the facts

Point the harness's configuration variable, `USERPROFILE`, `HOME`, application data and temporary files
at empty scratch folders. Record the version and date for each answer.

- **Find it.** What is the program called? Where do installers put it? How can you tell it from another
  program of the same name?
- **Add and remove a user entry.** Where do the name, variables and command go? Try adding an existing name
  and removing a missing one. What do you lose if you remove an entry and add it again? What if a project
  uses the same server name?
- **Read it back.** Which file holds the entries and which variable moves it? Which command or file shows
  them? Are variable values visible? Try quotes, `%`, `$`, a trailing backslash and an accented letter.
  Does each come back unchanged? Which variables does the harness expand in a command, and how?
- **Use it.** Can you tell if an entry is off? When does an open session see a change? Which tools need
  approval? How do you approve one server's tools, and what can override that choice?
- **Time it.** What limits apply at startup and on each tool call? Can you change them? How long does
  a write take and what happens if it stops halfway? Mention it in the issue if
  [3 seconds](reference/rules.md#a-write-starts-only-while-there-is-time) is too short.

## 2. Write the class

Copy [the working sample](../tests/RegisterAI.Tests/Support/SampleHarness.cs) to
`src/RegisterAI/Harnesses/<Name>/<Name>Harness.cs`. Use the namespace `RegisterAI.Harnesses.<Name>`.
Add `new <Name>.<Name>Harness(),` to [the list](../src/RegisterAI/Harnesses/HarnessList.cs).
A test checks that no other product code names the harness.

Every [`Harness`](../src/RegisterAI/Harnesses/Harness.cs) needs four members.

| Member | What to provide |
|---|---|
| `Info` | Id, name, executable, configuration variable and folder (`Home`), text for `describe` and instructions for users (`AfterChange`, `SwitchOn`). List supported limits in `Settings`. Set `ReadsFile` and `WritesFile` for direct reads and edits respectively. |
| `Places(machine)` | Install locations in search order. RegisterAI checks the PATH and `.local\bin` first. |
| `ConfigFile(machine)` | The path to the configuration file, even if it does not exist yet. |
| `ReadAsync(run)` | Return the entry with its switch state, `Reading.Nothing` for no entry, `Reading.Unknown` if a required program is missing, or a reason if you cannot read it. Leave `HasValue` null if the harness masks values. |

Override a default only if your harness needs something different.

| Member | Default |
|---|---|
| `NotThisProgram`, `Launch` | Accept a matching file name and run the file directly. Batch files are refused. Override `Launch` to supply the actual executable, leading arguments and variables. |
| `AddArguments`, `RemoveArguments` | `mcp add <name> --env KEY=VALUE -- <command> <args>` and `mcp remove <name>` |
| `AddAsync`, `RemoveAsync` | Run those commands. Return null on success or a sentence explaining the failure. |
| `RewriteAsync` | Remove and add again. With `WritesFile`, `AddAsync` alone handles replacements. |
| `Expand` | Leave variables in the command unchanged. |
| `ReadSettingsAsync` | Use the approval and limits from `ReadAsync`. |
| `ApplySettingsAsync` | Write no settings. With `--tool-approval`, give advice. With `approve`, also report an error. |
| `AfterUnregisterAsync` | Do nothing. Override if the harness stores settings outside the entry. |

- **Run commands through `HarnessRun`.** Use `RunAsync` to read and `WriteAsync` to make changes.
  It tracks the time and records commands for the report. Give `WriteAsync` a second copy of the
  arguments with variable values masked for display.
- **Write nothing in a dry run.** `ApplySettingsAsync` and `AfterUnregisterAsync` are called then too, so look at
  `run.Request.DryRun`.
- **Take folders, registry values and the PATH from `run.Machine`.** The tests give their own.
- **Keep data for one call in `run.Once`.** All calls share the same harness object.
- **Write errors and advice for the person using the server.** Name the harness and say what happened.
  Leave out RegisterAI options and JSON keys. Tests check for them.

## 3. Teach the fake harness

The tests run `tests/FakeHarness` under the name of the program it plays. Add `<Name>Model.cs` and a line
to `Models` in `HarnessModel.cs`. Match what you saw the real program do, including its mistakes.

## 4. Test it

Add `tests/RegisterAI.Tests/<Name>HarnessTests.cs` for all that is special about this harness. Some tests
name every harness on purpose, so yours goes in there too:

- `EngineTests` has the list of ids, and `Golden/status.json` a whole `status`;
- `EndToEndTests` and `RealHarnessTests` have calls for every harness;
- `FailureTests` holds that no run fails in silence: add a row for each failure of yours, with its exit code;
- `Support/RealHarnesses.cs` finds the real program and knows a person's own files, which a test looks at
  last to show that it left nothing there.

[Build and test](../CONTRIBUTING.md#build-and-test) explains how to run them. For a manual trial, use
the scratch folders from step 1 and pass `--harness <id>`. A default call needs every harness's own
variable set to scratch. RegisterAI gets the profile from Windows even if you set `USERPROFILE`.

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
