# Documentation

New here? The [quick start](../README.md#quick-start) takes a few minutes. After that:

| You want to | Read |
|---|---|
| Register, change and remove servers by hand | [Guide](guide.md) |
| Ship a server with an installer | [For installers](installers.md) |
| Come from version 0.4.0 | [Upgrading](upgrading.md) |
| Find out why something did not work | [Troubleshooting](troubleshooting.md) |

**Look something up**

- [Commands and options](reference/commands.md): commands, options and what is refused.
- [Output](reference/output.md): the JSON document, its words, the advice and the exit codes.
- [Rules](reference/rules.md): whose entry it is, what happens when, and what is never touched.

**Harnesses**

- [Supported harnesses](harnesses/README.md): the list, side by side.
- [Claude Code](harnesses/claude-code.md)
- [Codex](harnesses/codex.md)
- [DeepSeek Harness](harnesses/deepseek.md), a preview

**Work on it**

- [How it works](how-it-works.md): one run, step by step, and where that is in the code.
- [Adding a harness](adding-a-harness.md): what to find out, write and test.
- [Contributing](../CONTRIBUTING.md): build it, test it, send a change.
- [Security](../SECURITY.md): what it can change, and how to report a problem privately.

## Words these pages use

| Word | Meaning |
|---|---|
| harness | The program in which a person works with an AI model, and which calls the tools of MCP servers |
| MCP | The Model Context Protocol, the language a harness and a server speak |
| server | A local MCP server: a program on this PC that a harness starts and that offers tools |
| entry | What a harness has stored about one server under one name |
| approval | The harness runs the server's tools without asking first |
| session | One conversation in a harness. Some harnesses call it a thread |
| caller | Whoever runs RegisterAI: a person, a script or an installer |

The examples use a server `demo` in `C:\Apps\Demo`, which does not exist, and write
`registerai` for the program. That works when its folder is on your PATH. Otherwise write
`.\RegisterAI.exe` in its own folder, or its full path.
