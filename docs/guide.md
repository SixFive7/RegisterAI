# Guide

For a person who runs RegisterAI by hand, in PowerShell. It starts where the
[quick start](../README.md#quick-start) ends: the program is there, and you have registered
a server once.

- [Keep the program](#keep-the-program)
- [Register a server](#register-a-server)
- [Look at what is there](#look-at-what-is-there)
- [Decide whether its tools ask first](#decide-whether-its-tools-ask-first)
- [Change an entry](#change-an-entry)
- [Take a server out](#take-a-server-out)
- [Do it without RegisterAI](#do-it-without-registerai)
- [Advanced: some harnesses and not all](#advanced-some-harnesses-and-not-all)
- [Advanced: more time for the server](#advanced-more-time-for-the-server)

## Keep the program

There is nothing to install. Put `RegisterAI.exe` wherever suits you. When that folder is on
your PATH you can type `registerai`, as the examples here do; otherwise write
`.\RegisterAI.exe` in that folder. To get rid of it, run `unregister` for your
servers and delete the file. It keeps no files or settings of its own.

## Register a server

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

This works on every harness RegisterAI knows, and so does every other command. One that is not on
your PC is reported and left out.

You can run the same line again at any time. Where the entry is right already nothing is written,
and a harness you installed since then gets it.

The entry is for you, the Windows user, in every project. A project can have an entry of the
same name itself, and the harness can use that one there:
[Where an entry counts](reference/rules.md#where-an-entry-counts).

**When `node` or `python` starts your server**, give that program's full path and then your
script. An entry of that name that starts another program is refused here, so
[take it out](#take-a-server-out) first:

```powershell
registerai register --name demo -- 'C:\Tools\node\node.exe' 'C:\Apps\Demo\server.js'
```

Give `status` and `unregister` the same program after `--`, because `--owned-root` looks at the
program and not at its arguments. When the script moves, add `--replace` to `register`, and name
every argument and variable again.

Every entry of that name that starts the same `node.exe` counts as yours then, whoever wrote it.
Look at its `args` with `status` before you use `--replace` or `unregister`.

## Look at what is there

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo'
```

The answer is a JSON document; the quick start shows how to make a table of it. `status` only
reads. Without `--owned-root`, or your command after `--`, it cannot tell which entries are
yours, and calls every one it finds `foreign`. [States](reference/output.md#states) explains
them all.

## Decide whether its tools ask first

`register` approves the server's tools: whoever registers a server has chosen to use it. To
leave that to the harness instead:

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --tool-approval unset -- 'C:\Apps\Demo\demo-mcp.exe'
```

`unset` takes an approval away and writes none in that run. Pass it every time you run
`register`, because a `register` without it approves the tools again.

[Tool approval](reference/rules.md#tool-approval) has every case, and the page of each
[harness](harnesses/README.md) says what is written there and how to make it always ask.

## Change an entry

Run `register` again, with:

| You want to | Add |
|---|---|
| Start another program of yours | Nothing: give the new command after `--`, with all its arguments and `--env` variables. Your entry is replaced. An argument or a variable you do not name is gone. A time limit that RegisterAI set stays |
| Change its arguments | `--replace`, with all its arguments after the command and `--env` for every variable it has: one you do not name is gone. Without `--replace` your entry keeps the old ones, and the advice `entry-differs` says so |
| Give it a variable | `--replace --env 'DEMO_HOME=C:\Apps\Demo'`. Repeat `--env` for every variable it needs, and give all its arguments after the command: what you do not name is gone |
| Replace an entry somebody else wrote | `--take-over`. Look at that entry first |

Put the server's command in single quotes, so that PowerShell leaves a `$` in it alone.
[Quoting](reference/commands.md#quoting) says more.

## Take a server out

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo'
```

This removes your own entry and the approval that came with it. An entry that is not yours is
refused, and one that is not there is not an error. A program that registers its server by itself
puts the entry back at its next start: switch that off in that program.

## Do it without RegisterAI

Every result of `register` and `unregister` has a key `manual`: the line that adds or removes the
entry without RegisterAI, for when RegisterAI fails. It adds without the approval and the time
limits. When an entry of that name is still there, look whose it is first, and remove it before
you add. `manual` is null for a harness that has no such command. The page of each harness says
what to do then, and how to add the approval, under "By hand".

## Advanced: some harnesses and not all

You seldom need this. `--harness` with an [id](harnesses/README.md) makes a call for that harness
alone, and you can repeat the option:

```powershell
registerai unregister --name demo --harness codex --owned-root 'C:\Apps\Demo'
```

`--except-harness` is the other way round, for `register` alone: every harness but this one, also
those a later version adds. An entry that is already there stays, so take it out with the call above.

```powershell
registerai register --name demo --except-harness codex --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

Your next call without the option is for every harness again. So when you want your server in one
harness and not in another, pass one of the two with every `register`. A program that registers its
server by itself does not know that.

## Advanced: more time for the server

A harness stops waiting for a server that takes too long. How long it waits differs per harness. A
server that answers quickly needs nothing here. When yours cannot, `--tool-timeout 600` gives one call
of a tool 600 seconds, and `--startup-timeout 60` gives the server 60 seconds to start. Every harness
[RegisterAI sets it in](harnesses/README.md#side-by-side) gets it, and for any other the result says so
in an advice.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --tool-timeout 600 -- 'C:\Apps\Demo\demo-mcp.exe'
```
