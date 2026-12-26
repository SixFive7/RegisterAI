# Troubleshooting

Start with `status`. It only reads, and its `error` and `advice` say most of what is below:

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo'
```

When its folder is not on your PATH, write `.\RegisterAI.exe` in that folder in place of
`registerai`. The exit code is `exitCode` in the document.

| You see | Go to |
|---|---|
| The harness does not show the server or its tools | [The server does not show up](#the-server-does-not-show-up) |
| Exit code 3, `foreign` | [The entry belongs to somebody else](#the-entry-belongs-to-somebody-else) |
| Exit code 4, `unreadable` | [The configuration cannot be read](#the-configuration-cannot-be-read) |
| Exit code 5, `harness-not-found` or `unknown` | [The harness was not found](#the-harness-was-not-found) |
| Exit code 1, `failed` | [A change failed](#a-change-failed) |
| Exit code 6 | [Registered, but not all as asked](#registered-but-not-all-as-asked) |
| `entry-differs`: the entry keeps its old arguments or variables | [Change an entry](guide.md#change-an-entry) |
| Exit code 2 | [The command line was not understood](#the-command-line-was-not-understood) |
| The harness still asks before it runs a tool | [It still asks](#it-still-asks) |
| The harness no longer asks, and you want it to | [It does not ask any more](#it-does-not-ask-any-more) |
| A tool stops halfway | [A tool is cut off](#a-tool-is-cut-off) |

## The server does not show up

1. **Start a new session.** One that was open before the change does not see it.
2. **Look at `state`.** `ours-stale` means that the program the entry names is gone, or is not
   the one you gave. Run `register` again with the right path. PowerShell changes a `$` in double
   quotes before RegisterAI sees it, and the wrong path is then registered with exit code 0: use
   single quotes. `absent` means that there is no entry: run `register`. When a program registers this
   server by itself, look whether it has a switch for this harness.
3. **Look at `enabled`.** False means that somebody switched the entry off in the harness. The
   advice `entry-disabled` says how to switch it on, or why it is off.
4. **Look at `resolvesTo`.** Null means that no file was found for the command. A full path
   stands there also when it has no file, and the `state` of your own entry is then
   `ours-stale`. Not every harness replaces a variable such as `${LOCALAPPDATA}`; a full path
   works in all of them.
5. **Look in the project.** It can have an entry of the same name, which the harness can use
   there in place of yours, or merge with yours. RegisterAI does not show it.
6. **Start the server yourself**, with the `command` and `args` that `status` shows. RegisterAI
   does not start it, so it cannot tell whether it works.

## The entry belongs to somebody else

There is an entry of that name that does not start your program. Look at its `command`.

- It is yours, from another folder: give that folder with a second `--owned-root`.
- It is not yours: choose another `--name`, or replace it with `register --take-over` when you
  are sure nobody needs it.
- You gave neither `--owned-root` nor a command after `--`: every entry is `foreign` then.

## The configuration cannot be read

A file of the harness is damaged, or the harness could not show its list, or not before
`--timeout` was over. `error` says which, and nothing was changed there. Correct the file that
`error` names, or start the harness and let it say what is wrong. When it was the time, try
again with `--timeout 60`.

## The harness was not found

When you do not use that harness, there is nothing to do: the call is for every harness RegisterAI
knows, and one that is not on your PC does not make it fail while another is.

When you do use it, `error` names every place RegisterAI looked, and each file it passed over with
the reason. Name the program yourself:

```powershell
registerai status --name demo --harness-exe 'codex=C:\Tools\codex.exe'
```

It has to be the program itself. A `.cmd` or `.bat` file is refused, unless the harness's page
takes it.

## A change failed

- **`error` mentions time.** A write was not started, or it was cut off, and then `timedOut` in
  `ran` is true. Run `status` to see what is there, and try again with `--timeout 60`.
- **The harness refused it.** `error` has the beginning of what it printed, `said` more of it, and
  `ran` every command with its exit code.
- **The old entry is gone and the new one is not there.** `error` says so when the harness
  removed the entry and could not add it again. Run the line in `manual`, or `register` again.
- **There is no document.** It could not be written, and standard error says why. Run `status`.
- **It did not read back as asked.** Run `status` to see what is there now.

`manual` is the line that adds or removes the entry without RegisterAI. When an entry of that name
is still there, remove it before you add. When `manual` is null, the page of the harness says how,
under "By hand".

## Registered, but not all as asked

The entry is as you asked. Its approval or a time limit is not, and `error` says which, what it
reads now and why: a settings file could not be written, for example, the harness is too old to
know the setting, or the server's name gets no approval in this harness. For `status` it means
that they could not be read. After an `unregister` it means that the entry is gone and its
approval can still be there. When `error` mentions time, run it again with `--timeout 60`.

## The command line was not understood

`error` says what is wrong, and nothing was run. The usual causes:

- the server's own command line does not come after `--`;
- your shell emptied a value before RegisterAI saw it, such as `"$folder"` for a variable that is
  not set;
- an approval word of one harness in a call for all of them: name that harness with `--harness`.

`registerai help register` prints the options of one command.

## It still asks

Look at `toolApproval` and at the `advice`.

- **`toolApproval` is `none`.** Nothing approves the tools: the entry was made by hand, or the last
  `register` had `--tool-approval unset`. Run `register` without that option.
- **You, or somebody else, set a rule or a mode that asks or refuses.** RegisterAI leaves it.
  `--tool-approval approve` writes over a setting that asks for this server alone. One that
  covers other servers too stays, as does one that refuses, and the advice says so.
- **A project's or an organisation's rule wins.** The advice `approval-overridden` or
  `settings-not-set` names it, or `toolApproval` shows its word.
- **A rule for one tool asks.** `toolApproval` speaks of the server as a whole and does not show
  it.
- **The name gets no approval in this harness.** `toolApproval` is then `none` too, and the
  advice of `register` says why. Choose another `--name`.
- **The server itself marks a tool as one that always asks.** RegisterAI cannot change that.

## It does not ask any more

Run `register` with `--tool-approval unset`, and pass that every time. A program that registers
its server by itself has to pass it too, or its next `register` approves the tools again.

To keep a harness asking after a `register` without that option, set it in the harness yourself.
The page of the [harness](harnesses/README.md) says how, under "Tool approval". The page of a
harness that does not ask says so there.

## A tool is cut off

The harness stops a tool that takes too long. The best remedy is in the server: a call that starts the
work, and one that fetches the result. When you cannot change the server, give it
[more time](guide.md#advanced-more-time-for-the-server). The limit a harness has by itself is on its
[page](harnesses/README.md), under "Time limits".

## Report a problem

[Open an issue](https://github.com/SixFive7/RegisterAI/issues/new/choose) with the version, the
command line and the JSON document. The document leaves out the values of `--env`, but not the
server's arguments, and its paths can hold your Windows user name. A security problem goes
[another way](../SECURITY.md).
