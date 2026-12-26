# For installers

For a developer who ships a local MCP server and wants the installer, or the program itself,
to register it. RegisterAI is made for that: it asks nothing, reads no input, needs no
administrator rights and answers with one JSON document.

**Your code never has to know a harness.** None of the three calls below names one: RegisterAI
registers your server in every harness it finds on the PC and says what became of each, with a name
and a text to show.
When a later version knows one more, ship that version, and nothing else changes for you.

## The three calls

Run them as the person who will use the server, because an entry belongs to one Windows user.
When your installer runs under another account, leave the call to your program, which makes it at
every start.

The examples write `registerai`. Your installer starts the copy you ship, by its full path, and
hides its console window (`CREATE_NO_WINDOW`), because it is a console program. Read its standard
output as UTF-8; in PowerShell, run `[Console]::OutputEncoding = [Text.UTF8Encoding]::new()` first.

**After installing, after updating and at every start of your program.** RegisterAI does nothing by
itself in the background, so a harness that a person installs later gets your server at your next
call. An entry that names your program is kept, and one that names an older file of yours is
replaced. Pass `--replace` in an update that changes the server's arguments or variables: a kept
entry has the old ones, and only the advice `entry-differs` says so. When your program makes the
call itself, pass it at the first start of the version that changed them, and not at every start.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

At a start, make the call in the background, and let your program go on without waiting for it.
Measured on one PC on 2026-12-26, a call for three harnesses took 2.5 seconds when it had to write and
0.6 when nothing had to change; it can take as long as `--timeout`. Another program may make its call
at the same moment: [the calls take turns](reference/rules.md#one-call-writes-to-a-harness-at-a-time).

**When uninstalling.** Run it for each user who has the entry, and before you remove
`RegisterAI.exe`. It also works when your server's program is gone already.

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo'
```

**To show the person how things stand.** It only reads.

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

## What to pass

- **Full paths**, for the server's program and for `--owned-root`.
- **`--owned-root` on every call**, with your install folder. An entry that starts a program in
  it is yours; that is how the entry of an older version of your server is recognised.
- **`--tool-approval unset` on every `register`, when the harness should decide whether it
  asks.** Without it the harness runs your server's tools without asking. Tell the person what
  you chose.
- **`--take-over` only when the person has just asked** to replace an entry that is not yours.
- **A longer `--timeout`** when 30 seconds is not enough for the whole run.
- **No `--harness`.** It is there for a person who wants the server in one harness and not in
  another. A list of harnesses in your code would be old with the next one. When your program has a
  switch for each harness, [pass what is off](#let-the-person-choose-per-harness).
- **No time limits.** Let your server start within 30 seconds and answer every call within 60: those
  are the shortest limits the harnesses have by themselves. Split slow work into a call that starts it
  and one that fetches the result. For a server that cannot do that there is `--tool-timeout`.

## Read the answer

Read the document, and not only the exit code: one harness can fail while another is done.

```powershell
$answer = registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' |
    Out-String | ConvertFrom-Json

if (-not $answer) { 'Problem: RegisterAI gave no answer' }
if ($answer.error) { "Problem: $($answer.error)" }
if ($answer.exitCode -eq 5) { 'Problem: RegisterAI found none of the programs it knows on this PC' }

foreach ($result in $answer.results) {
    "$($result.harnessName): $($result.action)"
    foreach ($advice in $result.advice) {
        if (-not "$($result.error)".Contains($advice.text)) { "  Note: $($advice.text)" }
    }
    if ($result.after.state -eq 'ours-stale' -and $result.action -notin 'failed', 'harness-not-found', 'excepted') { "  Problem: there is no program at $($result.after.command)" }
    if ($result.error -and $result.action -ne 'harness-not-found') { "  Problem: $($result.error)" }
    if ($result.action -eq 'failed' -and $result.manual) { "  By hand: $($result.manual)" }
}
```

On a PC with two of the harnesses this can print:

```text
Claude Code: added
  Note: Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.
Codex: added
  Note: Codex does not pick up this change in a thread that is already open. Start a new thread to use it.
DeepSeek Harness: harness-not-found
```

- **Show every result by its `harnessName`**, also one you have never heard of: its `error` when it
  has one, and each `advice`, as they are. They can name RegisterAI, so tell the person that your
  program uses it. With `harness-not-found` RegisterAI did not find that harness on this PC, which
  is no problem as long as it found another. When it found none, the exit code is 5.
- **At a silent start, show nothing** when the exit code is 0 or 5, every action is `none`,
  `excepted` or `harness-not-found`, and no entry with the action `none` is `ours-stale`. Show any
  other problem once and not at every start: somebody else's entry, for example, gives exit code 3
  each time.
- [Exit codes](reference/output.md#exit-codes) says what each code means and what to do with it.
  Code 6 is the one to know: the entry is done, but its approval or a time limit is not as you
  asked.
- **Look at `after.state`.** `ours-stale` after a `register` means that there is no file at the
  path you gave; the exit code is 0 all the same. Copy your files before you register. With the
  action `failed`, `excepted` or `harness-not-found` it is your old entry, still there.
- When a change failed, show the person `manual` as well: the line that writes or removes the
  entry by hand. It is null for a harness that has no command for that.
- Accept keys and words you do not know: [Compatibility](reference/output.md#compatibility).

## Let the person say no

Give your program a setting that stops the calls and runs `unregister`. A call at every start puts
an entry back that the person took out by hand. That one setting is enough: a person can also switch
your entry off in a harness that has a switch for it. It then stays off, and `enabled` in the answer
is false.

## Let the person choose per harness

You do not need this. When you want a switch for each harness in your window, RegisterAI gives you
the list, and your code still knows no harness:

- **Draw the switches from the answer** of your call at the start: one for each result, with its
  `harnessName`. Where `harnessPath` is null, that harness was not found on this PC.
- **Keep only what is off**, as the `harness` id of its result. Everything else is on, also a harness
  that the person installs later and one that a later version of RegisterAI adds.
- **Pass what is off** with every `register`, also that of your installer, one `--except-harness` for
  each:

  ```powershell
  registerai register --name demo --owned-root 'C:\Apps\Demo' --except-harness codex -- 'C:\Apps\Demo\demo-mcp.exe'
  ```

- **Then take out what is still there.** `register` never removes an entry. The result of a harness you
  left out has the action `excepted`, and its `after.state` is `ours` or `ours-stale` while your entry
  is there, or `unreadable` when RegisterAI could not look. Run this for each of those. It takes the
  entry out, or its `error` says why not:

  ```powershell
  registerai unregister --name demo --owned-root 'C:\Apps\Demo' --harness codex
  ```

Do the last two when the person uses a switch and at every start, and let one call end before you make
the next. A removal that failed is then made again at the next start, and a harness that is switched on
again gets its entry from the same `register`. An id that RegisterAI does not know is a usage error,
and then no harness is registered. So pass a kept id only when `registerai describe` lists it under
`harnesses`: a person can go back to an older version of your program.

## Ship it with your program

- **Take the newest version for each release of yours.** That is how your server reaches a harness
  that RegisterAI did not know before.
- **Check its hash** against the release's `SHA256SUMS`. The program is not signed.
- **Add the licence, or a link to it.** The [licence](../LICENSE) asks that of everyone who
  passes a copy on. `registerai license` prints it.
- **`registerai describe`** gives the whole contract as JSON: commands, options, harnesses,
  words, exit codes and the schema of the document.
