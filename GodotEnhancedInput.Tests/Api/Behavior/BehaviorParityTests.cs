using System.Reflection;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

/// <summary>
/// Behavioral parity of C# and GDScript (docs/gdscript.md): every row of <see cref="BehaviorCases"/> does one
/// operation from C# in one world and from a GDScript compiled at run time in another world built the same way, and
/// the two must agree on:
/// <list type="bullet">
/// <item>what the call returns (compared through <see cref="Describe"/>; a C# method returning nothing returns null to
/// the script);</item>
/// <item>what it changed (the host's state text, and the row's own Observe);</item>
/// <item>every Godot signal the world's objects raised, in order, with their arguments;</item>
/// <item>how it fails: where C# throws, the script gets the neutral value (null, false, 0, "", an empty collection, or
/// the row's Neutral) and a "[GodotEnhancedInput] …" error naming the method, and nothing else changes; where C# does
/// not throw, the script reports no error. An exception escaping into GDScript always fails.</item>
/// </list>
/// <see cref="BehaviorCoverageTests"/> makes every snake_case member of the plugin have a row.
/// </summary>
[Collection("Godot")]
public sealed class BehaviorParityTests
{
    public static TheoryData<string> Rows()
    {
        var data = new TheoryData<string>();
        foreach (var row in BehaviorCases.All) data.Add(row.Name);
        return data;
    }

    private sealed record Side(string Result, Variant.Type ResultType, bool IsNeutral, string Threw, List<EngineErrorLog.Entry> Errors,
                               string State, string Observed, string Signals);

    [Theory]
    [MemberData(nameof(Rows))]
    public void Row(string name)
    {
        var row = BehaviorCases.All.Single(r => r.Name == name);
        List<string> problems;
        try { problems = Compare(row); }
        catch (Exception e) { problems = new List<string> { $"the row threw {e.GetType().Name}: {e.Message}" }; }
        var kinds = string.Join(",", problems.Select(KindOf).Distinct().Order(StringComparer.Ordinal));
        if (System.Environment.GetEnvironmentVariable("GEI_PARITY_OUT") is { Length: > 0 } dump && problems.Count > 0)
            lock (DumpLock) File.AppendAllText(dump, $"{row.Name}\t{kinds}\n");
        if (KnownDifferences.Value.TryGetValue(row.Name, out var known))
        {
            // A recorded audit finding (Api/Behavior/KnownDifferences.tsv): the row runs, and must still differ in the
            // recorded ways. Once it agrees, or differs otherwise, the finding is resolved or changed: update the file.
            Assert.True(kinds == known.Kinds, $"{row.Name}: recorded as a known difference ({known.Class}: {known.Reason}) differing by "
                + $"[{known.Kinds}], now by [{kinds}]:\n" + string.Join("\n", problems));
            return;
        }
        Assert.True(problems.Count == 0, $"{row.Name} ({string.Join(", ", row.Covers)}):\n" + string.Join("\n", problems));
    }

    private static readonly object DumpLock = new();

    /// <summary>What kind of difference a problem from <see cref="Compare"/> is.</summary>
    internal static string KindOf(string problem) => problem switch
    {
        _ when problem.StartsWith("an exception escaped", StringComparison.Ordinal) => "escaped",
        _ when problem.StartsWith("the script hit an engine or script error", StringComparison.Ordinal) => "engine-error",
        _ when problem.StartsWith("C# threw", StringComparison.Ordinal) && problem.Contains("not a neutral value", StringComparison.Ordinal) => "not-neutral",
        _ when problem.StartsWith("C# threw", StringComparison.Ordinal) => "error-name",
        _ when problem.StartsWith("C# succeeded, but the script reported", StringComparison.Ordinal) => "script-refused",
        _ when problem.StartsWith("returned:", StringComparison.Ordinal) => "returned",
        _ when problem.StartsWith("the host's state", StringComparison.Ordinal) => "state",
        _ when problem.StartsWith("observed:", StringComparison.Ordinal) => "observed",
        _ when problem.StartsWith("signals:", StringComparison.Ordinal) => "signals",
        _ when problem.StartsWith("the row threw", StringComparison.Ordinal) => "row-threw",
        _ => "other",
    };

    internal sealed record Known(string Class, string Kinds, string Reason);

    /// <summary>
    /// The Step 4 audit of the rows that differ (row, class, kinds of difference, reason), from KnownDifferences.tsv and
    /// UnapprovedApiRows.tsv (see <see cref="ParityCategoryTests"/> for the categories). Classes: U1/U2, the row needs
    /// an API the owner has not approved (it covers one, or sets up through one); B1, a script-boundary check the owner
    /// approved (the script refuses what C# accepts); S3, Godot has no null String; A1, a documented script contract that
    /// differs from C#'s on purpose. None is fixed by changing the API (G4, a C# defect, was fixed in C# by the owner's
    /// decision, and its rows left the list).
    /// </summary>
    internal static readonly Lazy<Dictionary<string, Known>> KnownDifferences = new(() =>
        KnownIn(KnownDifferencesFile).Concat(KnownIn(UnapprovedRowsFile))
            .ToDictionary(r => r.Row, r => r.Known, StringComparer.Ordinal));   // a row listed in both files throws

    /// <summary>The findings about the approved API (parity categories 2 to 5).</summary>
    internal const string KnownDifferencesFile = "KnownDifferences.tsv";

    /// <summary>The rows that need an API the owner has not approved (parity category 6), kept apart.</summary>
    internal const string UnapprovedRowsFile = "UnapprovedApiRows.tsv";

    internal static IEnumerable<(string Row, Known Known)> KnownIn(string file) =>
        File.ReadAllLines(Path.Combine(PublicApiTests.SnapshotDirectory, "Behavior", file))
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t'))
            .Select(f => (f[0], new Known(f[1], f[2], f[3])));

    // The runner itself: rows that differ in each way it checks must be told apart.
    [Fact]
    public void TheRunner_SeesEachKindOfDifference()
    {
        static void Pressed(ParityWorld w) => w.Press(w.User, Key.Space, true);
        var differentResult = Case.Same("InputUser.was_pressed", "x", w => w.User.WasPressed(w.Jump), "return w.user.was_released(w.jump)", Pressed);
        var differentState = Case.Same("InputUser.was_pressed", "x", w => w.User.WasPressed(w.Jump),
            "w.user.push_context(w.menu)\nreturn w.user.was_pressed(w.jump)", Pressed);
        var differentSignal = Case.Same("InputUser.was_pressed", "x", w => w.User.WasPressed(w.Jump),
            "w.user.set_name(\"p9\")\nw.user.close()\nreturn true", Pressed);
        var csThrowsGdAnswers = Case.Same("InputUser.was_pressed", "x", w => throw new ArgumentException("no"), "return w.user.was_pressed(w.jump)", Pressed);
        var escaped = Case.Same("InputUser.was_pressed", "x", w => true, "return w.user.call(\"WasPressed\", 42)", Pressed);
        Assert.Contains(Compare(differentResult), p => p.StartsWith("returned"));
        Assert.Contains(Compare(differentState), p => p.StartsWith("the host's state"));
        Assert.Contains(Compare(differentSignal), p => p.StartsWith("signals"));
        Assert.Contains(Compare(csThrowsGdAnswers), p => p.Contains("not a neutral value"));
        Assert.NotEmpty(Compare(escaped));
        Assert.Empty(Compare(Case.Same("InputUser.was_pressed", "x", w => w.User.WasPressed(w.Jump), "return w.user.was_pressed(w.jump)", Pressed)));
    }

    internal static List<string> Compare(BehaviorCase row)
    {
        var cs = Run(row, gd: false);
        var gd = Run(row, gd: true);
        var problems = new List<string>();

        var escaped = gd.Errors.Where(GdscriptValidationTests.IsEscapedException).ToList();
        if (escaped.Count > 0) problems.Add("an exception escaped into GDScript: " + First(escaped[0].Message));
        foreach (var e in gd.Errors.Where(e => e.ErrorType == 2 || !e.Message.Contains("[GodotEnhancedInput]")).Except(escaped))
            problems.Add("the script hit an engine or script error: " + First(e.Message));

        if (cs.Threw != null)
        {
            bool neutral = row.Neutral != null ? gd.Result == Describe.Of(row.Neutral) : gd.IsNeutral;
            if (!neutral) problems.Add($"C# threw {cs.Threw}, but the script got {gd.Result}, not a neutral value");
            var methods = row.Covers.Select(c => c[(c.IndexOf('.') + 1)..]).ToList();
            // The report starts with the method the script called: "[GodotEnhancedInput] method: …", "… method on <user>: …"
            // or "… tester.method: …", never just a mention of the name somewhere in the text.
            if (!gd.Errors.Any(e => methods.Any(m => System.Text.RegularExpressions.Regex.IsMatch(e.Message,
                    $@"\[GodotEnhancedInput\] (\w+\.)?{m}(:| on )"))))
                problems.Add($"C# threw {cs.Threw}, but the script got no error naming {string.Join(" or ", methods)}"
                             + (gd.Errors.Count > 0 ? $" (it got: {string.Join(" | ", gd.Errors.Select(e => First(e.Message)))})" : ""));
        }
        else
        {
            if (gd.Errors.Count > 0 && cs.Errors.Count == 0)
                problems.Add("C# succeeded, but the script reported: " + string.Join(" | ", gd.Errors.Select(e => First(e.Message))));
            if (cs.Result != gd.Result) problems.Add($"returned: C# {cs.Result}, GDScript {gd.Result}");
        }
        if (cs.State != gd.State) problems.Add("the host's state differs:\nC#:\n" + cs.State + "\nGDScript:\n" + gd.State);
        if (cs.Observed != gd.Observed) problems.Add($"observed: C# {cs.Observed}, GDScript {gd.Observed}");
        if (cs.Signals != gd.Signals) problems.Add($"signals: C# {cs.Signals}, GDScript {gd.Signals}");
        return problems;
    }

    private static Side Run(BehaviorCase row, bool gd)
    {
        ParityWorld.DeleteScratch();
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var w = new ParityWorld();
        try
        {
            row.Arrange?.Invoke(w);
            using var tap = Tap(w);
            log.Clear();
            string result, threw = null;
            Variant.Type type = Variant.Type.Nil;
            bool neutral = false;
            if (gd)
            {
                using var script = Script(row);
                using var value = script.Call("run", w.Objects);
                result = Describe.Of(value);
                type = value.VariantType;
                neutral = IsNeutral(value);
            }
            else
            {
                try
                {
                    var value = row.CSharp(w);
                    result = ReferenceEquals(value, Case.Void) ? "null" : Describe.Of(value);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or ObjectDisposedException
                                              or KeyNotFoundException or NotSupportedException or IOException or FormatException)
                {
                    threw = e.GetType().Name + ": " + First(e.Message);
                    result = "throws";
                }
            }
            var errors = log.Entries.Where(e => e.OnMainThread && e.ErrorType is 0 or 2).ToList();
            string state = Describe.Of(w.Host.DescribeState(false));
            string observed = row.Observe == null ? "" : Describe.Of(row.Observe(w));
            using var tapLog = tap.Get("log");   // this read's own copy of the tap's log
            string signals = Describe.Of(tapLog);
            return new Side(result, type, neutral, threw, errors, state, observed, signals);
        }
        finally
        {
            OS.RemoveLogger(log);
            w.Dispose();
        }
    }

    // The tap connects to the signals of every object the world names, after the row's Arrange.
    private static RefCounted Tap(ParityWorld w)
    {
        var script = new GDScript { SourceCode = SignalTap.Source };
        Assert.Equal(Error.Ok, script.Reload());
        var tap = new RefCounted();
        tap.SetScript(script);
        foreach (var (key, value) in w.Objects)
        {
            // The enumerator's key and value are this loop's own copies; the objects they name stay the world's.
            using (key)
            using (value)
                if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is { } o and not Resource and not InputDeviceInfo)
                    TapOne(tap, key.AsString(), o);
        }
        foreach (var user in new[] { ("user", w.User), ("other", w.Other) })
            foreach (var feature in Features(user.Item2))
                TapOne(tap, $"{user.Item1}.{feature.Name}", feature.Value);
        return tap;
    }

    // The argument and result Variants are this call's own and are released here, not left to the .NET finalizer;
    // the target object is borrowed and stays with its owner.
    private static void TapOne(RefCounted tap, string name, GodotObject target)
    {
        using Variant nameArg = name;
        using Variant targetArg = target;
        using var result = tap.Call("tap", nameArg, targetArg);
    }

    // A user's feature objects (control_schemes, layouts…): the snake_case properties of InputUser that are objects.
    private static IEnumerable<(string Name, GodotObject Value)> Features(InputUser user)
        => GdscriptValidationTests.SnakeCaseProperties(typeof(InputUser))
            .Where(p => typeof(GodotObject).IsAssignableFrom(p.PropertyType) && p.PropertyType != typeof(InputFrame))
            .Select(p => (p.Name, (GodotObject)p.GetValue(user)))
            .Where(f => f.Item2 != null);

    private static RefCounted Script(BehaviorCase row)
    {
        var source = new StringBuilder("extends RefCounted\n\nfunc run(w: Dictionary):\n");
        foreach (var line in row.Gd.Replace("\r", "").Split('\n'))
            source.Append('\t').Append(line).Append('\n');
        var script = new GDScript { SourceCode = source.ToString() };
        Assert.True(script.Reload() == Error.Ok, $"{row.Name}: the GDScript did not compile:\n{source}");
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    internal static bool IsNeutral(Variant v) => v.VariantType switch
    {
        Variant.Type.Nil => true,
        Variant.Type.Bool => !v.AsBool(),
        Variant.Type.Int => v.AsInt64() == 0,
        Variant.Type.Float => v.AsDouble() == 0,
        Variant.Type.String or Variant.Type.StringName => v.AsString().Length == 0,
        Variant.Type.Array => v.AsGodotArray().Count == 0,
        Variant.Type.Dictionary => v.AsGodotDictionary().Count == 0,
        Variant.Type.Object => v.AsGodotObject() == null,
        Variant.Type.Vector2 => v.AsVector2() == Vector2.Zero,
        Variant.Type.Vector3 => v.AsVector3() == Vector3.Zero,
        Variant.Type.Vector4 => v.AsVector4() == Vector4.Zero,
        _ => false,
    };

    private static string First(string message) => message.Split('\n')[0];
}

/// <summary>
/// Every snake_case member GDScript can call has a behavioral row (<see cref="BehaviorCases"/>), and every row names
/// members that exist and that its script calls. A method added to one side only fails here.
/// </summary>
[Collection("Godot")]
public sealed class BehaviorCoverageTests
{
    /// <summary>
    /// Members with no row, each with why. Only what a row cannot compare belongs here (an editor-only form, a call
    /// whose effect is a frame drawn on screen); everything else gets a row.
    /// </summary>
    internal static readonly Dictionary<string, string> NoRow = new()
    {
    };

    internal static IEnumerable<string> Members()
    {
        foreach (var type in GdscriptValidationTests.GdscriptTypes())
        {
            foreach (var m in GdscriptValidationTests.SnakeCase(type)) yield return $"{m.DeclaringType!.Name}.{m.Name}";
            foreach (var p in GdscriptValidationTests.SnakeCaseProperties(type)) yield return $"{p.DeclaringType!.Name}.{p.Name}";
        }
    }

    [Fact]
    public void EverySnakeCaseMember_HasABehaviorRow()
    {
        var covered = BehaviorCases.All.SelectMany(r => r.Covers).ToHashSet();
        var missing = Members().Distinct().Where(m => !covered.Contains(m) && !NoRow.ContainsKey(m)).OrderBy(m => m, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} snake_case members have no behavior row:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void EveryRow_NamesMembersThatExist_AndItsScriptCallsThem()
    {
        var members = Members().ToHashSet();
        var problems = new List<string>();
        foreach (var row in BehaviorCases.All)
            foreach (var c in row.Covers)
            {
                // A row for an API the owner has not approved is a recorded finding (class U1): it is kept and runs.
                if (!members.Contains(c) && !(BehaviorParityTests.KnownDifferences.Value.TryGetValue(row.Name, out var k) && k.Class == "U1"))
                    problems.Add($"{row.Name}: {c} is not a snake_case member");
                var member = c[(c.IndexOf('.') + 1)..];
                if (!System.Text.RegularExpressions.Regex.IsMatch(row.Gd, $@"\b{member}\b")) problems.Add($"{row.Name}: its script does not call {member}");
            }
        foreach (var key in NoRow.Keys)
            if (!members.Contains(key)) problems.Add($"NoRow names {key}, which is not a snake_case member");
        Assert.Empty(problems);
    }

    [Fact]
    public void EveryKnownDifference_IsARow()
    {
        var names = BehaviorCases.All.Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(BehaviorParityTests.KnownDifferences.Value.Keys, k => !names.Contains(k));
    }

    [Fact]
    public void RowNames_AreUnique()
    {
        var dupes = BehaviorCases.All.GroupBy(r => r.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }
}
