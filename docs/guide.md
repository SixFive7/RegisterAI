# Guide

For a person who runs RegisterAI by hand, in PowerShell. It starts where the
[quick start](../README.md#quick-start) ends.

## Keep the program

There is nothing to install. Keep `RegisterAI.exe` wherever you like. When its folder is on your PATH
you can type `registerai`, as the examples here do. Otherwise write `.\RegisterAI.exe` in that folder.
To get rid of it, [take your servers out](#take-a-server-out) and delete the file.

## Register a server

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

You can run the same line again at any time. An entry that is right is left as it is, and a harness that
you installed since then gets one. Add `--dry-run` before the `--` that stands alone to see what would
happen, without a change.

The entry is for you, the Windows user, in every project.
[A project can have its own](reference/rules.md#where-an-entry-counts) of the same name.

**When `node` or `python` starts your server**, give the full path of that program and then your script:

```powershell
registerai register --name demo -- 'C:\Tools\node\node.exe' 'C:\Apps\Demo\server.js'
```

Give `status` and `unregister` that same program after `--`, and leave `--owned-root` out. RegisterAI
looks at the program alone, so every entry of this name that starts the same `node.exe` counts as yours.
Look at its `args` with `status` before you change it or take it out.

## Look at what is there

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo'
```

`status` only reads. Its answer is a JSON document; the quick start makes a table of it.
[States](reference/output.md#states) explains the words. Give your folder or your command, because
without them RegisterAI cannot tell which entry is yours and calls it `foreign`.

## Decide whether its tools ask first

`register` approves the server's tools, because whoever registers a server has chosen to use it. To
leave that to the harness:

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --tool-approval unset -- 'C:\Apps\Demo\demo-mcp.exe'
```

Pass `unset` every time, because the next `register` without it approves the tools again.
[Tool approval](reference/rules.md#tool-approval) has every case, and the page of each
[harness](harnesses/README.md) says how to make it always ask, where it can.

## Change an entry

Run `register` again.

- **Another program of yours:** give the new command after `--`. When it is in another folder, name the
  old folder with a second `--owned-root`.
- **Other arguments or variables:** add `--replace`. Without it your entry keeps the old ones, and the
  advice `entry-differs` says so.
- **An entry that somebody else wrote:** look at it first, in each harness. Then choose another name, or
  pass `--take-over` when you are sure that nobody needs any of them.

Each time, give every argument and every variable the server needs: what you leave out is gone.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --replace --env 'DEMO_HOME=C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' --stdio
```

## Take a server out

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo'
```

This removes your entry and its approval. Somebody else's stays, and one that is not there is not an
error. If the entry comes back, a program puts it there each time it starts: look for a switch in that
program.

## Do it without RegisterAI

Every result of `register` and `unregister` has a key `manual`: the PowerShell line that adds or removes
the entry without RegisterAI. Put the value of each variable in place of `<value>`. The line does not look
whose entry is there, so do that yourself first. An entry you add over your own can lose what you set in
it, such as a time limit or the switch that kept it off.

The line sets no approval and no time limit. One that stands in the entry goes with it, and an approval that
stands elsewhere stays. The page of each [harness](harnesses/README.md) says where they are, under "By hand",
and also what to do when `manual` is null.

## Advanced: some harnesses and not all

You seldom need this. `--harness` with an [id](harnesses/README.md) makes a call for that harness alone.
`--except-harness` makes a `register` for every harness but that one. You can repeat both.

```powershell
registerai unregister --name demo --owned-root 'C:\Apps\Demo' --harness codex
registerai register --name demo --owned-root 'C:\Apps\Demo' --except-harness codex -- 'C:\Apps\Demo\demo-mcp.exe'
```

The first line takes the entry out of one harness, and the second leaves that harness out from then on.
Pass the option every time: the next call without it is for every harness again. A program that registers
its server by itself does not know what you chose here.

## Advanced: more time for the server

A harness stops waiting for a server that takes too long. A server that answers quickly needs nothing
here. When yours cannot, `--tool-timeout 600` gives one call of a tool 600 seconds, and
`--startup-timeout 60` gives the server 60 seconds to start.
[RegisterAI does not set them in every harness](harnesses/README.md#side-by-side), and an advice then says so.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --tool-timeout 600 -- 'C:\Apps\Demo\demo-mcp.exe'
```
