using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

/// <summary>
/// The parity harness's expected dictionaries (<see cref="ApprovedSchema"/>) against the approved schema as documented:
/// each projection's keys, nested lists' keys included, must be exactly the keys the "Dictionaries" table of
/// docs/gdscript.md gives for it, and the fields with a documented form (a String enum, int flags, "" for no string) must
/// have it. The table is read from the file, so the expectation and the documentation cannot drift apart.
/// </summary>
[Collection("Godot")]
public sealed class ApprovedSchemaTests
{
    private static readonly Dictionary<string, (string[] Keys, Dictionary<string, string[]> Nested)> Table = ReadTable();

    private static Dictionary<string, (string[], Dictionary<string, string[]>)> ReadTable()
    {
        var docs = File.ReadAllText(Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "gdscript.md"));
        var section = docs[docs.IndexOf("## Dictionaries", StringComparison.Ordinal)..];
        int next = section.IndexOf("\n#", 5, StringComparison.Ordinal);
        if (next > 0) section = section[..next];
        var rows = new Dictionary<string, (string[], Dictionary<string, string[]>)>();
        foreach (var line in section.Split('\n').Where(l => l.StartsWith("| ", StringComparison.Ordinal) && !l.StartsWith("| Dictionary", StringComparison.Ordinal)))
        {
            var cells = line.Split('|');
            var name = Regex.Replace(cells[1], @"\(.*\)", "").Trim();
            var keys = new List<string>();
            var nested = new Dictionary<string, string[]>();
            foreach (var item in TopLevel(cells[2]))
            {
                var key = Regex.Match(item, "`([a-z_0-9]+)`");
                if (!key.Success || item.TrimStart().StartsWith("and its own", StringComparison.Ordinal)) continue;
                keys.Add(key.Groups[1].Value);
                var each = Regex.Match(item, @"\(each (.*)\)");
                if (each.Success) nested[key.Groups[1].Value] = Regex.Matches(each.Groups[1].Value, "`([a-z_0-9]+)`").Select(m => m.Groups[1].Value).ToArray();
            }
            rows[name] = (keys.ToArray(), nested);
        }
        return rows;
    }

    // The cell's comma-separated items, not splitting inside parentheses.
    private static IEnumerable<string> TopLevel(string cell)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '(') depth++;
            else if (cell[i] == ')') depth--;
            else if (cell[i] == ',' && depth == 0)
            {
                yield return cell[start..i];
                start = i + 1;
            }
        }
        yield return cell[start..];
    }

    private static string[] Documented(string row, bool structured)
    {
        Assert.True(Table.ContainsKey(row), $"docs/gdscript.md has no Dictionaries row \"{row}\"; rows: {string.Join("; ", Table.Keys)}");
        var own = Table[row].Keys;
        return (structured ? Table["every structured value"].Keys.Concat(own) : own).Order(StringComparer.Ordinal).ToArray();
    }

    private static void Same(string row, bool structured, Dictionary<string, object> projected)
        => Assert.Equal(Documented(row, structured), projected.Keys.Order(StringComparer.Ordinal).ToArray());

    private static readonly InputSampleInfo Info = new(1_250_000, 7, 3);

    [Fact]
    public void EveryStructuredValue_HasTheDocumentedKeys()
    {
        Same("a value", true, ApprovedSchema.Value(ActionValue.From(ActionValueKind.Axis2D, new Vector4(0.5f, -0.25f, 0, 0))));
        Same("a pose", true, ApprovedSchema.Pose(ActionValue.Zero(ActionValueKind.Pose3D)));
        Same("a 2D pose", true, ApprovedSchema.Pose2D(ActionValue.Zero(ActionValueKind.Pose2D)));
        Same("a ray", true, ApprovedSchema.Ray(ActionValue.FromRay(new Vector3(1, 2, 3), Vector3.Forward, Info, hasOrigin: true)));
        Same("a touch", true, ApprovedSchema.Touch(ActionValue.Zero(ActionValueKind.TouchContact)));
        Same("a pen", true, ApprovedSchema.Pen(ActionValue.Zero(ActionValueKind.PenSample)));
        Same("a skeleton", true, ApprovedSchema.Skeleton(ActionValue.Zero(ActionValueKind.Skeleton)));
        Same("a custom value", true, ApprovedSchema.Custom(ActionValue.Zero(ActionValueKind.Custom)));
        Same("a sample", false, ApprovedSchema.Sample(default));
    }

    [Fact]
    public void Records_HaveTheDocumentedKeys_AndTheirDocumentedForms()
    {
        var jump = Make.Action("jump");
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var key = Make.Bind(jump, Key.Space, hold);
            key.RebindId = "jump_key";
            var fire = Make.Bind(Make.Action("fire"), Key.F);
            fire.RebindId = "fire_key";
            user.PushContext(Make.Context("C", key, fire));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 10; i++) host.Tick(Rig.Dt);

            var state = ApprovedSchema.State(user.GetState(jump));
            Same("an action's state", false, state);
            var logged = (Dictionary<string, object>)((List<object>)state["event_log"]).First();
            Assert.Equal(Table["an action's state"].Nested["event_log"].Order(StringComparer.Ordinal), logged.Keys.Order(StringComparer.Ordinal));
            Assert.IsType<string>(state["phase"]);
            Assert.IsType<string>(state["previous_phase"]);
            Assert.IsType<string>(state["end_reason"]);
            Assert.IsType<int>(state["events"]);
            Assert.IsType<string>(logged["event"]);
            Assert.IsType<string>(logged["end_reason"]);

            var progress = ApprovedSchema.Progress(user.GetTriggerProgress(jump).Single());
            Same("a trigger's progress", false, progress);
            Assert.Equal("Ongoing", progress["phase"]);

            var owner = ApprovedSchema.Owner(user.Ownership.Get(jump));
            Same("an explicit owner", false, owner);
            Assert.Equal("none", owner["kind"]);
            Assert.Equal("", owner["binding_id"]);

            Same("a prompt", false, ApprovedSchema.Prompt(user.Prompts.List(jump, InputDeviceKind.KeyboardMouse).Single()));
            Same("a rebind slot", false, ApprovedSchema.Slot(user.Rebinding.GetSlot("jump_key")));
            Same("a rebind conflict", false, ApprovedSchema.Conflict(user.Rebinding.FindConflicts("jump_key", InputSource.ForKey(Key.F)).Single()));
            var result = ApprovedSchema.Result(user.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F)));
            Same("a rebind result", false, result);
            Assert.Single((List<object>)result["conflicts"]);
        }
        finally { host.Free(); }

        var args = default(ActionEventArgs);
        var ev = ApprovedSchema.Event(args);
        Same("an event", false, ev);
        Assert.Equal("", ev["end_reason"]);
    }

    [Fact]
    public void EveryDocumentedRow_HasAProjection()
    {
        // Rows of the table this class checks; a new row in the documentation needs its projection here too.
        var covered = new[]
        {
            "every structured value", "a value", "a pose", "a 2D pose", "a ray", "a touch", "a pen", "a skeleton", "a custom value", "a sample",
            "an action's state", "a trigger's progress", "an event", "an explicit owner", "a prompt", "a rebind slot", "a rebind conflict",
            "a rebind result",
        };
        Assert.Equal(covered.Order(StringComparer.Ordinal), Table.Keys.Order(StringComparer.Ordinal));
    }
}
