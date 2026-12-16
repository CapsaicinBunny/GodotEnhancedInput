using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The stable diagnostic codes: every validator rule has one, the text form is GEI and the number, and a refused call at
/// run time is reported as data (InputDiagnosticCodes.Reported) with its code, not only as a log line.
/// </summary>
[Collection("Godot")]
public sealed class DiagnosticCodeTests
{
    [Fact]
    public void EveryValidatorRule_HasAStableCode()
    {
        foreach (var rule in IssueRules.All)
        {
            var code = InputDiagnosticCodes.OfRule(rule);
            Assert.NotEqual(InputDiagnosticCode.None, code);
            Assert.InRange((int)code, 1000, 1999);
            Assert.Equal(rule, InputDiagnosticCodes.Rule(code));
        }
        Assert.Equal("GEI1006", InputDiagnosticCodes.Text(InputDiagnosticCode.SharedRebindId));
        Assert.Equal("shared-rebind-id", IssueRules.SharedRebindId);
        Assert.Equal("Shared rebind id", IssueRules.TitleOf(IssueRules.SharedRebindId));
        Assert.Equal("made-up", IssueRules.TitleOf("made-up"));
        Assert.Equal(InputDiagnosticCode.None, InputDiagnosticCodes.OfRule("made-up"));
        Assert.Equal("", InputDiagnosticCodes.Text(InputDiagnosticCode.None));
    }

    // The numbering InputDiagnosticCode documents: 1000s validation, 2000s run time, a new area takes the next free
    // thousand, a code is added at the end of its range. So the areas are 1, 2, 3… with no gap, and each area's codes
    // are x001, x002… with no gap: GEI7777 or GEI2050 after GEI2005 is a typo, not a new area. The generator's check
    // only guards duplicates and removals (found by the API and metadata foundations audit).
    [Fact]
    public void CodesAreNumberedInTheirAreas_WithoutGaps()
    {
        var codes = Enum.GetValues<InputDiagnosticCode>().Where(c => c != InputDiagnosticCode.None).Select(c => (int)c).Order().ToList();
        var areas = codes.GroupBy(c => c / 1000).OrderBy(g => g.Key).ToList();
        Assert.Equal(Enumerable.Range(1, areas.Count), areas.Select(a => a.Key));
        foreach (var area in areas)
            Assert.Equal(Enumerable.Range(area.Key * 1000 + 1, area.Count()), area);
    }

    [Fact]
    public void AValidatorIssue_CarriesItsCode()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("Game", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.Space));
        context.Bindings[0].Rebindable("same");
        context.Bindings[1].Rebindable("same");
        var issues = BindingValidator.Validate(new[] { context });
        Assert.All(issues, i => Assert.NotEqual(InputDiagnosticCode.None, i.Code));
        var shared = Assert.Single(issues, i => i.Rule == IssueRules.SharedRebindId);
        Assert.Equal(InputDiagnosticCode.SharedRebindId, shared.Code);
        Assert.Equal("GEI1006", shared.CodeText);
    }

    [Fact]
    public void ARefusedScriptCall_IsReportedWithItsCode()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var seen = new List<InputDiagnostic>();
        void Seen(InputDiagnostic d) => seen.Add(d);
        InputDiagnosticCodes.Reported += Seen;
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(Make.Action("jump"), Key.Space)));

            Assert.False(user.was_pressed("nothing"));
            var unknown = Assert.Single(seen);
            Assert.Equal(InputDiagnosticCode.UnknownAction, unknown.Code);
            Assert.Equal("GEI2001", unknown.CodeText);
            Assert.Equal("nothing", unknown.Action);
            Assert.Equal("was_pressed", unknown.Method);
            Assert.EndsWith("(GEI2001)", unknown.ToString());

            seen.Clear();
            Assert.Null(user.push_context("no_such_context"));
            Assert.Contains(seen, d => d.Code is InputDiagnosticCode.UnknownContext or InputDiagnosticCode.InvalidArgument);

            // A handler that throws does not change the call.
            seen.Clear();
            void Throws(InputDiagnostic _) => throw new InvalidOperationException("handler");
            InputDiagnosticCodes.Reported += Throws;
            try { Assert.False(user.was_pressed("nothing")); }
            finally { InputDiagnosticCodes.Reported -= Throws; }
            Assert.Single(seen);

            user.Close();
            seen.Clear();
            Assert.False(user.clear_input());
            Assert.Equal(InputDiagnosticCode.Closed, Assert.Single(seen).Code);
            Assert.Same(user, seen[0].User);
        }
        finally
        {
            InputDiagnosticCodes.Reported -= Seen;
            host.Free();
        }
    }
}
