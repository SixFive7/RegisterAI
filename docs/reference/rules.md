# Rules

These rules hold for every harness. What differs is on the harness's
[own page](../harnesses/README.md).

## Where an entry counts

RegisterAI writes an entry for the current Windows user, and it applies in every project. A
project can have an entry of the same name in its own files. The harness then uses that one
there, or merges the two, as its page says. RegisterAI neither shows nor changes a project's entry.

## Whose entry it is

An entry is yours when its program

- is the one you give after `--`, or
- is in a folder you give with `--owned-root`, or below it.

Every other entry is `foreign`, and so is every entry with a URL. RegisterAI changes one only when
you pass `register --take-over`.

**Only the program counts, not its arguments.** When two servers run in the same `node.exe` or
`python.exe` and have the same name, RegisterAI cannot tell them apart. So give a server a name of
its own, and never pass the folder of a shared program as `--owned-root`.

- Case does not matter, and neither does the spelling of a full path: with forward slashes, with
  `.` or `..`, or with a short 8.3 name. A link to the same file does not count, because it can
  lead elsewhere tomorrow.
- RegisterAI replaces a variable in a command where the harness does, to see whether the program is in
  your folder and whether it exists. As the program you give after `--` such a command counts only when
  both are spelled the same.
- It looks for a bare file name on the PATH that a newly started program gets.

Your entry is `ours` when its program exists and is the one you gave, if you gave one. Otherwise it
is `ours-stale`. Neither says that the server works: RegisterAI does not start it.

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

- An entry that is kept becomes `updated` when its approval or a time limit was written.
- A write is `harness-not-found` when the harness's program is not there, and `failed` when the
  harness refuses it, because of the length of the name for example.
- A harness you leave out with `--except-harness` is `excepted` in every state.
- A dry run gives the same answers and writes nothing. It cannot foresee what goes wrong only in a
  real write, such as a file that another program holds.

## A write counts when it reads back

After every write RegisterAI reads the entry again. A `register` counts when the harness's command
succeeded and the entry has the command, the arguments and the variables you asked for. Their
values are compared as well where the harness shows them. An `unregister` counts when your entry is
gone, also when the harness was stopped or failed after it took the entry out. Anything else is
`failed`, whatever the harness said.

There is one exception: when a harness stops while it changes your entry in place, before it says
whether it did, the write counts if the entry is now as you asked and was not before.

An approval or a time limit is read back too. When it is not as you asked, the entry stays and the
[exit code](output.md#exit-codes) is 6.

**An entry that already starts your program is kept as it is**, with the arguments and variables
that a person may have added to it. When they are not those of your call, the advice `entry-differs`
says so. `--replace` writes exactly what the call has, so give it every argument and variable.

## A write starts only while there is time

`--timeout` is the time for the whole run. A write that is cut off half way can leave a lock file of
the harness behind, which makes its next change wait. So RegisterAI starts a write only while there
are 3 seconds left, or 6 when it has to remove an entry and add it again. With a short `--timeout`,
half of it is enough.

When too little is left, that write is not started, and `error` says how much it needed. What was
written before it stays. Reading goes on while there is any time at all, and so does an add that
follows a remove, because stopping there would lose the entry.

## One call writes to a harness at a time

Two programs can call RegisterAI at the same moment, for example when Windows starts. One harness
could then undo what the other call just wrote, because it writes its whole file back. So a
`register` or `unregister` waits for a harness while another call is at work there. `status` and
`--dry-run` do not wait.

The wait ends when a third of the `--timeout` is over, which is 10 seconds by default. The call then
goes on, so that one harness that hangs does not stop every other program. If its change is
`failed`, run it again. The call that was slow can still undo a change that succeeded meanwhile, which
`status` shows.

Calls see each other when they use the same folder for temporary files, as all programs of one user
normally do.

## Tool approval

A harness can ask a person before it runs a tool of a server. `register` approves the tools of your
server, because whoever registers a server has chosen to use it.

| `--tool-approval` | Nothing is set | The tools are approved | A setting asks | A setting refuses |
|---|---|---|---|---|
| left out | approves | stays | stays | stays |
| `approve` | approves | stays | approves, unless the setting covers other servers too | stays |
| `unset` | stays unset | takes it away | stays | stays |

- **Pass `unset` every time.** An entry without an approval looks like a new one, so the next
  `register` without the option approves it.
- **`unset` cannot make a harness ask.** What a harness does when nothing is set is its own choice,
  and one of them has no setting for it.
- **A rule of a project or an organisation can win** over the approval. An advice then names it.
- **`unregister` takes the approval away too**, unless another entry needs the same rule.

The page of each harness says where the approval is kept, under "Tool approval", and
[Security](../../SECURITY.md#what-to-know-about-the-approval) says what it can also cover.

## Finding a harness

RegisterAI starts the harness's own program. It takes the first it finds:

1. the file you give with `--harness-exe`, and then no other;
2. the program on the PATH;
3. the program in `%USERPROFILE%\.local\bin`;
4. the places where the harness's installers put it, which its page lists.

When it finds none, `error` names every place it looked and every file it passed over, with the
reason.

## What it changes, and what it never touches

RegisterAI changes the entry of the name you gave, its approval and its time limits, and nothing
else. It has the harness make the change where the harness has a command for it, and else edits that
one rule or line in the harness's file. The [comparison](../harnesses/README.md#side-by-side) names
those files.

It reads the harness's configuration, and where they can overrule an approval also the settings of
your organisation and your projects.

It never

- changes an entry that is not yours, unless you pass `--take-over`;
- writes a project's files;
- writes in the registry, or changes the PATH;
- asks a question, reads its input or opens a window;
- goes online;
- needs administrator rights;
- keeps files or settings of its own.

A harness that RegisterAI starts can write its own files or go online, as when you start it yourself.

## When RegisterAI is ended

A harness that still runs when the `--timeout` is over is ended. When RegisterAI itself is ended from
outside, the harness it started ends too, with everything that harness started, unless that was
started to live on. After a normal end, what a harness left running stays.
