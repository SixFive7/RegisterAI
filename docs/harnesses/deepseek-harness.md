# DeepSeek Harness

> [!NOTE]
> **This is a preview.** DeepSeek calls its harness a developer preview and still changes how
> it is set up. A new version of it can break what this page says; please
> [tell us](https://github.com/SixFive7/RegisterAI/issues/new/choose) when it does.

[At a glance](#at-a-glance) | [Where RegisterAI looks for it](#where-registerai-looks-for-it) |
[How an entry is written](#how-an-entry-is-written) | [Tool approval](#tool-approval) |
[Time limits](#time-limits) | [What a person does next](#what-a-person-does-next) |
[When something fails](#when-something-fails) | [By hand](#by-hand) |
[What RegisterAI relies on](#what-registerai-relies-on) | [Not covered](#not-covered)

This page is about [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness), the
program with the command `dsh`. DeepSeek's models inside another harness use the entry of that
harness.

## At a glance

| Id | `deepseek-harness` |
|---|---|
| Program | The DeepSeek Harness desktop app, or the npm package `@deepseek-ai/dsh` |
| The entry lives in | `cordis.patch.yml` in `%USERPROFILE%\.dsh`, or in the folder `DSH_HOME` names |
| Files RegisterAI writes itself | `cordis.patch.yml`, one line in it |

## Where RegisterAI looks for it

In this order, unless `--harness-exe deepseek-harness=<path>` names the file:

1. `dsh.cmd` in a folder on the PATH, then in `%USERPROFILE%\.local\bin`.
2. The desktop app, in the folder its installer noted in the registry for this user.
3. The desktop app in `%LOCALAPPDATA%\Programs\DeepSeek Harness`.
4. The npm package, by the file `dsh.cmd` that npm puts in `%APPDATA%\npm`.

`dsh.cmd` is a batch file, which RegisterAI
[never starts](../how-it-works.md#what-to-leave-as-it-is). It starts what that file would:

| Form | What is started |
|---|---|
| Desktop app | `DeepSeek Harness.exe`, with a variable set that makes it run its command line and open no window |
| npm | `node.exe` with the package's `lib\bin.js` |

`--harness-exe` takes `DeepSeek Harness.exe`, the `dsh.cmd` of either form, or the package's
`lib\bin.js`. The last is for pnpm, yarn or a local install. The npm forms need `node.exe`, beside
that file or on the PATH. RegisterAI takes any `.js` file you name for the harness; another kind
of file gives exit code 5.

## How an entry is written

DeepSeek Harness has no command that adds a server. Its servers are rows in a YAML file, so
RegisterAI writes one line in that file itself:

```yaml
- {"insert":[{"id":"mcp-server-demo","name":"@deepseek-ai/dsh-mcp-client","config":{"serverName":"demo","transport":"stdio","command":"C:\\Apps\\Demo\\demo-mcp.exe","args":["--stdio"],"env":{"DEMO_HOME":"C:\\Apps\\Demo"}}}]}
```

With a file it cannot read, DeepSeek Harness does not start at all. So RegisterAI never writes
one it has not tried:

1. It lets the harness read a changed copy in a temporary folder, and compares the result with
   what you asked. `--dry-run` does this too, and so finds a change that would fail.
2. It takes the lock the harness itself uses, and looks whether your file is still the same.
3. It puts the new file in place in one step.

Every other line stays, comments included, and so does what a person added in your own line.
The entry holds for the desktop app, the web version and the command line.

The harness writes this file too, when you change a setting that has a row in it, and then breaks
RegisterAI's line over several. RegisterAI still knows that as its own. Other settings go in the
file of the profile, such as `profiles\desktop\cordis.patch.yml` in the same folder.

- **RegisterAI changes only a line of its own form.** An entry of the same name that was made
  by hand stays. `--take-over` and `--replace` fail on it, and so does `unregister` when it is
  yours: take it out yourself.
- **An entry from the Connectors tab of the app's Plugins page** is in the file of the profile, and
  `config` in the output names that file. `--take-over` and `--replace` put yours in its place. After
  `unregister` it is back. The tab is experimental, and off until a person switches it on.
- **That tab can copy your server from another harness**, without its variables. `register` keeps the
  copy. When your server has variables, the advice `entry-differs` says that they are not in it.
  `unregister` cannot remove the copy, and gives exit code 1: take it out in the app.
- **A name has at most 32 characters** here, and a longer one fails.
- **Variables in a command are not replaced**, so give the full path.
- **A project cannot have an entry of its own**, as far as its source shows.

## Tool approval

DeepSeek Harness runs the tools of a server without asking, also one marked as destructive and
also in its access mode Read Only, and has no setting for it per server. So there is nothing for
RegisterAI to write, and `toolApproval` in the output is `approve`. `--tool-approval unset` cannot
make it ask: the exit code is 0, and the advice `settings-not-set` says so. A call for every harness
registers here too. To leave this one out, see
[some harnesses and not all](../guide.md#advanced-some-harnesses-and-not-all).

One access mode differs. With the experimental plugin "Auto authorization review" switched on, a
person can choose Auto review: the model then looks at each call, and when it refuses one, the person
is asked. A session in Chat mode does not get the tools of any server.

## Time limits

| Option | Key of the entry | When you set none |
|---|---|---|
| `--startup-timeout` | `startupTimeoutMs` | No limit on the whole start |
| `--tool-timeout` | `toolCallTimeoutMs` | 60 seconds |

You give seconds, and RegisterAI writes the milliseconds the harness wants. When a tool's time
is up, the harness cancels the call and gives the model an error. A server cannot extend the
time with progress messages.

## What a person does next

Start a new session. The desktop app and the web version start the server within seconds by
themselves. The Connectors tab of the harness does not list it: it shows only servers that were
added there. It also refuses a new one of the same name.

- **A command without a folder** is looked for on the PATH the harness was started with. The
  advice `restart-for-path` says when it has to be restarted.
- **An entry that is switched off** is not started, and `enabled` is then false. Its row says
  `"disabled": true`, or `"enabled": false` for a server in the list of the harness's own MCP
  manager. Take that out to switch it on. The advice `entry-disabled` names the file. One from the
  Connectors tab is switched on in that tab.

## When something fails

`error` says which it is. The exit code is 4 for the first case and 1 for the others, or 6
when only a time limit had to change. Your file stays as it was, but for the last.

- **The harness cannot read your file, or prints its configuration in a form RegisterAI does not
  know.** The entry is then not known. A new version of the harness can cause this.
- **The harness cannot read the changed file**, or makes something else of it than you asked.
- **The file changed while RegisterAI was trying**, or another program held its lock for 2
  seconds. Run it again.
- **The file has another form than RegisterAI can add a line to**: a list on one line, one that
  starts with a byte order mark, or one that is not UTF-8. With that mark right before a row the
  harness cannot read the file either, and that is the first case.
- **After `unregister` your server is still in the app's own file.** Take it out in the app.

The harness quotes lines of the file in its own errors, which can hold a secret. RegisterAI
gives the line number and leaves the text out.

## By hand

Make a copy of `%USERPROFILE%\.dsh\cordis.patch.yml` first. Then add the line from
[How an entry is written](#how-an-entry-is-written) to the list in it, indented like the other
rows, or make the file with that line alone. Put your own name in `id` and `serverName`, and your
own program, arguments and variables, and write every backslash twice. When the file holds only
`[]`, put the line in its place. To remove the server, take the line out again. When no row is
left, write `[]` in the file or delete it: an empty one stops the harness from starting.

## What RegisterAI relies on

Tried on Windows 11 x64 on 2026-12-25, with the npm package 0.3.0-rc.4 and the desktop app
0.3.0-rc.5.

| Fact | Seen in |
|---|---|
| A row of the kind `@deepseek-ai/dsh-mcp-client` in the home folder's `cordis.patch.yml` starts the server in the web version, the desktop app, and the profiles `headless` and `sdk-preset` | Both |
| `--profile web --patch <file> --dump-config` with an empty `DSH_HOME` reads a file without touching the person's own, and exits with 1 when the harness could not start with it | Both |
| A file that is empty, holds only comments or is not valid YAML stops the harness from starting; a missing file and `[]` do not | npm |
| The dump prints each row with the values of its variables | Both |
| The dump cuts the blanks off the end of each group of rows, so a last value without quotes can have lost one | npm, read in the package, on 2026-12-26 |
| The settings editor writes the home file only when that has a row for the changed setting, and then breaks a line of more than 80 characters over several | Both, on the harness's own page, on 2026-12-26 |
| A tool call in a session works, the tool is named `mcp__<server>__<tool>`, and it runs without a question in Read Only, Workspace Write and Full access, also one marked as destructive | npm, in the web version; the app, in the page it serves and without its window; on 2026-12-26 |
| Chat mode does not offer the tools of a server, and in Auto review a call the model refuses waits for the person | The same two, on 2026-12-26 |
| The Connectors tab refuses a server with the name of an entry in the home file | The same two, on 2026-12-26 |
| Arguments with quotes, `%` and letters that are not ASCII arrive unchanged, and `${LOCALAPPDATA}` in a command is not replaced | npm |
| Of two rows with one server name the first is used, and the harness warns about the other; of two with one id the last | npm |
| Tools run without a question in `headless` and `sdk-preset`, also one marked as destructive | npm |
| A tool that takes longer than `toolCallTimeoutMs` is cancelled | npm |
| A server that does not answer within `startupTimeoutMs` is ended | Both |
| `serverName` takes letters, digits, `_` and `-`, at most 32 | npm, read in the package |
| The lock is `cordis.patch.yml.lock` with the process's number in it, waited for 2 seconds and taken over when that process is gone | npm |

## Not covered

- The desktop app with its own window. Tool calls were tried in the page that the app serves.
- A row in the file of another profile than the desktop app's, such as `web`. RegisterAI does not
  see it: `status` says `absent`, and after a `register` the web version uses your entry in its
  place, without a word about it. After `unregister` it is back.
- Whether the server starts. The harness reads the line without starting it.
- The Python package of the harness.
