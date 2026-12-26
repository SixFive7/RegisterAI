# Security

## Report a vulnerability

Please report it privately and not in a public issue: on this repository's **Security** tab,
choose
[**Report a vulnerability**](https://github.com/SixFive7/RegisterAI/security/advisories/new).

Say which version you ran (`registerai --version`), the command line and what happened. The
JSON document of the run helps. It leaves out the values of the `--env` variables.

A fix comes in a new release. Only the newest release gets fixes.

## Check your download

The program is not signed. Compare it with the release's `SHA256SUMS` before you run it, as the
[quick start](README.md#quick-start) shows.

## What RegisterAI can change

- **One entry in each harness the call is for**, the one of the server's name, and only when it is
  yours or you pass `--take-over`.
- **The approval and the time limits of that entry.**

It does that through the harness's own interface. Where a harness lacks a part of that,
RegisterAI writes one line, or adds or takes out the rules for this server, in a file of the
harness, and keeps everything else that file says. It writes nothing in the registry, makes no
network call of its own and needs no administrator rights. The
[rules](docs/reference/rules.md#what-it-changes-and-what-it-never-touches) have the full list.

## What to know about the approval

A `register` that does not say otherwise lets every supported harness on the PC run that server's
tools without asking. Whoever calls RegisterAI for somebody else should tell them. `--tool-approval unset`
takes an approval away and writes none. A setting that asks or refuses stays, but
`--tool-approval approve` writes over one that asks.

- **An approval can be wider than the entry.** Where it is a rule beside the entry, it names the
  server and not its program, so it also holds for a server of that name that a project defines.
  A harness can start that server in place of yours, in some runs without a question, and the
  approval then lets its tools run. The page of each harness says when.
- **There is a harness that RegisterAI cannot make ask.** The
  [list of harnesses](README.md#supported-harnesses) says which harness that is. A call for every
  harness registers there too, unless you
  [leave it out](docs/guide.md#advanced-some-harnesses-and-not-all).

The page of each [harness](docs/harnesses/README.md) has the details, under "Tool approval".

## Where secrets go

RegisterAI leaves the value of an `--env` variable
[out of its output](docs/reference/output.md#values-that-are-kept-out). The value does reach
the harness, which stores it in its own configuration as plain text, and it can be on a command
line on the way there. Where RegisterAI writes the entry itself, the value is also in a temporary
copy of the harness's file while the harness tries it. Windows deletes that copy, also when
RegisterAI is ended. When it is ended while it puts the new file in place, a file with
`.registerai-` in its name can stay beside the harness's own. The next change takes it away.
