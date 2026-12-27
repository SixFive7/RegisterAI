# How it works

RegisterAI runs the harness's own program, as you would in a terminal, and checks the result. This is one
`register`, from the command line to the answer:

1. **Understand the call.** The parser, `help` and `describe` use one table, so they cannot disagree. A call
   that is not understood ends here, with exit code 2.
2. **Find the program** of the harness: [the file you gave, the PATH, then the places its installers
   use](reference/rules.md#finding-a-harness).
3. **Read the entry** of that name, through the harness's own command or from its file.
4. **Decide.** [Whose it is](reference/rules.md#whose-entry-it-is), whether it names your command and whether
   that file exists give a state, and [the state gives the
   action](reference/rules.md#what-each-command-does-in-each-state).
5. **Write**, with the harness's own command where it has one.
6. **Read it back.** Only now does the change count.
7. **Set the approval and the time limits**, and read them back too.
8. **Answer** with [one JSON document](reference/output.md).

Steps 2 to 7 are done for one harness after the other. One that `--except-harness` leaves out is read last, so
that it takes no time from the others.

## Where it is in the code

| Part | In `src/RegisterAI` |
|---|---|
| The start, and standard output and error | `Program.cs`, `Cli.cs`, `Terminal.cs` |
| Commands, options and the parser | `CommandLine.cs` |
| Published words, codes and their meanings | `Vocabulary.cs`, `ApprovalWords.cs` |
| The order of work and the decision | `Engine.cs` |
| Whose entry it is | `Ownership.cs` |
| What was read: an entry, its settings, a state | `Entries.cs` |
| What a harness is, the list of them, the search, and one harness's part of a run | `Harnesses/Harness.cs`, `HarnessList.cs`, `Finder.cs`, `HarnessRun.cs` |
| All that is special about one harness | A folder of its own in `Harnesses/` |
| Starting a harness's program and talking to it | `HarnessProcess.cs`, `Runner.cs`, `Conversation.cs`, `OwnJob.cs` |
| Changing a file that a harness writes too | `SettingsFile.cs` |
| The answer, `describe` and `help` | `Report.cs`, `Json.cs`, `Describe.cs`, `HelpText.cs` |
| Keeping values out of the answer | `Redaction.cs` |
| Folders, registry, PATH and installed packages | `Machine.cs`, `StorePackages.cs`, `VersionResource.cs` |

General code never asks which harness it has, and a test keeps every harness's name out of it. What differs is
a member of the class `Harness`: see [Adding a harness](adding-a-harness.md).

## What to leave as it is

Six things look as if they could be simpler. Each is there because the simpler way failed.

**No batch file is ever started.** cmd.exe runs a `.cmd` or `.bat` file, and reads the arguments a second time.
Measured on 2026-12-21: `%OS%` became `Windows_NT`, `a^b` became `ab`, and `a"&echo injected>injected.txt&"b`
ran a command of its own. So the search passes a batch file over, and `--harness-exe` refuses one. For a harness
that has nothing else, RegisterAI finds the program that the batch file would start, and starts that.

**RegisterAI puts itself in a Windows job first.** Windows ends everything in that job when RegisterAI is gone.
Without it, a harness that was just being started when RegisterAI was ended stayed behind, stopped and unseen, in
25 of 25 tries on 2026-12-21. With it, the harness was gone within 2 ms in 25 of 25 tries on 2026-12-25. Before a
normal end RegisterAI takes the limit off, so what a harness left running lives on. When Windows refuses the job,
RegisterAI says so on standard error and goes on.

**A harness's output is read as bytes, and then checked to be UTF-8.** Read as strict text, the first wrong byte
would stop RegisterAI while the harness waits on a full pipe: 30 seconds when tried on 2026-12-21. Standard output
that is not UTF-8 fails the command. Standard error is shown, and never read for an answer.

**A write starts only while enough time is left.** A write that is cut off can leave the harness's lock behind: in 3
of 13 tries with one harness on 2026-12-15, and the next write then took 10 to 13 seconds. The slowest add or remove
seen on a PC in normal use took 2.4 seconds, so RegisterAI keeps 3 for each.

**One call writes to a harness at a time.** While it does, it holds an empty file `registerai-<id>.lock` open in the
folder for temporary files, which Windows deletes when RegisterAI is done or gone. Without it, one of two calls at the
same moment failed in each of 15 rounds on 2026-12-26. With it, all 180 calls went right, two and four at a time. Every
program that uses RegisterAI ships its own copy, so a later version has to keep the name and the folder of that file.

**A write counts only when it reads back.** An exit code is no proof. One harness exits with 0 when there is nothing to
remove, and an old version of it takes a setting it does not know without a word.
