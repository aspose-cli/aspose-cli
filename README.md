# Aspose CLI

Local-first automation of spreadsheets, PDFs, presentations and Word documents for people and
AI agents. `aspose-cli` provides a CLI; documents are processed on your machine. Windows x64 is the supported platform.

The CLI source is MIT-licensed and grants no rights to the commercial Aspose SDKs it runs on, which
have their own [license terms](https://about.aspose.com/legal/eula/); without a license they run
in evaluation mode, and every result of such a run says so.

## Quick start

```powershell
aspose-cli schema
aspose-cli skill list
aspose-cli skill install aspose-cli-platform --host codex
aspose-cli skill install aspose-cli-cells --host codex
```

The executable is the reference for what it supports: `schema` lists every product, command and
format and the id of every document that describes them, such as a command's options, a result's
JSON Schema, an object table, the resource budgets and every diagnostic code with its exit code;
`--help` describes each command. The Skill `aspose-cli-platform` teaches agents the rules every product shares,
and `aspose-cli-cells`, `aspose-cli-pdf`, `aspose-cli-slides` and `aspose-cli-words` teach each
product's workflows; `skill install` supports the `codex`, `claude-code` and `opencode` hosts, in the
project by default or for the user with `--user`.

## What you can rely on

- **Atomic edits.** `edit` applies one batch of operations: the result is staged and published,
  or nothing changes. `--in-place` replaces the input. No other command writes over one of its
  inputs.
- **Read-back.** An edit reports each operation as it reads it from the saved file, opened again.
- **A stable contract.** A command writes one JSON result to stdout or one JSON error to stderr,
  with a stable code and exit code; [Compatibility](#compatibility) says what stays stable.
- **Bounded work.** Inputs, rendering and extraction are held to the budgets that `schema`
  lists.
- **No network access.** A document never causes a network request, and each omitted resource
  is reported ([SECURITY.md](SECURITY.md#boundaries)).
- **Your fonts.** Commands whose output depends on fonts accept `--font-dir` to add local font
  directories to the system fonts.

## Compatibility

3.0 is a major version. Its contract replaces that of 2.x with no compatibility layer; a caller
written for 2.0 changes these:

- **A set of files goes into a new directory.** `render` of more than one page, slide or sheet
  (by default it renders every one), `pdf split`, the three `extract` commands,
  `pdf convert --to md` and `slides convert --to html5` write only into the directory `--out-dir`
  names, which must not exist yet. `--out` names one file: a render of several parts, or md or
  html5, through `--out` is `OPTION_INVALID`. Rendered images, md and html5 are named after the
  input. Split and extract no longer have `--overwrite`.
- **Omitted resources are a list.** `REMOTE_RESOURCES_BLOCKED` lists the resources in `resources`,
  each by the address the engine asked for, and their number in `count`; its message lists none.
  When the engine fails a PDF import of an HTML page, `details.notSupplied` lists the same
  addresses as strings, where it held `{reference, reason}` objects, and
  `details.notSuppliedCount` their number.
- **No content hashes in publication errors.** `OUTPUT_CONFLICT` and `INPUT_CHANGED` no longer
  carry `expectedSha256` and `actualSha256`, and a rollback's `targets[]` no longer has
  `contentVerified`. A staging directory that could not be removed is reported, by the new
  warning `STAGING_DIRECTORY_RETAINED` or in an error's `details.directory`.
- **The system's refusal is stated.** When the operating system refuses a file operation, the
  error holds the system's error and message in `details.os` (`license status` in
  `products[].os`), and the code names the step that was refused. Some codes change with it: an
  input in a folder the system will not show, and a read the system refuses while the engine
  loads the input for a reason other than a missing or locked file, are `FILE_ACCESS_DENIED`,
  where they were `FILE_NOT_FOUND` and `FILE_CORRUPT`; a device name such as CON given as a file
  reports what the system says of it, which depends on the Windows version; a target another
  process creates while the output is moved into place is `OUTPUT_EXISTS`, and another refusal of
  that move `OUTPUT_UNWRITABLE`, where both were `OUTPUT_PUBLICATION_FAILED`.
- **`slides render` takes no pixel width.** Its exact-width option is gone: `--dpi` sets the size
  of a raster image, as in the other products, and the result of a raster render always holds
  `dpi` and no longer `width`.

The 3.0 installer updates a 2.0 installation in place: run it as for a new installation, which
takes the choices given to it, or with `-Update`, which keeps the choices 2.0 was installed with.
It replaces the 2.0 files and, where it installs the Skills, each Skill folder that 2.0 installed
and that has not changed since; a Skill folder that has changed is left as it is, with a warning,
so it still describes 2.0. The configuration directory and the licenses in it stay. Neither 2.0
nor 3.0 updates a 1.x installation: uninstall 1.x first with the `install.ps1` it was installed
with (`-Uninstall`), which also removes the MCP server registrations a 1.x `-Mcp` install made,
then install 3.0.

From 1.0 the machine contract changes only by adding, except in a major version. The contract
is what a script or agent depends on: commands, options and positional arguments with their
defaults and accepted values; edit operation names and fields; result field names, types and
units; error codes, warning codes and exit codes; schema ids; the environment variables listed
below; the configuration and installation directories; and the Skill names.

A breaking change removes or renames any of these, changes its type or meaning, narrows the
input it accepts, or changes a default or an exit code; it happens only in a major version.
A minor or patch release may add commands, options, operations, optional input fields, result
fields, warning codes, error codes and enumeration values. Text is not part of the contract:
messages, help, Skill prose and the diagnostic output of `--verbose` can
change in any release.

A consumer must ignore result fields, warning codes and error codes it does not know. The result
schemas describe the current build; validate against them ignoring unknown properties.
`schemaVersion` in a result is the contract version: it increases only with a breaking change,
with the major version, never for an addition. It is independent of the CLI version: 1.x
published 2, in `v2` schema ids, 2.0 published 3, in `v3` schema ids, and 3.0 publishes 4, in `v4`
schema ids. The `schema` field names a schema by id; the id is not a URL to fetch, and
`aspose-cli schema <id>` prints that schema offline.

The environment variables in the contract are the license variables `ASPOSE_LICENSE_B64`,
`ASPOSE_LICENSE_PATH` and their per-product forms (the platform Skill's licensing reference), named without the
CLI prefix on purpose so that other Aspose tools can share them; `ASPOSE_CLI_CONFIG_DIR`; and the
variables that a command's `schema` document lists as the source of an option's value (now
`ASPOSE_CLI_MAX_INPUT_BYTES`, for `--max-input-bytes`). Any other `ASPOSE_CLI_*` variable is
internal.

Evaluation mode changes output as the Aspose SDKs decide; a result states it in its
`license.mode`, but the evaluation output itself is not covered. 3.0 has no experimental
features: everything it exposes is covered.

## Licensing

```powershell
aspose-cli license install Aspose.Total.lic
aspose-cli license status --output-format json
```

A license comes from `--license`, an environment variable, a `.aspose` directory in the working
directory or the licenses installed for the user; the platform Skill's licensing reference gives the order. An
invalid configured license is an error, not a silent fall back to evaluation.
`--license-mode evaluation` runs one command in evaluation mode without reading any of these
sources, for checking what evaluation output looks like.

## Install

```powershell
powershell -ExecutionPolicy ByPass -c "irm https://github.com/aspose-cli/aspose-cli/releases/latest/download/install.ps1 | iex"
```

The installer downloads the latest [release](https://github.com/aspose-cli/aspose-cli/releases),
verifies it ([SECURITY.md](SECURITY.md#releases)), then installs per user into
`%LOCALAPPDATA%\Aspose\CLI` in one transaction. It adds the directory to the user PATH, installs
the Agent Skills for the Codex, Claude Code and OpenCode setups it finds, and offers to install a
license. Agents that run
commands need nothing more: the Skills teach them the CLI. To install without
downloading, run `install.ps1` from an extracted release archive.

Slides rendering needs the [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe),
which the package does not carry. Without it, Slides commands that need its native drawing library
fail.

Switches apply to `install.ps1` run from an extracted archive, or to the downloaded script, as in
`& ([scriptblock]::Create((irm <install.ps1 URL>))) -SkipPath`:

| Switch | Effect |
| --- | --- |
| `-InstallDirectory <path>` | Install somewhere other than `%LOCALAPPDATA%\Aspose\CLI`. An install directory it creates is open only to you, SYSTEM and the administrators; parent folders it creates can be read by other users but not changed. An existing directory keeps its access rules, with a warning if other accounts can write to the install directory, since they could replace the executable. |
| `-SkipPath`, `-SkipSkills` | Leave PATH or the Skills alone. |
| `-SkillsRoot <path>` | Install the Skills into this directory instead of the detected hosts. |
| `-LicensePath <file>`, `-LicenseProduct <id>` | Install a license, optionally for one product. |
| `-SkipLicensePrompt` | Do not ask for a license. |
| `-Update` | Replace an installation, keeping the choices it was made with. |
| `-Uninstall` [`-RemoveConfiguration`] | Remove the installation, its PATH entry and Skills, and optionally the configuration. |
| `-PackageRoot <path>` | Install from an extracted package elsewhere. |

Configuration lives in `%APPDATA%\aspose-cli`, or in the absolute directory named by
`ASPOSE_CLI_CONFIG_DIR`. To uninstall:

```powershell
powershell -NoProfile -ExecutionPolicy ByPass -File "$env:LOCALAPPDATA\Aspose\CLI\install.ps1" -Uninstall
```

## Development

[CONTRIBUTING.md](CONTRIBUTING.md) covers building, testing and pull requests;
[AGENTS.md](AGENTS.md) holds the architecture rules; [SECURITY.md](SECURITY.md) explains how to
report a vulnerability.
