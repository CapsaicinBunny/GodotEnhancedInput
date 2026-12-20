# Known defects

Reproducible evidence of defects that are known, filed and deferred (Step 8, owner decision 2). Each test here:

- states the expected behavior of an approved contract (a documentation page, an API comment or an owner decision,
  named in its comment) and fails today because the code does not keep it;
- names its GitHub issue in a `[Trait("KnownDefect", "#NNN")]`;
- is explicit-only (`[Fact(Explicit = true)]`), so the default suite never runs it and never counts it as passing.

Run them on their own, and report their results apart from the correctness suite:

```
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --explicit only --filter-namespace "GodotEnhancedInput.Tests.KnownDefects"
```

Every one is expected to fail. One that passes means its defect is fixed or the test no longer reproduces it:
investigate, and promote it into the ordinary regression suite when appropriate (dropping `Explicit` and moving it
beside the tests of its area), then close nothing here without the owner.

Never move an ordinary correctness test here to make the default suite green.
