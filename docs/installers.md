# For installers

For a developer who ships a local MCP server and wants the installer, or the program itself,
to register it. RegisterAI is made for that: it asks nothing, reads no input, needs no
administrator rights and answers with one JSON document.

## The three calls

Run them as the person who will use the server, because an entry belongs to one Windows user.
When your installer runs under another account, let your program make the call at its first
start.

The examples write `registerai`. Your installer starts the copy you ship, by its full path, and
hides its console window (`CREATE_NO_WINDOW`), because it is a console program. Read its standard
output as UTF-8; in PowerShell, run `[Console]::OutputEncoding = [Text.UTF8Encoding]::new()` first.

**After installing or updating.** You can repeat it on every update and at every start. An
entry that names your program is kept, and one that names an older file of yours is replaced.
Pass `--replace` in an update that changes the server's arguments or variables: a kept entry has
the old ones, and only the advice `entry-differs` says so.

```powershell
registerai register --name demo --harness all --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

**When uninstalling.** Run it for each user who has the entry, and before you remove
`RegisterAI.exe`. It also works when your server's program is gone already.

```powershell
registerai unregister --name demo --harness all --owned-root 'C:\Apps\Demo'
```

**To show the person how things stand.** It only reads.

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

## What to pass

- **Full paths**, for the server's program and for `--owned-root`.
- **`--owned-root` on every call**, with your install folder. An entry that starts a program in
  it is yours; that is how the entry of an older version of your server is recognised.
- **The harnesses you mean.** `all` grows: a later version of RegisterAI can know a harness
  that yours does not. Show every harness in the answer, or name the ones you support.
- **`--tool-approval unset` on every `register`, when the harness should decide whether it
  asks.** Without it the harness runs your server's tools without asking. Tell the person what
  you chose.
- **`--take-over` only when the person has just asked** to replace an entry that is not yours.
- **A longer `--timeout`** when 30 seconds is not enough for the whole run.

## Read the answer

Read the document, and not only the exit code: one harness can fail while another is done.

```powershell
$answer = registerai register --name demo --harness all --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' |
    Out-String | ConvertFrom-Json

if ($answer.error) { "Problem: $($answer.error)" }

foreach ($result in $answer.results) {
    "$($result.harness): $($result.action)"
    foreach ($advice in $result.advice) { "  To do: $($advice.text)" }
    if ($result.after.state -eq 'ours-stale' -and $result.action -notin 'failed', 'harness-not-found') { "  Problem: there is no program at $($result.after.command)" }
    if ($result.error -and $result.action -ne 'harness-not-found') { "  Problem: $($result.error)" }
}
```

On a PC with two of the harnesses this can print:

```text
claude-code: added
  To do: Claude Code reads its MCP configuration when a session starts. Sessions already open do not see this change until they are restarted.
codex: added
  To do: Codex does not pick up this change in a thread that is already open. Start a new thread to use it.
deepseek-harness: harness-not-found
```

- [Exit codes](reference/output.md#exit-codes) says what each code means and what to do with it.
  Code 6 is the one to know: the entry is done, but its approval or a time limit is not as you
  asked.
- **Look at `after.state`.** `ours-stale` after a `register` means that there is no file at the
  path you gave; the exit code is 0 all the same. Copy your files before you register. With the
  action `failed` or `harness-not-found` it is your old entry, still there.
- When a change failed, show the person `manual` as well: the line that writes or removes the
  entry by hand. It is null for a harness that has no command for that.
- Accept keys, words and harnesses you do not know:
  [Compatibility](reference/output.md#compatibility).

## Ship it with your program

- **Choose one version** and check its hash against the release's `SHA256SUMS`. The program is
  not signed.
- **Add the licence, or a link to it.** The [licence](../LICENSE) asks that of everyone who
  passes a copy on. `registerai license` prints it.
- **`registerai describe`** gives the whole contract as JSON: commands, options, harnesses,
  words, exit codes and the schema of the document.
