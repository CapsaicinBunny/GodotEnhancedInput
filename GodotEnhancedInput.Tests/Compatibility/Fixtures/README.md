# Compatibility fixtures

Files the plugin's own code saved, which every test run loads with the current code
(`ReleasedCompatibilityTests`, `SavedJsonFixtureTests`). Each folder holds `source.txt` (what wrote it and when) and
`SHA256SUMS` (every file's checksum, checked by the tests). No folder is ever edited or written over.

- `current-format/`: the reviewed fixtures of the formats as they are now, captured from a committed revision with
  `tools/compat/capture-fixtures.sh --current-format`. It changes only in an approved format-change commit, which
  removes the folder and captures it again.
- `<version>/`, from 1.0.0-rc.1 on: what that release's own code saved (`tools/compat/capture-fixtures.sh v<version>`;
  the release workflow uploads it as the `compat-fixtures-<version>` artifact). Every released version keeps its folder.

Files saved by pre-release versions (alphas, betas) are not kept compatible, so there are no version folders before
rc.1.

What each folder holds:

- `schema.txt`: the saved schema (every stored property, its type and default) of the code that captured it.
- `resources/`, `scenes/`: one file per saved resource and node type, every stored property set; `values.txt` lists
  the values.
- `scenarios/`: resources as a game puts them together (a configuration with contexts, bindings, actions of every
  value kind, nested sources, modifiers, triggers and a sequence), each with its whole tree of values (`<name>.txt`).
- `json/`: the readable JSON formats (profile, recording, touch layout, profiler trace), which must load and write
  back unchanged while their format number is unchanged, and the formats only written (input capture, diagnostics
  report), which must equal what the current code writes from the same input while their number is unchanged.

Hand-written damaged files are in `../MalformedJson`, with the outcome each must have in `expected.tsv`.
