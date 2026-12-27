# DeepSeek Harness

> [!NOTE]
> **This is a preview.** DeepSeek calls its harness a developer preview and still changes how it is set up. A new version
> can break what this page says. Please [tell us](https://github.com/SixFive7/RegisterAI/issues/new/choose) when it does.

This page is about [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness), the program with the command `dsh`.
When you use DeepSeek's models in another harness, the entry of that harness counts.

## At a glance

| Id | `deepseek-harness` |
|---|---|
| Program | The DeepSeek Harness desktop app, or the npm package `@deepseek-ai/dsh` |
| The entry is in | `%USERPROFILE%\.dsh\cordis.patch.yml`, or `cordis.patch.yml` in the folder that `DSH_HOME` names. RegisterAI writes one line in it |
| The approval | None: it runs tools without asking |

## Where RegisterAI looks for it

1. `dsh.cmd` in each folder on the PATH, then in `%USERPROFILE%\.local\bin`.
2. The desktop app, in the folder that its installer noted in the registry for this user, then in
   `%LOCALAPPDATA%\Programs\DeepSeek Harness`.
3. The npm package, by the `dsh.cmd` that npm puts in `%APPDATA%\npm`.

`dsh.cmd` is a batch file, which RegisterAI [never starts](../how-it-works.md#what-to-leave-as-it-is). It starts what that
file would: `DeepSeek Harness.exe`, with a variable set that makes it run its command line and open no window, or `node.exe`
with the package's `lib\bin.js`. That `node.exe` has to be beside the file, or on the PATH.

`--harness-exe deepseek-harness=<path>` takes `DeepSeek Harness.exe`, the `dsh.cmd` of either form, or the package's
`lib\bin.js`, which is the one to give for pnpm, yarn or a local install. RegisterAI takes any `.js` file you name for the
harness.

## How an entry is written

DeepSeek Harness has no command that adds a server. Its servers are rows in a YAML file, so RegisterAI writes one line in that
file itself:

```yaml
- {"insert":[{"id":"mcp-server-demo","name":"@deepseek-ai/dsh-mcp-client","config":{"serverName":"demo","transport":"stdio","command":"C:\\Apps\\Demo\\demo-mcp.exe","args":["--stdio"],"env":{"DEMO_HOME":"C:\\Apps\\Demo"}}}]}
```

With a file it cannot read, DeepSeek Harness does not start at all. So RegisterAI never writes one that it has not tried:

1. It lets the harness read a changed copy in a temporary folder, and compares the result with what you asked. `--dry-run`
   does this too.
2. It takes the lock that the harness itself uses, and looks whether your file is still the same.
3. It puts the new file in place in one step.

Every other line stays, comments included, and so does what a person added in RegisterAI's line. RegisterAI also knows its line
when the harness has broken it over several, and one that a person copied from this page.

- **An entry in another form stays.** A person can write a server in this file in other ways, also in a group. `--take-over`
  and `--replace` fail on such an entry, and so does `unregister` when it is yours: take it out yourself.
- **An entry from the Connectors tab** of the app's Plugins page is in the file of the profile,
  `profiles\desktop\cordis.patch.yml` in the same folder, and `config` in the output names that file. `--take-over` and
  `--replace` put yours in its place, and one that was yours already keeps its switch and its time limits. After `unregister` it
  is back. The tab is experimental, and off until a person switches it
  on.
- **That tab can copy your server from another harness**, without its variables, which the advice `entry-differs` then names.
  `unregister` cannot remove the copy, and gives exit code 1: take it out in the app.
- **A name has at most 32 characters** here, and a longer one fails.
- **Variables in a command are not replaced**, so give the full path.
- **A project cannot have an entry of its own**, as far as its source shows.

## Tool approval

DeepSeek Harness runs the tools of a server without asking, also one that is marked as destructive, and also in its access mode
Read Only. It has no setting for that per server, so `toolApproval` in the output is always `approve`. `--tool-approval unset`
cannot make it ask: the advice `settings-not-set` says so, and the exit code is 0. You can
[leave this harness out](../guide.md#advanced-some-harnesses-and-not-all).

One access mode differs. With the experimental plugin "Auto authorization review" a person can choose Auto review: the model then
looks at each call, and when it refuses one, the person is asked. A session in Chat mode does not get the tools of any server.

## Time limits

| Option | Key of the entry | When you set none |
|---|---|---|
| `--startup-timeout` | `startupTimeoutMs` | No limit on the whole start |
| `--tool-timeout` | `toolCallTimeoutMs` | 60 seconds |

This is for the line that RegisterAI writes. A server in the list of the harness's own MCP manager gets 30 seconds to start.

You give seconds, and RegisterAI writes the milliseconds the harness wants. When a tool's time is up, the harness cancels the call
and gives the model an error. Progress messages from the server do not extend it.

## What a person does next

Start a new session. The desktop app and the web version start the server within seconds by themselves. The Connectors tab does not
list it, because it shows only servers that were added there, and it refuses a new one of the same name.

- **A command without a folder** is looked for on the PATH the harness was started with. The advice `restart-for-path` says when it
  has to be started again.
- **An entry that is switched off** is not started, and `enabled` is then false. Its row says `"disabled": true`, or
  `"enabled": false` for a server in the list of the harness's own MCP manager. Take that out to switch it on. One from the
  Connectors tab is switched on in that tab.

## When something fails

`error` says which of these it is. Your file stays as it was, but for the last.

- **The harness cannot read your file, or prints its configuration in a form RegisterAI does not know.** The exit code is 4. A new
  version of the harness can cause this.
- **The harness cannot read the changed copy**, or reads something else in it than you asked, because another row overrides it for
  example. The exit code is 1, or 6 when only a time limit had to change. It is the same for the cases below.
- **The file changed while RegisterAI was trying**, or another program held its lock for 2 seconds. Run it again.
- **The file has a form that RegisterAI cannot add a line to**: a list on one line, one that starts with a byte order mark, or one
  that is not UTF-8.
- **After `unregister` your server is still in the app's own file.** Take it out in the app. A dry run says so before.

The harness quotes lines of the file in its errors, which can hold a secret. RegisterAI gives the line number and leaves the text out.

## By hand

Make a copy of `cordis.patch.yml` first. Then add the line from [How an entry is written](#how-an-entry-is-written) to the list in
it, indented like the other rows, or make the file with that line alone. When the file has only `[]`, put the line in its place. Put
your own name in `id` and `serverName`, and your own program, arguments and variables, and write every backslash twice.

To remove the server, take the line out again. When no row is left, write `[]` in the file or delete it: an empty file stops the
harness from starting.

## What RegisterAI relies on

Tried on Windows 11 x64 on 2026-12-25, with the npm package 0.3.0-rc.4 and the desktop app 0.3.0-rc.5.
Tried again on 2026-12-27 with the desktop app 0.4.0-rc.1: an entry is written, read back and removed, the app starts and ends
the server while it runs, and in `headless` a tool marked as destructive runs without a question, in Read Only and in Workspace
Write.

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
| A server in the list of the MCP manager gets 30 seconds to start when none is set | Read in the public source of 0.3.0-rc.4, on 2026-12-27 |
| The lock is `cordis.patch.yml.lock` with the process's number in it, waited for 2 seconds and taken over when that process is gone | npm |

## Not covered

- The desktop app with its own window. Tool calls were tried in the page that the app serves.
- A row in the file of another profile than the desktop app's, such as `web`. RegisterAI does not see it: `status` says `absent`, and
  after a `register` the web version uses your entry in its place, without a word about it. After `unregister` it is back.
- Whether the server starts. The harness reads the line without starting it.
- The Python package of the harness.
