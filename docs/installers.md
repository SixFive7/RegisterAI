# For installers

For a developer who ships a local MCP server and wants the installer, or the program itself, to register it.
RegisterAI asks nothing, reads no input, needs no administrator rights and answers with one JSON document.

**Your code never has to know a harness.** None of the three calls below names one. RegisterAI registers your server in
every harness it finds, and says what became of each, with a name and a text to show. When a later version knows one
more, ship that version, and nothing else changes for you.

## The three calls

Run them as the person who will use the server, because an entry belongs to one Windows user. When your installer runs
under another account, leave the call to your program.

**After installing, after updating and at every start of your program.** An entry that is right is left as it is, and a
harness that was installed since then gets one.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

**When uninstalling**, for each user, before you remove `RegisterAI.exe`. Your server's program may be gone already.

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo'
```

**To show how things stand.** It only reads.

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

- **Start the copy you ship by its full path**, and hide its console window (`CREATE_NO_WINDOW`). Read its standard output
  as UTF-8.
- **At a start, call it in the background** and let your program go on. On one PC a call for three harnesses
  took 2.5 seconds when it had to write, and about 1 second when nothing had to change. It can take as long as its
  `--timeout`. Other programs may call at the same moment: [the calls take
  turns](reference/rules.md#one-call-writes-to-a-harness-at-a-time).

## What to pass

- **Full paths**, for the server's program and for `--owned-root`.
- **`--owned-root` on every call**, with your install folder. That is how the entry of an older version of your server is
  recognised as yours. After a move, name the old folder as well. When a shared program such as `node.exe` runs your
  server, [read this first](guide.md#register-a-server).
- **`--replace` once, in an update that changes the arguments or the variables.** Without it a kept entry has the old
  ones, and only the advice `entry-differs` says so. Do not pass it at every start: it undoes what a person added.
- **`--tool-approval unset` on every `register`, when the harness should decide whether it asks.** Without it, the
  harness runs your server's tools without asking. Tell the person what you chose, and
  [what an approval covers](../SECURITY.md#what-to-know-about-the-approval).
- **`--take-over` only when the person has just asked** to replace an entry that is not yours. It is for each one that
  the call meets. When the person said yes to one, make a call of its own for it, with `--harness <id>`.
- **No `--harness`.** A list of harnesses in your code is out of date with the next one. For a switch per harness,
  [see below](#let-the-person-choose-per-harness).
- **No time limits.** Let your server start within 30 seconds and answer every call within 60, which are the shortest
  limits the harnesses have by themselves. Split slow work into a call that starts it and one that fetches the result.
  For a server that cannot do that there is [`--tool-timeout`](guide.md#advanced-more-time-for-the-server).

## Read the answer

Read the document, and not only the exit code: one harness can fail while another is done.

```powershell
[Console]::OutputEncoding = [Text.UTF8Encoding]::new()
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
    if ($result.action -eq 'failed' -and $result.after.state -eq 'absent' -and $result.manual) { "  By hand: $($result.manual)" }
}
```

- **Show every result by its `harnessName`**, also one you have never heard of, with its `error` and its `advice` as they
  are. They can name RegisterAI, so tell the person that your program uses it. `harness-not-found` is no problem as long
  as another harness was found.
- **At a silent start, show a problem once** and not at every start. Look for it also when the exit code is 0 and the
  action is `none`: the state `ours-stale` means that there is no file at the path you gave, and the advice
  `entry-differs` that the entry kept its old arguments or variables.
- **After `failed`, look at `after`** or run `status` before you try again. The old entry can be gone. Show `manual` only
  where the state is `absent`: a new entry over an old one loses what the person set there, such as the switch that kept
  it off.
- **Exit code 6 is no failed registration.** The entry is done, but its approval or a time limit is not as you asked.
  [Exit codes](reference/output.md#exit-codes) has them all.
- **Accept keys and words you do not know**: [Compatibility](reference/output.md#compatibility).

## Let the person say no

Give your program a setting that stops the calls and runs `unregister`. Without it, the call at every start puts back an
entry that the person took out by hand. An entry that the person switched off in the harness stays off, and `enabled` is
then false.

## Let the person choose per harness

You do not need this. If you want a switch for each harness in your window, your code still knows no harness:

1. **Draw the switches from `results`**, one for each, with its `harnessName`. Where `harnessPath` is null, that harness
   was not found on this PC.
2. **Keep only what is off**, as the `harness` id of its result. Everything else is on, also a harness that comes later.
3. **Pass what is off** with every `register`, one `--except-harness` for each:

   ```powershell
   registerai register --name demo --owned-root 'C:\Apps\Demo' --except-harness codex -- 'C:\Apps\Demo\demo-mcp.exe'
   ```

4. **Then take out what is still there**, because leaving a harness out does not remove its entry:

   ```powershell
   registerai unregister --name demo --owned-root 'C:\Apps\Demo' --harness codex
   ```

Do steps 3 and 4 one after the other when the person switches a harness off. In step 4 `refused-foreign` is no problem,
because that entry was never yours. Do both at every start too, so that a removal that failed is tried again. Step 4 is
then needed only when the result of the harness you left out has an `after.state` of `ours`, `ours-stale` or `unreadable`,
or when step 4 gave exit code 1 or 6 the last time: the entry can be gone then, and its approval still there.

An id that RegisterAI does not know is a usage error, and then no harness is registered. That can happen when a person goes
back to an older version of your program. So pass a kept id only when `registerai describe` lists it under `harnesses`.

## Ship it with your program

- **Take the newest version for each release of yours.** That is how your server reaches a new harness.
- **Check its hash** against the release's `SHA256SUMS`. The program is not signed.
- **Add the licence, or a link to it.** The [licence](../LICENSE) asks that of everyone who passes a copy on.
  `registerai license` prints it.
- **`registerai describe`** prints [the whole contract](reference/output.md#what-describe-prints) as JSON.
