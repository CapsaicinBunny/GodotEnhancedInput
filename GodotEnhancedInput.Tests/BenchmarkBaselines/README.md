# Committed benchmark baselines

Stored runtime-benchmark measurements of releases, kept in the repository because the workflow artifacts they come from
(`benchmark-runs-<os>-<tree>`) expire after 90 days. They are measurement data only: nothing here is a saved-format
compatibility fixture (those are in `Compatibility/Fixtures`), a test expectation or part of the plugin.

## Layout

```
<tag, or commit-<sha> for an untagged commit>/<runner>/run-<workflow run id>/
    measured.txt   the measured revision, runner and measurement configuration, as the run stored it
    machine.txt    the runner
    runs/          every result file (*.txt) and process log (*.log) of the run, per measurement mode:
                   shared/, isolated-latency/ and, for the full suite, tiering-disabled/
    provenance.txt where it came from: tag, workflow run, artifact name, id and digest, and the measured revision,
                   environment (OS, CPU, Godot engine package, Godot.NET.Sdk, .NET SDK), suite and fixture hashes
    SHA256SUMS     checksum of every other file
```

The files are byte for byte what the run uploaded (`.gitattributes` turns off line-ending conversion, Windows logs keep
their CRLF). Check a folder with `bash .github/scripts/benchmark-baseline-verify.sh <folder>`. The Lint workflow checks
every folder on each run.

## How they are used

`runtime-benchmarks.yml` compares with the stored measurement of a baseline revision (main, the latest release, or the
`baseline` input). It uses the unexpired artifact of exactly that code (the same git tree) when there is one, and
otherwise a folder here of the same tree and runner (`benchmark-baseline-select.sh`): of several, the one measured with
the same fixtures hash as the run, then the full suite, then the newest. It never uses another revision or another
runner in its place: without one, the report says the baseline has no stored results. A damaged folder fails the job.

These are **stored historical** comparisons: measured in another runner session, so they show that something may have
changed, not why. Use `controlled-benchmarks.yml` (both revisions on one runner, alternating) to attribute a change. A
baseline measured with other fixtures (`measured-fixtures`), another CPU, .NET SDK, Godot engine package or schema is
shown as not comparable, not compared.

## Adding a baseline

1. Run `archive-benchmark-baseline.yml` by hand with the run ids of successful Runtime benchmarks runs of the release
   (`gh workflow run archive-benchmark-baseline.yml -f runs="<id> <id>"`). It verifies each download against the digest
   GitHub recorded and checks that the measured commit has the tree the artifact is named after.
2. Download its `benchmark-baselines` artifact and unpack it here.
3. Commit it in a pull request. Never edit a folder: archive the run again instead.

## What is here

| Folder | Runs | Measured | Fixtures |
| --- | --- | --- | --- |
| `v1.0.0-alpha.5` | 49403295308 | at the release, full suite | alpha 5's own (`5807f95`) |
| `v1.0.0-alpha.5` | 50390710922, 50590249360 | later, full suite, main's fixtures of then copied in | `2b482e6` |
| `v1.0.0-alpha.5` | 50592089736, 50595858707 | later, fast suite, alpha 6 main's fixtures copied in (50595858707 also records the stress-test hash) | `035973b` |
| `v1.0.0-alpha.6` | 50589285573 | main at the release, full suite | `035973b` |
| `commit-08aa49e…` | 50584765283 | the release branch head, the same tree as alpha 6, full suite | `035973b` |
