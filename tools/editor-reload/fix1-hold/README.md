# Fix 1 (bff9b48) on hold (#180)

This branch keeps PR 185's head as reviewed (4ee6767): fix 1 (release throwaway `InputSource` objects), fix 2
(debugger plugin disposal), the ScriptRetention Variant release and the diagnosis tooling. PR 185 reverted fix 1 by
the owner's decision of 12-20 (option B); this branch is where fix 1 waits.

Why it is on hold (reproduced in editor sessions, Linux, headless):
- Short session "check toggle rebuild check", then quit: crash while quitting main 0/6, fix 1 4/6 (9/9 earlier), all
  three corrections 4/6. Windows: 0 crashes at quit in all completed sessions.
- Core dumps (dotnet-dump): the .NET finalizer thread releases the last reference to a CSharpScript after Godot's C#
  layer is gone. With the ScriptRetention Variants released, the remaining holders are empty typed arrays matching
  Godot's generated, editor-only property defaults (source-derived). Fix 1 leaves less garbage, which makes that
  release land after shutdown more often (hypothesis; a 3,000-object diagnostic control hid it 0/4).

What it fixes (reproduced, Windows editor, toggle-first): reload aborts main 3/8, fix 1 0/8.

Known defect in fix 1 (reproduced with `depth-audit-scratch-test.patch`): `InputSourcePath.ReleaseTemporary` stops
descending at depth 9 (`MaxCompositeDepth + 1`), so a refused temporary tree nested L >= 10 deep leaves L - 8 sources
undisposed (10, 11, 12, 20, 31 levels: 2, 3, 4, 12, 23). The parser builds such trees for refused over-deep paths
before its 64-level nesting limit. The existing test stops exactly at depth 9.

Evidence (project files): issue180/fix-verify/linux-shutdown/ (FINDINGS.md, crash dumps), issue180/fix-verify/candidate/.
