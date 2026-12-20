#!/usr/bin/env python3
"""Runs the saved-format checks against one planted defect at a time and records which checks caught it.

    python3 tools/compat/mutations/run.py <repo> <spec> <results.tsv> [mutant ids...]

<repo> is a clean checkout (a worktree you can spare): each mutant edits one add-on file, rebuilds the tests, runs the
checked classes, and puts the file back with `git checkout`. The run starts with an unmutated control that must pass,
and stops if the add-on folder is not clean afterwards. Results already in <results.tsv> are skipped, so a run can be
resumed. Spec format: see conditional-lists.spec.
"""
import os
import re
import subprocess
import sys
import time

CLASSES = [
    "GodotEnhancedInput.Tests.Compatibility.ConditionalStorageTests",
    "GodotEnhancedInput.Tests.Compatibility.ReleasedCompatibilityTests",
]
ADDON = "addons/godot_enhanced_input"
ENV = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", TESTINGPLATFORM_TELEMETRY_OPTOUT="1")


def unescape(text):
    return text.replace("\\n", "\n").replace("\\|", "|")


def load(spec):
    mutants = []
    for raw in open(spec, encoding="utf-8"):
        raw = raw.rstrip("\n")
        if not raw.strip() or raw.startswith("#"):
            continue
        parts = re.split(r"(?<!\\)\|", raw)
        if len(parts) != 6:
            sys.exit(f"bad spec line: {raw}")
        mid, prop, defect, rel, orig, repl = parts
        mutants.append((mid, prop, defect, rel, unescape(orig), unescape(repl)))
    return mutants


def run_checks(repo):
    """Builds and runs the checked classes; returns (status, failed test names by class)."""
    build = subprocess.run(["dotnet", "build", "GodotEnhancedInput.Tests", "-nologo", "-v:q"], cwd=repo, env=ENV,
                           capture_output=True, text=True, timeout=900)
    if build.returncode != 0:
        errors = [line.strip() for line in build.stdout.splitlines() if " error " in line]
        return "COMPILE-ERROR", {"build": errors[:2]}
    args = ["timeout", "600", "xvfb-run", "--auto-servernum", "dotnet", "run", "--project", "GodotEnhancedInput.Tests",
            "--no-build", "--"]
    for name in CLASSES:
        args += ["--filter-class", name]
    test = subprocess.run(args, cwd=repo, env=ENV, capture_output=True, text=True, timeout=900)
    out = test.stdout + test.stderr
    failed = re.search(r"^\s*failed: (\d+)", out, re.M)
    total = re.search(r"^\s*total: (\d+)", out, re.M)
    if test.returncode == 124 or not total:
        return f"NO-RESULT rc={test.returncode}", {"run": [out[-300:].replace("\n", " ")]}
    names = re.findall(r"^failed (\S+?)(?:\(| \()", out, re.M)
    by_class = {}
    for name in names:
        cls = name.rsplit(".", 1)[0].rsplit(".", 1)[-1]
        by_class.setdefault(cls, []).append(name.rsplit(".", 1)[-1])
    return ("CAUGHT" if int(failed.group(1)) > 0 else "SURVIVED") + f" {failed.group(1)}/{total.group(1)}", by_class


def addon_clean(repo):
    return subprocess.run(["git", "status", "--porcelain", "--", ADDON], cwd=repo, capture_output=True,
                          text=True).stdout.strip() == ""


def main():
    repo, spec, results = os.path.abspath(sys.argv[1]), sys.argv[2], sys.argv[3]
    only = set(sys.argv[4:])
    done = set()
    if os.path.exists(results):
        done = {line.split("\t")[0] for line in open(results, encoding="utf-8")}
    if not addon_clean(repo):
        sys.exit("the add-on folder has local changes; use a clean checkout")
    mutants = [("control", "-", "no change", "", "", "")] + load(spec)
    for mid, prop, defect, rel, orig, repl in mutants:
        if (only and mid not in only and mid != "control") or mid in done:
            continue
        started = time.time()
        path = os.path.join(repo, ADDON, rel) if rel else None
        try:
            if path:
                text = open(path, encoding="utf-8").read()
                if text.count(orig) != 1:
                    status, detail = "SPEC-MISMATCH", {"spec": [f"found {text.count(orig)} times"]}
                else:
                    open(path, "w", encoding="utf-8").write(text.replace(orig, repl, 1))
                    status, detail = run_checks(repo)
            else:
                status, detail = run_checks(repo)
        finally:
            if path:
                subprocess.run(["git", "checkout", "--", path], cwd=repo, check=True)
        caught_by = "; ".join(f"{cls}: {', '.join(sorted(set(tests)))}" for cls, tests in sorted(detail.items()))
        line = f"{mid}\t{prop}\t{defect}\t{status}\t{caught_by}\t{int(time.time() - started)}s\n"
        with open(results, "a", encoding="utf-8") as f:
            f.write(line)
        print(line, end="", flush=True)
        if mid == "control" and not status.startswith("SURVIVED"):
            sys.exit("the unmutated control failed; fix that first")
        if not addon_clean(repo):
            sys.exit(f"the add-on folder is not clean after {mid}")


if __name__ == "__main__":
    main()
