# Security

## Report a vulnerability

Please report it privately and not in a public issue: on this repository's **Security** tab, choose
[**Report a vulnerability**](https://github.com/SixFive7/RegisterAI/security/advisories/new). Say which
version you ran (`registerai --version`), the command line and what happened. The JSON document of the run
helps; [read it before you send it](docs/reference/output.md#values-that-are-kept-out).

A fix comes in a new release. Only the newest release gets fixes.

## Check your download

The program is not signed. Compare it with the release's `SHA256SUMS` before you run it, as the
[quick start](README.md#quick-start) does.

## What RegisterAI can change

In each harness it can change one entry, the one of the name you give, with its approval and its time
limits. It changes the entry only when [its program is yours](docs/reference/rules.md#whose-entry-it-is),
or when you pass `--take-over`. The
[rules](docs/reference/rules.md#what-it-changes-and-what-it-never-touches) have the full list, and what it
never touches.

## What to know about the approval

A `register` that does not say otherwise lets every supported harness on the PC run that server's tools
without asking. Whoever calls RegisterAI for somebody else should tell them. `--tool-approval unset` takes
the approval away and writes none, and has to be passed every time.

- **An approval can cover another program.** Where a harness keeps it as a rule beside the entry, the rule
  names the server and not its program. A project can define a server of the same name, and the harness can
  start that one in place of yours. The rule then lets its tools run as well. Two names that are nearly
  the same, such as `demo_x` and `demo.x`, can share one rule too.
- **One harness has no setting for it**, and runs the tools without asking. The
  [list](README.md#supported-harnesses) says which. A call for every harness registers there too, unless
  you [leave it out](docs/guide.md#advanced-some-harnesses-and-not-all).

The page of each [harness](docs/harnesses/README.md) has the details, under "Tool approval".

## Where secrets go

RegisterAI keeps the value of an `--env` variable
[out of its output](docs/reference/output.md#values-that-are-kept-out), as far as it can recognise it. The
harness stores that value as plain text in its own configuration, and it can be on a command line on the
way there. The server's arguments are shown everywhere, so do not put a secret in them.

Where RegisterAI writes the entry itself, the value is also in a temporary copy of the harness's file while
the harness tries it. Windows deletes that copy, also when RegisterAI is ended. When it is ended while it
puts a new file in place, a file with `.registerai-` in its name can stay beside the harness's own. The next
change takes it away.
