# How it works

RegisterAI runs the harness's own program, as you would in a terminal, and checks the result.
This is one `register`, from the command line to the answer:

1. **Understand the call.** One table feeds the parser, `help` and `describe`, so the three
   cannot disagree. A call that is not understood ends here, with exit code 2.
2. **Find the program** of each harness: the file you gave, the PATH, then the
   places its installers use. [Finding a harness](reference/rules.md#finding-a-harness)
3. **Read the entry** of that name, through the harness's own command or from its file.
4. **Decide.** Is it yours, does it name your command, does the file exist? That gives one
   state, and [the state table](reference/rules.md#what-each-command-does-in-each-state) gives
   the action. A kept entry that is not as you asked gets the advice `entry-differs`. A dry run
   writes nothing from here on, and says what it expects.
5. **Write**, with the harness's own command where it has one.
6. **Read it back.** Only now does the change count.
7. **Approval and time limits.** Read what the entry has, write what differs, read it back.
8. **Answer** with one JSON document. [Output](reference/output.md)

Steps 2 to 7 are done for every harness RegisterAI knows, one after the other, and the answer holds
a result for each. One that `--except-harness` leaves out is read and not written. It is read last, so
that it takes no time from the others, and its result stands in its usual place.

## Where it is in the code

| Part | In `src/RegisterAI` |
|---|---|
| The start, and standard output and error | `Program.cs`, `Cli.cs`, `Terminal.cs` |
| Commands, options and the parser | `CommandLine.cs` |
| Published words, codes and their meanings | `Vocabulary.cs` |
| The order of work and the decision | `Engine.cs` |
| Whose entry it is | `Ownership.cs` |
| What a harness is, the list of them, the search, and one harness's part of a run | `Harnesses/Harness.cs`, `HarnessList.cs`, `Finder.cs`, `HarnessRun.cs` |
| All that is special about one harness | A folder of its own in `Harnesses/` |
| Starting a harness's program and talking to it | `Runner.cs`, `Conversation.cs`, `HarnessProcess.cs`, `OwnJob.cs` |
| Reading an entry from JSON | `Entries.cs` |
| Changing a file that a harness writes too | `SettingsFile.cs` |
| Keeping values out of the answer | `Redaction.cs` |
| The answer, `describe` and `help` | `Report.cs`, `Describe.cs`, `HelpText.cs` |
| Folders, registry and PATH | `Machine.cs` |

General code never asks which harness it holds, and a test keeps every harness's name out of
it. What differs is a member of the class `Harness`, which
[Adding a harness](adding-a-harness.md) explains.

## What to leave as it is

Six things look as if they could be simpler. Each is there because the simpler way failed.

**No batch file is ever started.** A `.cmd` or `.bat` file is run by cmd.exe, which reads the
arguments a second time. Measured on 2026-12-21: `%OS%` became `Windows_NT`, `a^b` became `ab`,
and `a"&echo injected>injected.txt&"b` ran a command of its own. A server in `C:\Apps\R&D`
would not arrive as asked. So the search passes a batch file over, and `--harness-exe` refuses
one. For a harness that has nothing else, RegisterAI finds the program that the batch file would
start by the folder it is in, and starts that.

**RegisterAI puts itself in a Windows job first.** Windows ends everything in that job when
RegisterAI is gone, whatever ended it. Otherwise a harness that is just being started when
RegisterAI is ended stays behind for good, stopped and unseen: 25 of 25 tries on 2026-12-21.
With the job it was gone in 25 of 25 tries on 2026-12-25, at most 2 ms later. Before a normal
end RegisterAI takes that limit off, so what a harness left running lives on. When Windows
refuses the job, RegisterAI says so on standard error and goes on.

**A harness's output is read as bytes, and then checked to be UTF-8.** Read as strict UTF-8 text,
the first other byte would stop RegisterAI while the harness waits on a full pipe: 30 seconds when
tried on 2026-12-21. So both streams are read to their end. Standard output that is not UTF-8 fails
that command, because what it says cannot be trusted. Standard error is shown, and never read for
an answer.

**A write starts only while enough time is left.** A write that `--timeout` cuts off can leave
the harness's lock behind: 3 of 13 tries with one harness on 2026-12-15, and the next write
then took 10 to 13 seconds. Three seconds is more than any add or remove took on a PC in
normal use, where the slowest seen took 2.4 seconds.

**One call writes to a harness at a time.** While it does, it holds an empty file
`registerai-<id>.lock` open in the folder for temporary files. Windows deletes that file when the
harness's turn is over or RegisterAI is gone, whatever ended it. Without it, of two calls at the same
moment one failed with one of the three harnesses in each of 15 rounds on 2026-12-26. With it all 180
calls went right, two and four at a time. Every program that uses RegisterAI ships its own copy, so a
later version has to keep the name and the folder of that file.

**A write counts only when it reads back.** An exit code is no proof. One harness exits with 0
when there is nothing to remove, and an old version of it takes a setting it does not know
without a word.
