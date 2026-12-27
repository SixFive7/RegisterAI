# Troubleshooting

Start with `status`. It only reads. Give it the same name, folder and program as your `register`:

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

When its folder is not on your PATH, write `.\RegisterAI.exe` in that folder in place of `registerai`. Look at the
result of your harness: its `error` and `advice` say most of what is below.

| You see | Go to |
|---|---|
| The harness does not show the server or its tools | [The server does not show up](#the-server-does-not-show-up) |
| Exit code 1, `failed` | [A change failed](#a-change-failed) |
| Exit code 2 | [The command line was not understood](#the-command-line-was-not-understood) |
| Exit code 3, `foreign` | [The entry belongs to somebody else](#the-entry-belongs-to-somebody-else) |
| Exit code 4, `unreadable` | [The configuration cannot be read](#the-configuration-cannot-be-read) |
| Exit code 5, `harness-not-found` or `unknown` | [The harness was not found](#the-harness-was-not-found) |
| Exit code 6 | [Registered, but not all as asked](#registered-but-not-all-as-asked) |
| `entry-differs`: the entry keeps its old arguments or variables | [Change an entry](guide.md#change-an-entry) |
| The harness still asks before it runs a tool | [It still asks](#it-still-asks) |
| The harness no longer asks, and you want it to | [It does not ask any more](#it-does-not-ask-any-more) |
| A tool stops halfway | [A tool is cut off](#a-tool-is-cut-off) |

## The server does not show up

1. **Start a new session.** One that was open before the change does not see it.
2. **Look at `harnessPath`.** When it is null, RegisterAI [did not find the harness](#the-harness-was-not-found).
3. **Look at `state`.** `absent` means that there is no entry: run `register`. When a program registers this server by
   itself, look whether it has a switch for this harness. `ours-stale` means that the program of the entry is gone, or
   is not the one you gave: run `register` with the right path. Use single quotes, because PowerShell changes a `$`
   in double quotes before RegisterAI sees it. `foreign` means that
   RegisterAI [cannot tell that the entry is yours](#the-entry-belongs-to-somebody-else).
4. **Look at `enabled`.** False means that the entry is switched off in the harness. The advice says how to switch it
   on, or why it is off.
5. **Look at `resolvesTo`.** Null means that RegisterAI could not work out the full path of the program. Not every harness
   replaces a variable such as `${LOCALAPPDATA}`; a full path works in all of them.
6. **Look in the project.** It can have [an entry of the same name](reference/rules.md#where-an-entry-counts).
   RegisterAI does not show that one.
7. **Start the server yourself**, when the entry is yours: with the `command` and `args` that `status` shows, and with its
   variables, of which it shows the names. RegisterAI does not start it, so it cannot tell whether it works.

## The entry belongs to somebody else

There is an entry of that name that does not start your program. Look at its `command`, in every harness that has one.

- It is yours, from another folder: name that folder with a second `--owned-root`.
- It is not yours: choose another `--name`. Pass `register --take-over` only when you are sure that nobody needs it. That
  is for every such entry; add `--harness <id>` for the one in a single harness.
- You gave neither `--owned-root` nor a command after `--`: every entry is `foreign` then.

## The configuration cannot be read

A file of the harness is damaged, or the harness could not show its list. Nothing was changed there. Correct the file
that `error` names, or start the harness and let it say what is wrong. When `error` mentions the time, try again with
`--timeout 60`.

## The harness was not found

When you do not use that harness, there is nothing to do. When you do, look at the answer of your last `register`. With
`harness-not-found` the `error` names every place RegisterAI looked, and each file it passed over with the reason. Then name
the program yourself, in this call and in every later one:

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --harness-exe 'codex=C:\Tools\codex.exe' -- 'C:\Apps\Demo\demo-mcp.exe'
```

It has to be the program itself. A `.cmd` or `.bat` file is refused, unless the harness's page takes it.

## A change failed

Run `status` to see what is there now, before you try again.

- **`error` mentions the time.** A write was not started, or it was cut off. Try again with `--timeout 60`.
- **The harness refused it.** `error` has the beginning of what it printed, `said` more of it, and `ran` every command
  with its exit code.
- **The old entry is gone and the new one is not there.** The harness removed the entry and could not add it again. Run
  `register` again.
- **There is no document.** It could not be written, and standard error says why. The change itself may have been made.

When RegisterAI cannot do it, [make the change by hand](guide.md#do-it-without-registerai).

## Registered, but not all as asked

The entry is as you asked. Its approval or a time limit is not, and `error` says which and why. A settings file could
not be written, for example, or the harness is too old to know the setting. After an `unregister` it means that the
entry is gone and its approval can still be there. When `error` mentions the time, try again with `--timeout 60`.

## The command line was not understood

`error` says what is wrong, and no harness was run. The usual causes:

- the server's own command line does not come after `--`;
- your shell emptied a value before RegisterAI saw it, such as `"$folder"` for a variable that is not set;
- an approval word of one harness in a call for all of them: name that harness with `--harness`.

`registerai help register` prints the options of one command.

## It still asks

Look at `toolApproval` and at the `advice`.

- **`toolApproval` is `none`.** Nothing approves the tools. Run `register` without `--tool-approval unset`. When it
  stays `none`, the advice says why: a name can be one that gets no approval in this harness, for example.
- **A setting asks or refuses.** RegisterAI leaves it. `--tool-approval approve` writes over one that asks for this server
  alone, and not over one that refuses or that covers other servers too.
- **A rule of a project or an organisation wins.** The advice names it.
- **A rule for one tool asks**, or the server itself marks a tool as one that always asks. `toolApproval` is about the
  server as a whole and shows neither.

## It does not ask any more

Run `register` with `--tool-approval unset`, and pass that every time. A program that registers its server by itself has
to pass it too, or its next `register` approves the tools again.

To keep a harness asking after a `register` without `--tool-approval`, set that in the harness. Its
[page](harnesses/README.md) says how, under "Tool approval", or that it has no setting for it. A program that passes
`--tool-approval approve` can still change it.

## A tool is cut off

The harness stops a tool that takes too long. The best remedy is in the server: one call that starts the work, and one
that fetches the result. When you cannot change the server, give it
[more time](guide.md#advanced-more-time-for-the-server).

## Report a problem

[Open an issue](https://github.com/SixFive7/RegisterAI/issues/new/choose) with the version, the command line and the JSON
document. [Read the document first](reference/output.md#values-that-are-kept-out): it can hold your Windows user name and
the server's arguments. A security problem goes [another way](../SECURITY.md).
