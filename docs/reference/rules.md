# Rules

What RegisterAI does and does not do. The rules are the same for every harness; what
differs is on the harness's [own page](../harnesses/README.md).

- [Where an entry counts](#where-an-entry-counts)
- [Whose entry it is](#whose-entry-it-is)
- [What each command does in each state](#what-each-command-does-in-each-state)
- [A write counts when it reads back](#a-write-counts-when-it-reads-back)
- [A write starts only while there is time](#a-write-starts-only-while-there-is-time)
- [One call writes to a harness at a time](#one-call-writes-to-a-harness-at-a-time)
- [Tool approval](#tool-approval)
- [Finding a harness](#finding-a-harness)
- [What it changes, and what it never touches](#what-it-changes-and-what-it-never-touches)
- [When RegisterAI is ended](#when-registerai-is-ended)

## Where an entry counts

Every entry RegisterAI writes belongs to the Windows user and applies in every project. The one
exception is a project that has an entry of the same name, in its own files or in your
configuration for that project alone: a harness can use that one there in place of yours, or
merge the two. Each harness page says when. RegisterAI does not show or write such an entry.

## Whose entry it is

An entry is yours when

- it names your command, the one after `--`, or
- it starts a program under one of your `--owned-root` folders.

Every other entry is somebody else's, and RegisterAI changes it only when you pass
`register --take-over`.

- **The same command** means the same text, case aside, or the same full path spelled
  another way: with forward slashes, a doubled separator, `.` or `..`, or an 8.3 short
  name. A link that leads to the same file does not count, because it can lead elsewhere
  tomorrow.
- **Which file a command starts** follows the harness's own rules. RegisterAI replaces
  variables in a command only where the harness does, and looks a bare file name up on the
  PATH that a newly started program gets.
- **Ours or stale.** Your entry is `ours` when its file exists and it names your command, if
  you gave one. Otherwise it is `ours-stale`. Arguments and variables do not count: `register`
  keeps a matching entry with whatever a person added to it. When they are not those of the
  call, the advice `entry-differs` says so. A variable's value is compared where the harness
  shows it, and else its name alone.

## What each command does in each state

| State | `register` | with `--replace` | with `--take-over` | `unregister` |
|---|---|---|---|---|
| `absent` | `added` | `added` | `added` | `none` |
| `ours` | `none` | `replaced` | `none` | `removed` |
| `ours-stale`, names your command | `none` | `replaced` | `none` | `removed` |
| `ours-stale`, names something else | `replaced` | `replaced` | `replaced` | `removed` |
| `foreign` | `refused-foreign` | `refused-foreign` | `replaced` | `refused-foreign` |
| `unreadable` | `refused-unreadable` | `refused-unreadable` | `refused-unreadable` | `refused-unreadable` |
| `unknown` | `harness-not-found` | `harness-not-found` | `harness-not-found` | `harness-not-found` |

A write whose harness is not found is always `harness-not-found`. An entry that is kept becomes
`updated` when its approval or a time limit was written. Where a harness has a rule of its own,
such as the length of a name, it is `failed`. A harness left out with `--except-harness` is
`excepted` in every state. A dry run decides the same and writes nothing.

## A write counts when it reads back

After every write RegisterAI reads the entry again. The write counts when the harness's command
succeeded and the entry reads back as it should. After `register` it has the command, the
arguments and the variables you asked for, with their values where the harness shows them. After
`unregister` your entry is gone. One that somebody made in another place of the harness can show
then, as `foreign`. A change that does not count is `failed`, with exit code 1, whatever the
harness said.

There is one exception. When a harness stops while it changes your own entry in place, before it
says whether it did, the write counts if the entry is as you asked and was not so before.

An approval or a time limit is read back as well. When one of them is not as asked, the entry
stays and the exit code is 6. Three things are no failure, and an advice names them: a rule that a
person or an organisation chose and that wins; a time limit that RegisterAI does not set in a harness,
in a call for every harness; and `--tool-approval unset` in a harness that does not ask.

## A write starts only while there is time

`--timeout` is the time for the whole run. A write that is cut off half way can leave a lock
file of the harness behind, which makes the next change wait. So RegisterAI starts one only
while 3 seconds are left, or half of `--timeout` when that is less. Before an entry is removed
and added again, twice that has to be left: with a `--timeout` of 6 or less that is never so.
[Waiting for another call](#one-call-writes-to-a-harness-at-a-time) takes from the same time.

When too little is left, that write is not started, and `error` says how much was needed. What
was written before it stays. Pass a longer `--timeout` then. A read starts while anything is
left, and what follows a remove starts with whatever is left, because stopping there would lose
the entry. A time limit alone, in a line RegisterAI writes itself, is written with whatever is
left too: that file is replaced in one step.

## One call writes to a harness at a time

Two programs can call RegisterAI at the same moment, for example when Windows starts. A harness
that reads its file, changes it and writes it back whole would then undo what the other call just
wrote. So a `register` or `unregister` that comes to a harness where another call is at work waits
until that call is done there. `status` and `--dry-run` do not wait, and no call waits for a harness
it leaves out.

A call waits no more once a third of its `--timeout` is over, which is 10 seconds by default. It then
goes on all the same, so that a harness that hangs in one call does not stop the others. When many
programs call at once on a slow PC, a change can then be `failed`: run it again.

The calls see each other when they have the same folder for temporary files, as all programs of one
user normally do.

## Tool approval

`register` approves the tools of your server, so the harness runs them without asking:
whoever registers a server has chosen to use it.

| `--tool-approval` | Nothing is set | The tools are approved | The person's own setting asks | The person's own setting refuses |
|---|---|---|---|---|
| left out | approves | stays | stays | stays |
| `approve` | approves | stays | approves, unless that setting covers other servers too; the advice then says so | stays, and the advice says so |
| `unset` | nothing is written | taken away | stays | stays |

- **A choice somebody made stays.** Only `approve`, or a harness's own word, writes
  over a setting that asks.
- **`unset` has to be passed every time.** An entry without an approval looks like one that
  never had it, so the next `register` without the option approves it.
- **Every harness takes the option**, so one call can be for all of them. For a harness that
  does not ask there is nothing to write. `unset` cannot make it ask, and the advice says so.
- **`unregister` takes the approval out** that `register` wrote, unless another entry there
  needs the same rule.

Where the approval is kept, and what can win over it, is on the page of each harness under
"Tool approval".

## Finding a harness

RegisterAI starts the harness's own program. It takes the first it finds, in this order:

1. the file `--harness-exe` names;
2. the program in a folder on the PATH;
3. the program in `%USERPROFILE%\.local\bin`;
4. the places where the harness's own installers put it, which its page lists.

`registerai describe` lists every place. When a harness is not found, `error` names every
place looked at and every file passed over, with the reason.

## What it changes, and what it never touches

RegisterAI changes these, and nothing else:

- **The entry of the name you gave**, through the harness's own command. Where a harness has
  no such command, RegisterAI writes one line in its configuration file itself.
- **The approval and the time limits of your own entry**, through the harness's own
  interface. Where a harness has none for the approval, RegisterAI adds or takes out the rules
  for this server alone in its settings file itself. Where it has no command for entries, the
  time limits are in the line RegisterAI writes.

The row "Files RegisterAI writes itself" in the
[comparison](../harnesses/README.md#side-by-side) says for which harness that is.

It reads the harness's own configuration, and for a harness whose approval other settings can
overrule also those: an organisation's on this PC, and those of the projects the harness lists.

It never

- writes a project's files;
- changes an entry that is not yours, unless you pass `--take-over`;
- writes in the registry. It reads the PATH there, and what a harness's page names;
- asks a question, reads its input or opens a window;
- makes a network call of its own;
- needs administrator rights;
- keeps files or settings of its own.

A harness that RegisterAI starts may write files of its own or go online, as it would if you
started it yourself.

## When RegisterAI is ended

A harness that is still running when `--timeout` is over is ended. When RegisterAI itself is
ended from outside, the harness it started ends too, and so does everything that harness
started, unless it was started to live outside that. After a normal end, what a harness left
running stays.
