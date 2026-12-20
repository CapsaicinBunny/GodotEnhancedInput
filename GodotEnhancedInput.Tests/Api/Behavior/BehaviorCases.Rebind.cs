using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// Rebinding, captures, sessions, profiles, ownership, recording and diagnostics: what a user's rebinding and tooling
// feature objects do from C# and from GDScript.
public static partial class BehaviorCases
{
    private const string RebindScratch = ParityWorld.Scratch;
    private const string DefaultProfileFile = "user://input/" + ParityWorld.ProfileId + ".json";

    // The world's game bindings, made rebindable: jump_key (Space), jump_pad (A), fire_key (left mouse) and move_keys
    // (WASD, four parts); the menu's Enter is menu_confirm. Throttle (E/Q) stays fixed.
    private static void Slots(ParityWorld w)
    {
        w.Game.Bindings[0].Rebindable("jump_key", "Jump", "Keyboard");
        w.Game.Bindings[1].Rebindable("jump_pad", null, "Gamepad");
        w.Game.Bindings[2].Rebindable("fire_key");
        w.Game.Bindings[4].Rebindable("move_keys");
        w.Menu.Bindings[0].Rebindable("menu_confirm");
        w.Add("jump_binding", w.Game.Bindings[0]).Add("key_j", Rig.KeyEvent(Key.J, true)).Add("key_k", Rig.KeyEvent(Key.K, true))
            .Add("key_escape", Rig.KeyEvent(Key.Escape, true)).Add("key_space", Rig.KeyEvent(Key.Space, true))
            .Add("source_x", InputSource.ForKey(Key.X)).Add("source_e", InputSource.ForKey(Key.E));
        w.Tick();
        DeleteDefaultProfile();
    }

    // Slots, with jump_key rebound to X and fire_key to F.
    private static void Rebound(ParityWorld w)
    {
        Slots(w);
        w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:x"));
        w.User.Rebinding.Rebind("fire_key", InputSourcePath.Parse("key:f"));
        w.Tick();
    }

    private static void Closed(ParityWorld w)
    {
        Slots(w);
        w.User.Close();
    }

    // The default profile file sits beside the world's scratch folder, not in it.
    private static void DeleteDefaultProfile()
    {
        var file = ProjectSettings.GlobalizePath(DefaultProfileFile);
        if (File.Exists(file)) File.Delete(file);
    }

    private static string FileText(string path) => Godot.FileAccess.FileExists(path) ? Godot.FileAccess.GetFileAsString(path) : "<no file>";

    // What a GDScript change returning true when done answers in C#: the C# call ran without throwing.
    private static object RebindOk(Action action)
    {
        action();
        return true;
    }

    private static object Slot(ParityWorld w, string id) => Fields(w.User.Rebinding.GetSlot(id));

    // A slot as Slot gives it, plus its current source as a path: Describe shows a source only as a resource, so this
    // is what tells which key a slot ended up on.
    private static object Bound(ParityWorld w, string id)
    {
        var slot = w.User.Rebinding.GetSlot(id);
        return new[] { Fields(slot), slot?.CurrentSource is { } s ? InputSourcePath.Format(s) : "<none>" };
    }

    /// <summary>
    /// A C# result as GDScript must see it: every public property under its snake_case name (a null string reads ""),
    /// lists item by item, a (context, binding) pair as a dictionary. A property the GDScript dictionary lacks, or one it
    /// adds, shows as a difference.
    /// </summary>
    private static object Fields(object value)
    {
        switch (value)
        {
            case null: return null;
            // the dictionaries with an approved schema (ApprovedSchema): a slot leaves out its bindings and context, a
            // conflict its action
            case RebindSlot slot: return ApprovedSchema.Slot(slot);
            case RebindConflict conflict: return ApprovedSchema.Conflict(conflict);
            case RebindResult result: return ApprovedSchema.Result(result);
            case string or GodotObject or Enum or bool or int or long or double or float: return value;
            case ITuple pair when pair.Length == 2 && pair[0] is EnhancedInputMappingContext:
                return new Dictionary<string, object> { ["context"] = pair[0], ["binding"] = pair[1] };
            case IEnumerable list:
                return list.Cast<object>().Select(Fields).ToList();
        }
        var fields = new Dictionary<string, object>();
        foreach (var p in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var v = p.GetValue(value);
            fields[Snake(p.Name)] = p.PropertyType == typeof(string) ? v ?? "" : Fields(v);
        }
        return fields;
    }

    private static string Snake(string name) => Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant();

    // ------------------------------------------------------------------
    //  InputUserRebinding: slots, conflicts, rebinds
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindSlots()
    {
        yield return Case.Same("InputUserRebinding.get_user", "rebinding.get_user",
            w => w.User.Rebinding.User, "return w.user.rebinding.get_user()", Slots);
        yield return Case.Same("InputUserRebinding.get_user", "rebinding.get_user on a closed user",
            w => w.User.Rebinding.User, "return w.user.rebinding.get_user()", Closed);
        yield return Case.Same("InputUserRebinding.get_slots", "get_slots, with two rebound",
            w => Fields(w.User.Rebinding.GetSlots()), "return w.user.rebinding.get_slots()", Rebound);
        yield return Case.Same("InputUserRebinding.get_slots", "get_slots on a closed user",
            w => Fields(w.User.Rebinding.GetSlots()), "return w.user.rebinding.get_slots()", Closed);
        yield return Case.Same("InputUserRebinding.get_slot", "get_slot of a rebound slot",
            w => Slot(w, "jump_key"), "return w.user.rebinding.get_slot(\"jump_key\")", Rebound);
        yield return Case.Same("InputUserRebinding.get_slot", "get_slot of a composite slot",
            w => Slot(w, "move_keys"), "return w.user.rebinding.get_slot(\"move_keys\")", Slots);
        yield return Case.Same("InputUserRebinding.get_slot", "get_slot of an unknown id",
            w => Slot(w, "no_such_slot"), "return w.user.rebinding.get_slot(\"no_such_slot\")", Slots);

        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts of another slot's key",
            w => Fields(w.User.Rebinding.FindConflicts("fire_key", InputSourcePath.Parse("key:space"))),
            "return w.user.rebinding.find_conflicts(\"fire_key\", \"key:space\", GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts of a fixed binding's key, as a resource",
            w => Fields(w.User.Rebinding.FindConflicts("jump_key", (InputSource)w.Objects["source_e"])),
            "return w.user.rebinding.find_conflicts(\"jump_key\", w.source_e, GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts in every known context",
            w =>
            {
                w.User.Rebinding.RegisterContext(w.Menu);
                return Fields(w.User.Rebinding.FindConflicts("jump_key", InputSourcePath.Parse("key:enter"), ConflictScope.AllContexts));
            },
            "w.user.rebinding.register_context(w.menu)\nreturn w.user.rebinding.find_conflicts(\"jump_key\", \"key:enter\", GEI.ConflictScope.ALL_CONTEXTS)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts with no source",
            w => Fields(w.User.Rebinding.FindConflicts("jump_key", null)),
            "return w.user.rebinding.find_conflicts(\"jump_key\", null, GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts with an undefined scope",
            w => Fields(w.User.Rebinding.FindConflicts("jump_key", InputSourcePath.Parse("key:f"), (ConflictScope)9)),
            "return w.user.rebinding.find_conflicts(\"jump_key\", \"key:f\", 9)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts with no source and an undefined scope",
            w => Fields(w.User.Rebinding.FindConflicts("jump_key", null, (ConflictScope)9)),
            "return w.user.rebinding.find_conflicts(\"jump_key\", null, 9)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts with a path that does not parse",
            w => Fields(w.User.Rebinding.FindConflicts("jump_key", InputSourcePath.Parse("key:no_such_key"))),
            "return w.user.rebinding.find_conflicts(\"jump_key\", \"key:no_such_key\", GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.find_conflicts", "find_conflicts on a closed user",
            w => Fields(w.User.Rebinding.FindConflicts("fire_key", InputSourcePath.Parse("key:space"))),
            "return w.user.rebinding.find_conflicts(\"fire_key\", \"key:space\", GEI.ConflictScope.SAME_CONTEXT)", Closed);

        yield return Case.Same("InputUserRebinding.get_known_contexts", "get_known_contexts, with the menu registered",
            w =>
            {
                w.User.Rebinding.RegisterContext(w.Menu);
                return w.User.Rebinding.GetKnownContexts();
            },
            "w.user.rebinding.register_context(w.menu)\nreturn w.user.rebinding.get_known_contexts()", Slots);
        yield return Case.Same("InputUserRebinding.get_known_contexts", "get_known_contexts on a closed user",
            w => w.User.Rebinding.GetKnownContexts(), "return w.user.rebinding.get_known_contexts()", Closed);
        yield return Case.Same("InputUserRebinding.register_context", "register_context lists the menu's slots",
            w => RebindOk(() => w.User.Rebinding.RegisterContext(w.Menu)), "return w.user.rebinding.register_context(w.menu)", Slots,
            observe: w => Fields(w.User.Rebinding.GetSlots()));
        yield return Case.Same("InputUserRebinding.register_context", "register_context by name",
            w => RebindOk(() => w.User.Rebinding.RegisterContext(w.User.FindContext("game"))), "return w.user.rebinding.register_context(\"game\")", Slots,
            observe: w => w.User.Rebinding.GetKnownContexts());
        yield return Case.Same("InputUserRebinding.register_context", "register_context by the name of a context the user does not hold",
            w => RebindOk(() => w.User.Rebinding.RegisterContext(w.User.FindContext("menu"))), "return w.user.rebinding.register_context(\"menu\")", Slots,
            observe: w => w.User.Rebinding.GetKnownContexts());
        yield return Case.Same("InputUserRebinding.register_context", "register_context of an unknown name",
            w => RebindOk(() => w.User.Rebinding.RegisterContext(w.User.FindContext("no_such_context"))),
            "return w.user.rebinding.register_context(\"no_such_context\")", Slots);
        yield return Case.Same("InputUserRebinding.register_context", "register_context on a closed user",
            w => RebindOk(() => w.User.Rebinding.RegisterContext(w.Menu)), "return w.user.rebinding.register_context(w.menu)", Closed);
        yield return Case.Same("InputUserRebinding.unregister_context", "unregister_context drops the menu's slots",
            w => RebindOk(() => w.User.Rebinding.UnregisterContext(w.Menu)), "return w.user.rebinding.unregister_context(w.menu)",
            w =>
            {
                Slots(w);
                w.User.Rebinding.RegisterContext(w.Menu);
            },
            observe: w => Fields(w.User.Rebinding.GetSlots()));
        yield return Case.Same("InputUserRebinding.unregister_context", "unregister_context of an unknown name",
            w => RebindOk(() => w.User.Rebinding.UnregisterContext(w.User.FindContext("no_such_context"))),
            "return w.user.rebinding.unregister_context(\"no_such_context\")", Slots);
        yield return Case.Same("InputUserRebinding.unregister_context", "unregister_context on a closed user",
            w => RebindOk(() => w.User.Rebinding.UnregisterContext(w.Menu)), "return w.user.rebinding.unregister_context(w.menu)", Closed);

    }

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindChanges()
    {
        static object Rebind(ParityWorld w, string id, string path, RebindConflictPolicy policy = RebindConflictPolicy.Reject,
                             ConflictScope scope = ConflictScope.SameContext)
            => Fields(w.User.Rebinding.Rebind(id, path == null ? null : InputSourcePath.Parse(path), policy, scope));

        yield return Case.Same("InputUserRebinding.rebind", "rebind to a free key",
            w => Rebind(w, "jump_key", "key:x"),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:x\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind to an InputSource resource",
            w => Fields(w.User.Rebinding.Rebind("jump_key", (InputSource)w.Objects["source_x"])),
            "return w.user.rebinding.rebind(\"jump_key\", w.source_x, GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind refused by a conflict",
            w => Rebind(w, "fire_key", "key:space"),
            "return w.user.rebinding.rebind(\"fire_key\", \"key:space\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => new[] { Bound(w, "fire_key"), Bound(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.rebind", "rebind allowed despite a conflict",
            w => Rebind(w, "fire_key", "key:space", RebindConflictPolicy.Allow),
            "return w.user.rebinding.rebind(\"fire_key\", \"key:space\", GEI.ConflictPolicy.ALLOW, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => new[] { Bound(w, "fire_key"), Bound(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.rebind", "rebind swapping with the conflicting slot",
            w => Rebind(w, "fire_key", "key:space", RebindConflictPolicy.Swap),
            "return w.user.rebinding.rebind(\"fire_key\", \"key:space\", GEI.ConflictPolicy.SWAP, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => new[] { Bound(w, "fire_key"), Bound(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.rebind", "rebind clearing the conflicting slot",
            w => Rebind(w, "fire_key", "key:space", RebindConflictPolicy.ClearOthers),
            "return w.user.rebinding.rebind(\"fire_key\", \"key:space\", GEI.ConflictPolicy.CLEAR_OTHERS, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => new[] { Bound(w, "fire_key"), Bound(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.rebind", "rebind across every known context",
            w =>
            {
                w.User.Rebinding.RegisterContext(w.Menu);
                return Rebind(w, "jump_key", "key:enter", RebindConflictPolicy.Reject, ConflictScope.AllContexts);
            },
            "w.user.rebinding.register_context(w.menu)\nreturn w.user.rebinding.rebind(\"jump_key\", \"key:enter\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.ALL_CONTEXTS)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind to null clears the slot",
            w => Rebind(w, "jump_key", null),
            "return w.user.rebinding.rebind(\"jump_key\", null, GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind to the default source drops the override",
            w => Rebind(w, "jump_key", "key:space"),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:space\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Rebound,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind of an unknown slot",
            w => Rebind(w, "no_such_slot", "key:x"),
            "return w.user.rebinding.rebind(\"no_such_slot\", \"key:x\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.rebind", "rebind with an undefined policy",
            w => Rebind(w, "jump_key", "key:x", (RebindConflictPolicy)9),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:x\", 9, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind with an undefined scope",
            w => Rebind(w, "jump_key", "key:x", RebindConflictPolicy.Reject, (ConflictScope)9),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:x\", GEI.ConflictPolicy.REJECT, 9)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind with a path that does not parse",
            w => Rebind(w, "jump_key", "key:no_such_key"),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:no_such_key\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind with a source of the wrong type",
            w => throw new ArgumentException("C# takes an InputSource: a number does not compile"),
            "return w.user.rebinding.rebind(\"jump_key\", 5, GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.rebind", "rebind on a closed user",
            w => Rebind(w, "jump_key", "key:x"),
            "return w.user.rebinding.rebind(\"jump_key\", \"key:x\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Closed);

        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part of one key of four",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 1, InputSourcePath.Parse("key:i"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", 1, \"key:i\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Slot(w, "move_keys"));
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part refused by a conflict",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 0, InputSourcePath.Parse("key:space"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", 0, \"key:space\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Slot(w, "move_keys"));
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part swapping",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 0, InputSourcePath.Parse("key:space"), RebindConflictPolicy.Swap)),
            "return w.user.rebinding.rebind_part(\"move_keys\", 0, \"key:space\", GEI.ConflictPolicy.SWAP, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => new[] { Slot(w, "move_keys"), Slot(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part of a part past the end",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 7, InputSourcePath.Parse("key:i"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", 7, \"key:i\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Slot(w, "move_keys"));
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part of part -1",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", -1, InputSourcePath.Parse("key:i"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", -1, \"key:i\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Slot(w, "move_keys"));
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part of an unknown slot",
            w => Fields(w.User.Rebinding.RebindPart("no_such_slot", 0, InputSourcePath.Parse("key:i"))),
            "return w.user.rebinding.rebind_part(\"no_such_slot\", 0, \"key:i\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part with an undefined policy",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 1, InputSourcePath.Parse("key:i"), (RebindConflictPolicy)9)),
            "return w.user.rebinding.rebind_part(\"move_keys\", 1, \"key:i\", 9, GEI.ConflictScope.SAME_CONTEXT)", Slots,
            observe: w => Slot(w, "move_keys"));
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part with a path that does not parse",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 1, InputSourcePath.Parse("key:no_such_key"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", 1, \"key:no_such_key\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Slots);
        yield return Case.Same("InputUserRebinding.rebind_part", "rebind_part on a closed user",
            w => Fields(w.User.Rebinding.RebindPart("move_keys", 1, InputSourcePath.Parse("key:i"))),
            "return w.user.rebinding.rebind_part(\"move_keys\", 1, \"key:i\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)", Closed);

        yield return Case.Same("InputUserRebinding.clear", "clear a rebound slot",
            w => Fields(w.User.Rebinding.Clear("jump_key")), "return w.user.rebinding.clear(\"jump_key\")", Rebound,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.clear", "clear an unknown slot",
            w => Fields(w.User.Rebinding.Clear("no_such_slot")), "return w.user.rebinding.clear(\"no_such_slot\")", Slots);
        yield return Case.Same("InputUserRebinding.clear", "clear on a closed user",
            w => Fields(w.User.Rebinding.Clear("jump_key")), "return w.user.rebinding.clear(\"jump_key\")", Closed);

        yield return Case.Same("InputUserRebinding.reset", "reset a rebound slot",
            w => w.User.Rebinding.Reset("jump_key"), "return w.user.rebinding.reset(\"jump_key\")", Rebound,
            observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.reset", "reset a slot with no rebind",
            w => w.User.Rebinding.Reset("jump_pad"), "return w.user.rebinding.reset(\"jump_pad\")", Rebound);
        yield return Case.Same("InputUserRebinding.reset", "reset an empty id",
            w => w.User.Rebinding.Reset(""), "return w.user.rebinding.reset(\"\")", Rebound);
        yield return Case.Same("InputUserRebinding.reset", "reset on a closed user",
            w => w.User.Rebinding.Reset("jump_key"), "return w.user.rebinding.reset(\"jump_key\")",
            w =>
            {
                Rebound(w);
                w.User.Close();
            });

        yield return Case.Same("InputUserRebinding.reset_all", "reset_all puts every slot back",
            w => RebindOk(w.User.Rebinding.ResetAll), "return w.user.rebinding.reset_all()", Rebound,
            observe: w => Fields(w.User.Rebinding.GetSlots()));
        yield return Case.Same("InputUserRebinding.reset_all", "reset_all on a closed user",
            w => RebindOk(w.User.Rebinding.ResetAll), "return w.user.rebinding.reset_all()", Closed);
    }

    // ------------------------------------------------------------------
    //  Captures
    // ------------------------------------------------------------------

    // The capture a GDScript or C# operation began, and what happened to it: the operations below return this.
    private const string CaptureLog = """
        var log := []
        cap.Completed.connect(func(s): log.append(["completed", s]))
        cap.Canceled.connect(func(r): log.append(["canceled", r]))
        """;

    private static List<object> Tap(RebindCapture cap)
    {
        var log = new List<object>();
        cap.Completed += s => log.Add(new object[] { "completed", s });
        cap.Canceled += r => log.Add(new object[] { "canceled", (int)r });
        return log;
    }

    private static object CaptureState(RebindCapture c)
        => c == null ? null : new object[] { c.Id, c.Part, (int)c.Status, c.IsWaiting, c.Source, c.Result?.Applied ?? false, c.TimeoutSeconds, c.Elapsed, c.Remaining };

    private const string CaptureStateGd = "[cap.get_id(), cap.get_part(), cap.get_status(), cap.is_waiting(), cap.get_source(), cap.is_applied(), cap.get_timeout_seconds(), cap.get_elapsed(), cap.get_remaining()]";

    private static string Gd(string text) => text.Replace("\r", "");

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindCaptures()
    {
        static void Capturing(ParityWorld w)
        {
            Slots(w);
            w.Add("capture", w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { TimeoutSeconds = 1 }));
            w.Tick();
            w.Tick();
        }

        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture returns a waiting handle",
            w => CaptureState(w.User.Rebinding.BeginCapture("jump_key")),
            "var cap = w.user.rebinding.begin_capture(\"jump_key\", null, -1)\nreturn " + CaptureStateGd, Slots,
            observe: w => new object[] { w.User.Rebinding.IsCapturing, w.User.Rebinding.CaptureId, w.User.Rebinding.CapturePart });
        yield return Case.Many(new[] { "InputUserRebinding.begin_capture", "RebindCapture.get_source", "RebindCapture.is_applied", "RebindCapture.get_status" },
            "a capture takes the next press",
            w =>
            {
                var cap = w.User.Rebinding.BeginCapture("jump_key");
                var log = Tap(cap);
                bool fed = w.User.Feed(Rig.KeyEvent(Key.J, true));
                w.Tick();
                return new object[] { fed, CaptureState(cap), log };
            },
            Gd("var cap = w.user.rebinding.begin_capture(\"jump_key\", null, -1)\n" + CaptureLog + "\nvar fed = w.user.feed(w.key_j)\nw.host.tick(1.0 / 60)\nreturn [fed, " + CaptureStateGd + ", log]"),
            Slots, observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.begin_capture", "a captured press refused by a conflict",
            w =>
            {
                var cap = w.User.Rebinding.BeginCapture("fire_key");
                var log = Tap(cap);
                w.User.Feed(Rig.KeyEvent(Key.Space, true));
                w.Tick();
                return new object[] { CaptureState(cap), log };
            },
            Gd("var cap = w.user.rebinding.begin_capture(\"fire_key\", null, -1)\n" + CaptureLog + "\nw.user.feed(w.key_space)\nw.host.tick(1.0 / 60)\nreturn [" + CaptureStateGd + ", log]"),
            Slots, observe: w => Bound(w, "fire_key"));
        yield return Case.Same("InputUserRebinding.begin_capture", "a capture with options swaps on a conflict",
            w =>
            {
                var cap = w.User.Rebinding.BeginCapture("fire_key", new CaptureOptions { ConflictPolicy = RebindConflictPolicy.Swap, CancelKeys = new[] { Key.Q }, TimeoutSeconds = 2 });
                var log = Tap(cap);
                w.User.Feed(Rig.KeyEvent(Key.Space, true));
                w.Tick();
                return new object[] { CaptureState(cap), log };
            },
            Gd("var cap = w.user.rebinding.begin_capture(\"fire_key\", {\"conflict_policy\": GEI.ConflictPolicy.SWAP, \"cancel_keys\": [KEY_Q], \"timeout_seconds\": 2}, -1)\n" + CaptureLog + "\nw.user.feed(w.key_space)\nw.host.tick(1.0 / 60)\nreturn [" + CaptureStateGd + ", log]"),
            Slots, observe: w => new[] { Bound(w, "fire_key"), Bound(w, "jump_key") });
        yield return Case.Same("InputUserRebinding.begin_capture", "a capture's cancel key cancels it",
            w =>
            {
                var cap = w.User.Rebinding.BeginCapture("jump_key");
                var log = Tap(cap);
                w.User.Feed(Rig.KeyEvent(Key.Escape, true));
                w.Tick();
                return new object[] { CaptureState(cap), log };
            },
            Gd("var cap = w.user.rebinding.begin_capture(\"jump_key\", null, -1)\n" + CaptureLog + "\nw.user.feed(w.key_escape)\nw.host.tick(1.0 / 60)\nreturn [" + CaptureStateGd + ", log]"),
            Slots, observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.begin_capture", "a capture's filter refuses a press",
            w =>
            {
                int seen = 0;
                var cap = w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { Filter = s => ++seen > 1 });
                var log = Tap(cap);
                w.User.Feed(Rig.KeyEvent(Key.J, true));
                w.Tick();
                w.User.Feed(Rig.KeyEvent(Key.K, true));
                w.Tick();
                return new object[] { CaptureState(cap), log };
            },
            Gd("var seen := []\nvar filter := func(s) -> bool:\n\tseen.append(s)\n\treturn seen.size() > 1\nvar cap = w.user.rebinding.begin_capture(\"jump_key\", {\"filter\": filter}, -1)\n" + CaptureLog + "\nw.user.feed(w.key_j)\nw.host.tick(1.0 / 60)\nw.user.feed(w.key_k)\nw.host.tick(1.0 / 60)\nreturn [" + CaptureStateGd + ", log]"),
            Slots, observe: w => Bound(w, "jump_key"));
        yield return Case.Same("InputUserRebinding.begin_capture",
            "a capture times out after its ticks",
            w =>
            {
                var cap = w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.05 });
                var log = Tap(cap);
                for (int i = 0; i < 5; i++) w.Tick();
                return new object[] { CaptureState(cap), log, w.User.Rebinding.CurrentCapture == null };
            },
            Gd("var cap = w.user.rebinding.begin_capture(\"jump_key\", {\"timeout_seconds\": 0.05}, -1)\n" + CaptureLog + "\nfor i in 5:\n\tw.host.tick(1.0 / 60)\nreturn [" + CaptureStateGd + ", log, w.user.rebinding.get_current_capture() == null]"),
            Slots);
        yield return Case.Same("InputUserRebinding.begin_capture", "a new capture replaces the running one",
            w =>
            {
                var first = (RebindCapture)w.Objects["capture"];
                var second = w.User.Rebinding.BeginCapture("fire_key");
                return new[] { CaptureState(first), CaptureState(second) };
            },
            "var first = w.capture\nvar cap = w.user.rebinding.begin_capture(\"fire_key\", null, -1)\nreturn [" + CaptureStateGd.Replace("cap.", "first.") + ", " + CaptureStateGd + "]",
            Capturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture of one part",
            w => CaptureState(w.User.Rebinding.BeginCapture("move_keys", null, 2)),
            "var cap = w.user.rebinding.begin_capture(\"move_keys\", null, 2)\nreturn " + CaptureStateGd, Slots,
            observe: w => new object[] { w.User.Rebinding.CaptureId, w.User.Rebinding.CapturePart });
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture of a part past the end",
            w => w.User.Rebinding.BeginCapture("move_keys", null, 4), "return w.user.rebinding.begin_capture(\"move_keys\", null, 4)", Slots,
            observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture of part -2",
            w => w.User.Rebinding.BeginCapture("jump_key", null, -2), "return w.user.rebinding.begin_capture(\"jump_key\", null, -2)", Slots,
            observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture of an unknown slot",
            w => w.User.Rebinding.BeginCapture("no_such_slot"), "return w.user.rebinding.begin_capture(\"no_such_slot\", null, -1)", Capturing,
            observe: w => w.User.Rebinding.CaptureId);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture with an undefined key match",
            w => w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { KeyMatch = (KeyMatch)9 }),
            "return w.user.rebinding.begin_capture(\"jump_key\", {\"key_match\": 9}, -1)", Slots, observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture with an undefined conflict policy",
            w => w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { ConflictPolicy = (RebindConflictPolicy)9 }),
            "return w.user.rebinding.begin_capture(\"jump_key\", {\"conflict_policy\": 9}, -1)", Slots, observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture with an unknown option",
            w => throw new ArgumentException("CaptureOptions has no such property: a typo does not compile"),
            "return w.user.rebinding.begin_capture(\"jump_key\", {\"keybaord\": false}, -1)", Slots, observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture with an option of the wrong type",
            w => throw new ArgumentException("CaptureOptions.Keyboard is a bool: a string does not compile"),
            "return w.user.rebinding.begin_capture(\"jump_key\", {\"keyboard\": \"yes\"}, -1)", Slots, observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.begin_capture", "begin_capture on a closed user",
            w => w.User.Rebinding.BeginCapture("jump_key"), "return w.user.rebinding.begin_capture(\"jump_key\", null, -1)", Closed);

        yield return Case.Same("InputUserRebinding.force_cancel_capture", "force_cancel_capture ends the running capture",
            w => new[] { RebindOk(w.User.Rebinding.ForceCancelCapture), CaptureState((RebindCapture)w.Objects["capture"]) },
            "var cap = w.capture\nreturn [w.user.rebinding.force_cancel_capture(), " + CaptureStateGd + "]", Capturing,
            observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUserRebinding.force_cancel_capture", "force_cancel_capture with none running",
            w => RebindOk(w.User.Rebinding.ForceCancelCapture), "return w.user.rebinding.force_cancel_capture()", Slots);
        yield return Case.Same("InputUserRebinding.force_cancel_capture", "force_cancel_capture on a closed user",
            w => RebindOk(w.User.Rebinding.ForceCancelCapture), "return w.user.rebinding.force_cancel_capture()", Closed);

        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture while a capture waits",
            w => CaptureState(w.User.Rebinding.CurrentCapture), "var cap = w.user.rebinding.get_current_capture()\nreturn " + CaptureStateGd, Capturing);
        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture is the running capture",
            w => ReferenceEquals(w.User.Rebinding.CurrentCapture, w.Objects["capture"].As<RebindCapture>()), "return w.user.rebinding.get_current_capture() == w.capture", Capturing);
        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture once the user closed",
            w => w.User.Rebinding.CurrentCapture == null, "return w.user.rebinding.get_current_capture() == null",
            w =>
            {
                Capturing(w);
                w.User.Close();
            });
        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture of a part capture",
            w => w.User.Rebinding.CurrentCapture.Part, "return w.user.rebinding.get_current_capture().get_part()",
            w =>
            {
                Slots(w);
                w.User.Rebinding.BeginCapture("move_keys", null, 3);
            });
        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture with none running",
            w => w.User.Rebinding.CurrentCapture == null, "return w.user.rebinding.get_current_capture() == null", Slots);
        yield return Case.Same("InputUserRebinding.get_current_capture", "get_current_capture after a timeout",
            w => w.User.Rebinding.CurrentCapture == null, "return w.user.rebinding.get_current_capture() == null",
            w =>
            {
                Slots(w);
                w.User.Rebinding.BeginCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.02 });
                for (int i = 0; i < 4; i++) w.Tick();
            });

        // The handle.
        yield return Case.Many(new[] { "RebindCapture.get_id", "RebindCapture.get_part", "RebindCapture.get_status", "RebindCapture.is_waiting",
                                       "RebindCapture.get_source", "RebindCapture.is_applied", "RebindCapture.get_timeout_seconds",
                                       "RebindCapture.get_elapsed", "RebindCapture.get_remaining" },
            "a waiting capture's handle, two ticks in",
            w => CaptureState((RebindCapture)w.Objects["capture"]), "var cap = w.capture\nreturn " + CaptureStateGd, Capturing);
        yield return Case.Same("RebindCapture.get_status", "a capture's handle once its user closed",
            w => CaptureState((RebindCapture)w.Objects["capture"]), "var cap = w.capture\nreturn " + CaptureStateGd,
            w =>
            {
                Capturing(w);
                w.User.Close();
            });
        yield return Case.Same("RebindCapture.get_status", "a handle made by Godot",
            w => CaptureState(new RebindCapture()), "var cap = RebindCapture.new()\nreturn " + CaptureStateGd);
        yield return Case.Same("RebindCapture.cancel", "cancel a waiting capture",
            w =>
            {
                var cap = (RebindCapture)w.Objects["capture"];
                return new[] { cap.Cancel(), cap.Cancel(), CaptureState(cap) };
            },
            "var cap = w.capture\nreturn [cap.cancel(), cap.cancel(), " + CaptureStateGd + "]", Capturing,
            observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("RebindCapture.cancel", "cancel a replaced capture leaves the new one",
            w =>
            {
                var cap = (RebindCapture)w.Objects["capture"];
                w.User.Rebinding.BeginCapture("fire_key");
                return cap.Cancel();
            },
            "var cap = w.capture\nw.user.rebinding.begin_capture(\"fire_key\", null, -1)\nreturn cap.cancel()", Capturing,
            observe: w => w.User.Rebinding.CaptureId);
    }

    // ------------------------------------------------------------------
    //  Sessions
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindSessions()
    {
        static void Session(ParityWorld w)
        {
            Rebound(w);
            w.Add("session", w.User.Rebinding.BeginSession());
        }

        // A session with two changes: jump_key to Z, then fire_key cleared.
        static void Changed(ParityWorld w)
        {
            Session(w);
            w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:z"));
            w.User.Rebinding.Clear("fire_key");
        }

        static InputRebindSession S(ParityWorld w) => (InputRebindSession)w.Objects["session"];
        static object Slots2(ParityWorld w) => new[] { Bound(w, "jump_key"), Bound(w, "fire_key") };

        yield return Case.Same("InputUserRebinding.begin_session", "begin_session opens a session",
            w =>
            {
                var s = w.User.Rebinding.BeginSession();
                return new object[] { s.IsOpen, s.User, s.HasChanges, s.UndoCount };
            },
            "var s = w.user.rebinding.begin_session(null)\nreturn [s.is_open(), s.get_user(), s.has_changes(), s.get_undo_count()]", Rebound,
            observe: w => w.User.Rebinding.Session?.IsOpen);
        yield return Case.Same("InputUserRebinding.begin_session", "begin_session closed with a node",
            w =>
            {
                var node = w.Own(new Node());
                var s = w.User.Rebinding.BeginSession(node);
                w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:z"));
                return s.IsOpen;
            },
            "var s = w.user.rebinding.begin_session(w.screen)\nw.user.rebinding.rebind(\"jump_key\", \"key:z\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)\nreturn s.is_open()",
            w =>
            {
                Rebound(w);
                w.Add("screen", w.Own(new Node()));
            });
        yield return Case.Same("InputUserRebinding.begin_session", "begin_session while one is open",
            w => w.User.Rebinding.BeginSession(), "return w.user.rebinding.begin_session(null)", Session,
            observe: w => S(w).IsOpen);
        yield return Case.Same("InputUserRebinding.begin_session", "begin_session on a closed user",
            w => w.User.Rebinding.BeginSession(), "return w.user.rebinding.begin_session(null)", Closed);
        yield return Case.Same("InputUserRebinding.get_session", "get_session while one is open",
            w => w.User.Rebinding.Session == S(w), "return w.user.rebinding.get_session() == w.session", Session);
        yield return Case.Same("InputUserRebinding.get_session", "get_session with none open",
            w => w.User.Rebinding.Session, "return w.user.rebinding.get_session()", Rebound);
        yield return Case.Same("InputUserRebinding.get_session", "get_session once committed",
            w =>
            {
                S(w).Commit();
                return w.User.Rebinding.Session;
            },
            "w.session.commit()\nreturn w.user.rebinding.get_session()", Session);

        yield return Case.Many(new[] { "InputRebindSession.has_changes", "InputRebindSession.get_undo_count", "InputRebindSession.get_changed_slots", "InputRebindSession.is_open", "InputRebindSession.get_user" },
            "a session's reads after two changes",
            w => new object[] { S(w).HasChanges, S(w).UndoCount, S(w).GetChangedSlots(), S(w).IsOpen, S(w).User },
            "var s = w.session\nreturn [s.has_changes(), s.get_undo_count(), s.get_changed_slots(), s.is_open(), s.get_user()]", Changed);
        yield return Case.Many(new[] { "InputRebindSession.has_changes", "InputRebindSession.get_undo_count", "InputRebindSession.get_changed_slots", "InputRebindSession.is_open", "InputRebindSession.get_user" },
            "a session's reads once its user closed",
            w => new object[] { S(w).HasChanges, S(w).UndoCount, S(w).GetChangedSlots(), S(w).IsOpen, S(w).User },
            "var s = w.session\nreturn [s.has_changes(), s.get_undo_count(), s.get_changed_slots(), s.is_open(), s.get_user()]",
            w =>
            {
                Changed(w);
                w.User.Close();
            });
        yield return Case.Many(new[] { "InputRebindSession.is_open", "InputRebindSession.get_user" }, "a session made by Godot",
            w =>
            {
                var s = new InputRebindSession();
                return new object[] { s.IsOpen, s.User, s.Commit() };
            },
            "var s = InputRebindSession.new()\nreturn [s.is_open(), s.get_user(), s.commit()]");

        yield return Case.Same("InputRebindSession.undo", "undo takes back the latest change",
            w => new object[] { S(w).Undo(), S(w).UndoCount, S(w).GetChangedSlots() },
            "var s = w.session\nreturn [s.undo(), s.get_undo_count(), s.get_changed_slots()]", Changed, observe: Slots2);
        yield return Case.Same("InputRebindSession.undo", "undo with nothing to take back",
            w => S(w).Undo(), "return w.session.undo()", Session, observe: Slots2);
        yield return Case.Same("InputRebindSession.undo", "undo once committed",
            w =>
            {
                S(w).Commit();
                return S(w).Undo();
            },
            "w.session.commit()\nreturn w.session.undo()", Changed, observe: Slots2);

        yield return Case.Same("InputRebindSession.commit", "commit keeps the rebinds",
            w => new object[] { S(w).Commit(), S(w).IsOpen, S(w).Commit() },
            "var s = w.session\nreturn [s.commit(), s.is_open(), s.commit()]", Changed, observe: Slots2);
        yield return Case.Same("InputRebindSession.commit", "commit cancels a waiting capture",
            w =>
            {
                w.User.Rebinding.BeginCapture("jump_key");
                return new object[] { S(w).Commit(), w.User.Rebinding.CurrentCapture != null };
            },
            "w.user.rebinding.begin_capture(\"jump_key\", null, -1)\nreturn [w.session.commit(), w.user.rebinding.get_current_capture() != null]", Changed, observe: Slots2);
        yield return Case.Same("InputRebindSession.cancel", "cancel puts the rebinds back",
            w => new object[] { S(w).Cancel(), S(w).IsOpen, S(w).Cancel() },
            "var s = w.session\nreturn [s.cancel(), s.is_open(), s.cancel()]", Changed, observe: Slots2);
        yield return Case.Same("InputRebindSession.cancel", "the session ends when its screen leaves",
            w =>
            {
                var screen = (Node)w.Objects["screen"];
                var s = w.User.Rebinding.BeginSession(screen);
                w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:z"));
                var root = ((SceneTree)Engine.GetMainLoop()).Root;
                root.AddChild(screen);
                root.RemoveChild(screen);
                return new object[] { s.IsOpen, s.Cancel() };
            },
            "var s = w.user.rebinding.begin_session(w.screen)\nw.user.rebinding.rebind(\"jump_key\", \"key:z\", GEI.ConflictPolicy.REJECT, GEI.ConflictScope.SAME_CONTEXT)\nvar root = Engine.get_main_loop().root\nroot.add_child(w.screen)\nroot.remove_child(w.screen)\nreturn [s.is_open(), s.cancel()]",
            w =>
            {
                Rebound(w);
                w.Add("screen", w.Own(new Node()));
            },
            observe: Slots2);
    }

    // ------------------------------------------------------------------
    //  Profiles: files under the world's scratch folder, compared by their text
    // ------------------------------------------------------------------

    private const string ProfileFile = RebindScratch + "/saved.json";
    private const string PresetFile = RebindScratch + "/presets/arcade.json";

    private static void MakeScratch() => DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(RebindScratch + "/presets"));

    private static void WriteText(string path, string text)
    {
        MakeScratch();
        using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
        f.StoreString(text);
    }

    // A saved profile (jump_key X, fire_key F) and a preset (jump_pad on B, move_keys' first key I), then every slot
    // put back, so a load or a preset changes something.
    private static void Saved(ParityWorld w)
    {
        Rebound(w);
        MakeScratch();
        w.User.Profiles.Save(ProfileFile);
        w.User.Profiles.SaveAs("alpha");
        w.User.Rebinding.ResetAll();
        w.User.Rebinding.Rebind("jump_pad", InputSourcePath.Parse("pad:east"));
        w.User.Rebinding.RebindPart("move_keys", 0, InputSourcePath.Parse("key:i"));
        w.User.Profiles.Save(PresetFile);
        w.User.Rebinding.ResetAll();
        w.Tick();
    }

    // A user whose configuration offers the preset above, as w.preset_user.
    private static void Presets(ParityWorld w)
    {
        Saved(w);
        var config = new EnhancedInputConfig { ProfilePresets = new[] { PresetFile } };
        var user = w.Track(w.Host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = ParityWorld.ProfileId + "_presets", Configuration = config }));
        user.Name = "p3";
        user.PushContext(w.Game);
        w.Add("preset_user", user);
        w.Tick();
    }

    private static object ProfileState(ParityWorld w)
        => new object[] { Fields(w.User.Rebinding.GetSlots()), w.User.Profiles.LastLoadStatus, w.User.Profiles.LastLoadWarnings };

    // The default profile's text, and the file deleted: it lies outside the scratch folder.
    private static object DefaultFileText(ParityWorld w)
    {
        var text = FileText(DefaultProfileFile);
        DeleteDefaultProfile();
        return text;
    }

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindProfiles()
    {
        static void ClosedSaved(ParityWorld w)
        {
            Saved(w);
            w.User.Close();
        }

        yield return Case.Same("InputUserProfiles.get_user", "profiles.get_user", w => w.User.Profiles.User, "return w.user.profiles.get_user()", Slots);
        yield return Case.Many(new[] { "InputUserProfiles.get_id", "InputUserProfiles.is_id_persistent", "InputUserProfiles.get_default_path", "InputUserProfiles.get_folder" },
            "a profile's id and paths",
            w => new object[] { w.User.Profiles.Id, w.User.Profiles.IsIdPersistent, w.User.Profiles.DefaultPath, w.User.Profiles.Folder },
            "var p = w.user.profiles\nreturn [p.get_id(), p.is_id_persistent(), p.get_default_path(), p.get_folder()]", Slots);
        yield return Case.Many(new[] { "InputUserProfiles.get_id", "InputUserProfiles.is_id_persistent", "InputUserProfiles.get_default_path", "InputUserProfiles.get_folder" },
            "a profile's id and paths, the id made from the slot",
            w =>
            {
                // The id names the host's instance, which differs between the two worlds: compared by its shape.
                var p = ((InputUser)w.Objects["anon"]).Profiles;
                return new object[] { p.Id.StartsWith("user_"), p.IsIdPersistent, p.DefaultPath == $"user://input/{p.Id}.json", p.Folder == $"user://input/{p.Id}" };
            },
            "var p = w.anon.profiles\nreturn [p.get_id().begins_with(\"user_\"), p.is_id_persistent(), p.get_default_path() == \"user://input/%s.json\" % p.get_id(), p.get_folder() == \"user://input/\" + p.get_id()]",
            w => w.Add("anon", w.Track(w.Host.CreateUser(InputRoute.Manual()))));
        yield return Case.Many(new[] { "InputUserProfiles.get_id", "InputUserProfiles.is_id_persistent", "InputUserProfiles.get_default_path", "InputUserProfiles.get_folder" },
            "a profile's id and paths on a closed user",
            w => new object[] { w.User.Profiles.Id, w.User.Profiles.IsIdPersistent, w.User.Profiles.DefaultPath, w.User.Profiles.Folder },
            "var p = w.user.profiles\nreturn [p.get_id(), p.is_id_persistent(), p.get_default_path(), p.get_folder()]", Closed);

        yield return Case.Same("InputUserProfiles.save", "save to a path",
            w => w.User.Profiles.Save(ProfileFile), $"return w.user.profiles.save(\"{ProfileFile}\")", Rebound,
            observe: w => FileText(ProfileFile));
        yield return Case.Same("InputUserProfiles.save", "save to the default path",
            w => w.User.Profiles.Save(), "return w.user.profiles.save(\"\")", Rebound, observe: DefaultFileText);
        yield return Case.Same("InputUserProfiles.save", "save to a blank path",
            w => w.User.Profiles.Save("   "), "return w.user.profiles.save(\"   \")", Rebound);
        yield return Case.Same("InputUserProfiles.save", "save on a closed user",
            w => w.User.Profiles.Save(ProfileFile), $"return w.user.profiles.save(\"{ProfileFile}\")", Closed,
            observe: w => FileText(ProfileFile), neutral: (int)Error.Unavailable);

        yield return Case.Same("InputUserProfiles.load", "load a saved profile",
            w => w.User.Profiles.Load(ProfileFile), $"return w.user.profiles.load(\"{ProfileFile}\")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load the default path, never saved",
            w => w.User.Profiles.Load(), "return w.user.profiles.load(\"\")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load the default path, saved",
            w => w.User.Profiles.Load(), "return w.user.profiles.load(\"\")",
            w =>
            {
                Rebound(w);
                w.User.Profiles.Save();
                w.User.Rebinding.ResetAll();
            },
            observe: w => new[] { ProfileState(w), DefaultFileText(w) });
        yield return Case.Same("InputUserProfiles.load", "load a file that is not JSON",
            w => w.User.Profiles.Load(RebindScratch + "/bad.json"), $"return w.user.profiles.load(\"{RebindScratch}/bad.json\")",
            w =>
            {
                Saved(w);
                WriteText(RebindScratch + "/bad.json", "this is not { json");
            },
            observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load JSON that is not a profile",
            w => w.User.Profiles.Load(RebindScratch + "/other.json"), $"return w.user.profiles.load(\"{RebindScratch}/other.json\")",
            w =>
            {
                Saved(w);
                WriteText(RebindScratch + "/other.json", "[1, 2, 3]");
            },
            observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load a profile with an entry it skips",
            w => w.User.Profiles.Load(RebindScratch + "/odd.json"), $"return w.user.profiles.load(\"{RebindScratch}/odd.json\")",
            w =>
            {
                Saved(w);
                // An entry without an id and one whose source does not read go first; the saved entries still load.
                var text = Regex.Replace(FileText(ProfileFile), "\"overrides\":\\s*\\[", "\"overrides\": [{\"source\": null}, {\"id\": \"jump_pad\", \"source\": 5}, ");
                WriteText(RebindScratch + "/odd.json", text);
            },
            observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load a blank path",
            w => w.User.Profiles.Load("  "), "return w.user.profiles.load(\"  \")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load", "load on a closed user",
            w => w.User.Profiles.Load(ProfileFile), $"return w.user.profiles.load(\"{ProfileFile}\")", ClosedSaved);

        yield return Case.Many(new[] { "InputUserProfiles.get_last_load_status", "InputUserProfiles.get_last_load_warnings" }, "the last load's report",
            w => new object[] { w.User.Profiles.LastLoadStatus, w.User.Profiles.LastLoadWarnings },
            "return [w.user.profiles.get_last_load_status(), w.user.profiles.get_last_load_warnings()]",
            w =>
            {
                Saved(w);
                WriteText(RebindScratch + "/other.json", "[1, 2, 3]");
                w.User.Profiles.Load(RebindScratch + "/other.json");
            });
        yield return Case.Many(new[] { "InputUserProfiles.get_last_load_status", "InputUserProfiles.get_last_load_warnings" }, "the last load's report before any",
            w => new object[] { w.User.Profiles.LastLoadStatus, w.User.Profiles.LastLoadWarnings },
            "return [w.user.profiles.get_last_load_status(), w.user.profiles.get_last_load_warnings()]", Slots);

        yield return Case.Same("InputUserProfiles.save_as", "save_as a name",
            w => w.User.Profiles.SaveAs("beta"), "return w.user.profiles.save_as(\"beta\")", Rebound,
            observe: w => new object[] { FileText(RebindScratch + "/beta.json"), w.User.Profiles.List() });
        yield return Case.Same("InputUserProfiles.save_as", "save_as a name with a separator",
            w => w.User.Profiles.SaveAs("a/b"), "return w.user.profiles.save_as(\"a/b\")", Rebound, observe: w => w.User.Profiles.List());
        yield return Case.Same("InputUserProfiles.save_as", "save_as no name",
            w => w.User.Profiles.SaveAs(""), "return w.user.profiles.save_as(\"\")", Rebound, observe: w => w.User.Profiles.List());
        yield return Case.Same("InputUserProfiles.save_as", "save_as on a closed user",
            w => w.User.Profiles.SaveAs("beta"), "return w.user.profiles.save_as(\"beta\")", Closed, neutral: (int)Error.Unavailable,
            observe: w => FileText(RebindScratch + "/beta.json"));
        yield return Case.Same("InputUserProfiles.list", "list the named profiles",
            w => w.User.Profiles.List(), "return w.user.profiles.list()",
            w =>
            {
                Saved(w);
                w.User.Profiles.SaveAs("beta");
            });
        yield return Case.Same("InputUserProfiles.list", "list on a closed user",
            w => w.User.Profiles.List(), "return w.user.profiles.list()", ClosedSaved);

        yield return Case.Same("InputUserProfiles.load_named", "load_named a saved name",
            w => w.User.Profiles.LoadNamed("alpha"), "return w.user.profiles.load_named(\"alpha\")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load_named", "load_named a name never saved",
            w => w.User.Profiles.LoadNamed("gamma"), "return w.user.profiles.load_named(\"gamma\")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load_named", "load_named a name no profile can have",
            w => w.User.Profiles.LoadNamed("../alpha"), "return w.user.profiles.load_named(\"../alpha\")", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.load_named", "load_named on a closed user",
            w => w.User.Profiles.LoadNamed("alpha"), "return w.user.profiles.load_named(\"alpha\")", ClosedSaved);

        yield return Case.Same("InputUserProfiles.delete", "delete a named profile",
            w => w.User.Profiles.Delete("alpha"), "return w.user.profiles.delete(\"alpha\")", Saved, observe: w => w.User.Profiles.List());
        yield return Case.Same("InputUserProfiles.delete", "delete a name never saved",
            w => w.User.Profiles.Delete("gamma"), "return w.user.profiles.delete(\"gamma\")", Saved, observe: w => w.User.Profiles.List());
        yield return Case.Same("InputUserProfiles.delete", "delete a name no profile can have",
            w => w.User.Profiles.Delete("a:b"), "return w.user.profiles.delete(\"a:b\")", Saved, observe: w => w.User.Profiles.List());
        yield return Case.Same("InputUserProfiles.delete", "delete on a closed user",
            w => w.User.Profiles.Delete("alpha"), "return w.user.profiles.delete(\"alpha\")", ClosedSaved, neutral: (int)Error.Unavailable,
            observe: w => FileText(RebindScratch + "/alpha.json") != "<no file>");


        yield return Case.Same("InputUserProfiles.get_presets", "get_presets of a configuration",
            w => ((InputUser)w.Objects["preset_user"]).Profiles.GetPresets(), "return w.preset_user.profiles.get_presets()", Presets);
        yield return Case.Same("InputUserProfiles.get_presets", "get_presets with no configuration",
            w => w.User.Profiles.GetPresets(), "return w.user.profiles.get_presets()", Presets);
        yield return Case.Same("InputUserProfiles.apply_preset", "apply_preset by name",
            w => ((InputUser)w.Objects["preset_user"]).Profiles.ApplyPreset("arcade"), "return w.preset_user.profiles.apply_preset(\"arcade\", false)", Presets,
            observe: w => Fields(((InputUser)w.Objects["preset_user"]).Rebinding.GetSlots()));
        yield return Case.Same("InputUserProfiles.apply_preset", "apply_preset by path",
            w => w.User.Profiles.ApplyPreset(PresetFile, true), $"return w.user.profiles.apply_preset(\"{PresetFile}\", true)", Saved, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.apply_preset", "apply_preset of an unknown name",
            w => w.User.Profiles.ApplyPreset("no_such_preset"), "return w.user.profiles.apply_preset(\"no_such_preset\", false)", Presets, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.apply_preset", "apply_preset of a blank name",
            w => w.User.Profiles.ApplyPreset(""), "return w.user.profiles.apply_preset(\"\", false)", Presets, observe: ProfileState);
        yield return Case.Same("InputUserProfiles.apply_preset", "apply_preset on a closed user",
            w => w.User.Profiles.ApplyPreset(PresetFile), $"return w.user.profiles.apply_preset(\"{PresetFile}\", false)", ClosedSaved);

    }

    // ------------------------------------------------------------------
    //  Ownership
    // ------------------------------------------------------------------

    // A structured action owned explicitly, grip, bound in the context hands as "left" (G) and "right" (H).
    private static void Hands(ParityWorld w)
    {
        var grip = EnhancedInputAction.Custom("grip");
        grip.Ownership = BindingOwnership.Explicit;
        var hands = Make.Context("hands", Make.Bind(grip, Key.G), Make.Bind(grip, Key.H));
        hands.Bindings[0].Id = "left";
        hands.Bindings[1].Id = "right";
        w.User.PushContext(hands);
        w.Add("grip", grip).Add("hands", hands);
        w.Tick();
    }

    private static EnhancedInputAction Grip(ParityWorld w) => (EnhancedInputAction)w.Objects["grip"];
    private static EnhancedInputMappingContext HandsOf(ParityWorld w) => (EnhancedInputMappingContext)w.Objects["hands"];

    private static object Owner(ExplicitOwner o) => ApprovedSchema.Owner(o);

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindOwnership()
    {
        static void Left(ParityWorld w)
        {
            Hands(w);
            w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(HandsOf(w), "left"));
            w.Tick();
        }

        static void ClosedHands(ParityWorld w)
        {
            Left(w);
            w.User.Close();
        }

        static object Observed(ParityWorld w) => Owner(w.User.Ownership.Get(Grip(w)));

        yield return Case.Same("InputUserOwnership.get_user", "ownership.get_user", w => w.User.Ownership.User, "return w.user.ownership.get_user()", Hands);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding by resources",
            w => RebindOk(() => w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(HandsOf(w), "right"))),
            "return w.user.ownership.select_binding(w.grip, w.hands, \"right\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding by names",
            w => RebindOk(() => w.User.Ownership.SelectBinding(w.User.FindAction("grip"), new BindingAddress(w.User.FindContext("hands"), "right"))),
            "return w.user.ownership.select_binding(\"grip\", \"hands\", \"right\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding of an unknown binding id",
            w => RebindOk(() => w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(HandsOf(w), "middle"))),
            "return w.user.ownership.select_binding(w.grip, w.hands, \"middle\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding of no binding id",
            w => RebindOk(() => w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(HandsOf(w), ""))),
            "return w.user.ownership.select_binding(w.grip, w.hands, \"\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding of an action not owned explicitly",
            w => RebindOk(() => w.User.Ownership.SelectBinding(w.Jump, new BindingAddress(w.Game, "left"))),
            "return w.user.ownership.select_binding(w.jump, w.game, \"left\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding of an unknown action",
            w => RebindOk(() => w.User.Ownership.SelectBinding(w.User.FindAction("no_such_action"), new BindingAddress(HandsOf(w), "left"))),
            "return w.user.ownership.select_binding(\"no_such_action\", w.hands, \"left\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding in an unknown context",
            w => RebindOk(() => w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(w.User.FindContext("no_such_context"), "left"))),
            "return w.user.ownership.select_binding(w.grip, \"no_such_context\", \"left\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_binding", "select_binding on a closed user",
            w => RebindOk(() => w.User.Ownership.SelectBinding(Grip(w), new BindingAddress(HandsOf(w), "right"))),
            "return w.user.ownership.select_binding(w.grip, w.hands, \"right\")", ClosedHands, observe: Observed);

        yield return Case.Same("InputUserOwnership.select_injection", "select_injection",
            w => RebindOk(() => w.User.Ownership.SelectInjection(Grip(w))), "return w.user.ownership.select_injection(w.grip)", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_injection", "select_injection of an action not owned explicitly",
            w => RebindOk(() => w.User.Ownership.SelectInjection(w.Jump)), "return w.user.ownership.select_injection(\"jump\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.select_injection", "select_injection of an unknown action",
            w => RebindOk(() => w.User.Ownership.SelectInjection(w.User.FindAction("no_such_action"))), "return w.user.ownership.select_injection(\"no_such_action\")", Left);
        yield return Case.Same("InputUserOwnership.select_injection", "select_injection on a closed user",
            w => RebindOk(() => w.User.Ownership.SelectInjection(Grip(w))), "return w.user.ownership.select_injection(w.grip)", ClosedHands, observe: Observed);

        yield return Case.Same("InputUserOwnership.clear", "ownership.clear",
            w => RebindOk(() => w.User.Ownership.Clear(Grip(w))), "return w.user.ownership.clear(w.grip)", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.clear", "ownership.clear of an unknown action",
            w => RebindOk(() => w.User.Ownership.Clear(w.User.FindAction("no_such_action"))), "return w.user.ownership.clear(\"no_such_action\")", Left, observe: Observed);
        yield return Case.Same("InputUserOwnership.clear", "ownership.clear on a closed user",
            w => RebindOk(() => w.User.Ownership.Clear(Grip(w))), "return w.user.ownership.clear(w.grip)", ClosedHands, observe: Observed);

        yield return Case.Same("InputUserOwnership.get_owner", "get_owner of a selected binding",
            w => Owner(w.User.Ownership.Get(Grip(w))), "return w.user.ownership.get_owner(w.grip)", Left);
        yield return Case.Same("InputUserOwnership.get_owner", "get_owner of injected input",
            w => Owner(w.User.Ownership.Get(Grip(w))), "return w.user.ownership.get_owner(\"grip\")",
            w =>
            {
                Hands(w);
                w.User.Ownership.SelectInjection(Grip(w));
            });
        yield return Case.Same("InputUserOwnership.get_owner", "get_owner with none selected",
            w => Owner(w.User.Ownership.Get(Grip(w))), "return w.user.ownership.get_owner(w.grip)", Hands);
        yield return Case.Same("InputUserOwnership.get_owner", "get_owner of an unknown action",
            w => Owner(w.User.Ownership.Get(w.User.FindAction("no_such_action"))), "return w.user.ownership.get_owner(\"no_such_action\")", Left,
            neutral: Owner(default));
        yield return Case.Same("InputUserOwnership.get_owner", "get_owner on a closed user",
            w => Owner(w.User.Ownership.Get(Grip(w))), "return w.user.ownership.get_owner(w.grip)", ClosedHands);
    }

    // ------------------------------------------------------------------
    //  Recording and replay
    // ------------------------------------------------------------------

    private const string RecordingFile = RebindScratch + "/take.json";

    // A recording of Space pressed for two ticks and let go, saved to RecordingFile.
    private static void Recorded(ParityWorld w)
    {
        Slots(w);
        MakeScratch();
        w.User.Recording.Start("take one");
        w.Press(w.User, Key.Space, true);
        w.Tick();
        w.Press(w.User, Key.Space, false);
        w.Tick();
        w.User.Recording.Stop().Save(RecordingFile);
        w.Tick();
    }

    private static void Recording(ParityWorld w)
    {
        Slots(w);
        MakeScratch();
        w.User.Recording.Start("take one");
        w.Press(w.User, Key.Space, true);
        w.Press(w.User, Key.Space, false);
    }

    private static void Replaying(ParityWorld w)
    {
        Recorded(w);
        w.User.Recording.StartReplay(InputRecording.Load(RecordingFile));
        w.Tick();
        w.Tick();
    }

    // What a recording's file holds, as text.
    private static object RecordingText(ParityWorld w) => FileText(RebindScratch + "/out.json");

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindRecording()
    {
        static object Stop(ParityWorld w, string path)
        {
            var recording = w.User.Recording.Stop();
            if (recording == null) return Error.DoesNotExist;
            return string.IsNullOrEmpty(path) ? Error.Ok : recording.Save(path);
        }

        static object Replay(ParityWorld w, string path) => RebindOk(() => w.User.Recording.StartReplay(InputRecording.Load(path)));

        yield return Case.Same("InputUserRecording.get_user", "recording.get_user", w => w.User.Recording.User, "return w.user.recording.get_user()", Slots);
        yield return Case.Same("InputUserRecording.start", "start recording",
            w => w.User.Recording.Start("take two") != null, "return w.user.recording.start(\"take two\")", Slots,
            observe: w => w.User.Recording.IsRecording);
        yield return Case.Same("InputUserRecording.start", "start recording with no notes",
            w => w.User.Recording.Start() != null, "return w.user.recording.start(\"\")", Slots, observe: w => w.User.Recording.IsRecording);
        yield return Case.Same("InputUserRecording.start", "start while recording",
            w => w.User.Recording.Start("again") != null, "return w.user.recording.start(\"again\")", Recording,
            observe: w => new object[] { w.User.Recording.IsRecording, Stop(w, RebindScratch + "/out.json"), RecordingText(w) });
        yield return Case.Same("InputUserRecording.start", "start on a closed user",
            w => w.User.Recording.Start("take two") != null, "return w.user.recording.start(\"take two\")", Closed);
        yield return Case.Same("InputUserRecording.is_recording", "is_recording while recording",
            w => w.User.Recording.IsRecording, "return w.user.recording.is_recording()", Recording);

        yield return Case.Same("InputUserRecording.stop", "stop and save",
            w => Stop(w, RebindScratch + "/out.json"), $"return w.user.recording.stop(\"{RebindScratch}/out.json\")", Recording,
            observe: w => new object[] { w.User.Recording.IsRecording, RecordingText(w) });
        yield return Case.Same("InputUserRecording.stop", "stop and drop",
            w => Stop(w, ""), "return w.user.recording.stop(\"\")", Recording, observe: w => w.User.Recording.IsRecording);
        yield return Case.Same("InputUserRecording.stop", "stop with nothing recorded",
            w => Stop(w, RebindScratch + "/out.json"), $"return w.user.recording.stop(\"{RebindScratch}/out.json\")", Slots, observe: RecordingText);
        yield return Case.Same("InputUserRecording.stop", "stop on a closed user",
            w => Stop(w, RebindScratch + "/out.json"), $"return w.user.recording.stop(\"{RebindScratch}/out.json\")",
            w =>
            {
                Recording(w);
                w.User.Close();
            },
            neutral: (int)Error.Unavailable, observe: RecordingText);

        yield return Case.Many(new[] { "InputUserRecording.replay_file", "InputUserRecording.is_replaying", "InputUserRecording.get_replay_position" },
            "replay_file plays a recording to its end",
            w =>
            {
                var started = Replay(w, RecordingFile);
                var seen = new List<object>();
                for (int i = 0; i < 6; i++)
                {
                    w.Tick();
                    seen.Add(new object[] { w.User.Recording.IsReplaying, w.User.Recording.ReplayPosition, w.User.IsTriggered(w.Jump) });
                }
                return new[] { started, seen };
            },
            $"var started = w.user.recording.replay_file(\"{RecordingFile}\")\nvar seen := []\nfor i in 6:\n\tw.host.tick(1.0 / 60)\n\tseen.append([w.user.recording.is_replaying(), w.user.recording.get_replay_position(), w.user.is_triggered(w.jump)])\nreturn [started, seen]",
            Recorded);
        yield return Case.Same("InputUserRecording.replay_file", "replay_file of a missing file",
            w => Replay(w, RebindScratch + "/none.json"), $"return w.user.recording.replay_file(\"{RebindScratch}/none.json\")", Recorded,
            observe: w => w.User.Recording.IsReplaying);
        yield return Case.Same("InputUserRecording.replay_file", "replay_file of a file that is not a recording",
            w => Replay(w, ProfileFile), $"return w.user.recording.replay_file(\"{ProfileFile}\")",
            w =>
            {
                Recorded(w);
                w.User.Profiles.Save(ProfileFile);
            },
            observe: w => w.User.Recording.IsReplaying);
        yield return Case.Same("InputUserRecording.replay_file", "replay_file on a closed user",
            w => Replay(w, RecordingFile), $"return w.user.recording.replay_file(\"{RecordingFile}\")",
            w =>
            {
                Recorded(w);
                w.User.Close();
            });
        yield return Case.Many(new[] { "InputUserRecording.is_replaying", "InputUserRecording.get_replay_position" }, "a replay two ticks in",
            w => new object[] { w.User.Recording.IsReplaying, w.User.Recording.ReplayPosition },
            "return [w.user.recording.is_replaying(), w.user.recording.get_replay_position()]", Replaying);
        yield return Case.Same("InputUserRecording.stop_replay", "stop_replay",
            w => RebindOk(w.User.Recording.StopReplay), "return w.user.recording.stop_replay()", Replaying,
            observe: w => new object[] { w.User.Recording.IsReplaying, w.User.Recording.ReplayPosition });
        yield return Case.Same("InputUserRecording.stop_replay", "stop_replay with none running",
            w => RebindOk(w.User.Recording.StopReplay), "return w.user.recording.stop_replay()", Recorded);
        yield return Case.Same("InputUserRecording.stop_replay", "stop_replay on a closed user",
            w => RebindOk(w.User.Recording.StopReplay), "return w.user.recording.stop_replay()",
            w =>
            {
                Replaying(w);
                w.User.Close();
            });
    }

    // ------------------------------------------------------------------
    //  Diagnostics
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> RebindDiagnostics()
    {
        static void Pressed(ParityWorld w)
        {
            Slots(w);
            w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:x"));
            w.Press(w.User, Key.X, true, 0.02);
            w.Tick(0.03);
        }

        static void Profiling(ParityWorld w)
        {
            Pressed(w);
            w.User.Diagnostics.StartProfiling(8);
            w.Tick();
            w.Tick();
        }

        // What a saved profiler file says that does not depend on timing: its keys and how many ticks it kept.
        static object ProfilerFile(ParityWorld w)
        {
            var text = FileText(RebindScratch + "/profile.json");
            if (text == "<no file>") return text;
            var parsed = Json.ParseString(text);
            if (parsed.VariantType != Variant.Type.Dictionary) return "not a dictionary: " + text;
            var d = parsed.AsGodotDictionary();
            return d.Keys.Select(k => k.AsString()).OrderBy(k => k, StringComparer.Ordinal).Select(k => k + ":" + d[k].VariantType).ToList();
        }

        static object StopProfiling(ParityWorld w, string path)
        {
            var profiler = w.User.Diagnostics.StopProfiling();
            if (profiler == null) return Error.DoesNotExist;
            if (string.IsNullOrEmpty(path)) return Error.Ok;
            MakeScratch();
            using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
            if (f == null) return Godot.FileAccess.GetOpenError();
            f.StoreString(profiler.ToJson());
            return Error.Ok;
        }

        static object Counters(ParityWorld w)
        {
            var d = w.User.Diagnostics;
            return new object[] { (long)d.TickCount, d.LastDelta, d.LastTickSteps, d.PlanCompileCount, d.ReentrantTicksIgnored, d.InputTime, d.IsTreePaused };
        }

        const string CountersGd = "var d = w.user.diagnostics\nreturn [d.get_tick_count(), d.get_last_delta(), d.get_last_tick_steps(), d.get_plan_compile_count(), d.get_reentrant_ticks_ignored(), d.get_input_time(), d.is_tree_paused()]";
        string[] counters = { "InputUserDiagnostics.get_tick_count", "InputUserDiagnostics.get_last_delta", "InputUserDiagnostics.get_last_tick_steps",
                              "InputUserDiagnostics.get_plan_compile_count", "InputUserDiagnostics.get_reentrant_ticks_ignored",
                              "InputUserDiagnostics.get_input_time", "InputUserDiagnostics.is_tree_paused" };

        yield return Case.Same("InputUserDiagnostics.get_user", "diagnostics.get_user", w => w.User.Diagnostics.User, "return w.user.diagnostics.get_user()", Slots);
        yield return Case.Same("InputUserDiagnostics.describe_state", "describe_state of every action",
            w => w.User.Diagnostics.DescribeState(), "return w.user.diagnostics.describe_state(false)", Pressed);
        yield return Case.Same("InputUserDiagnostics.describe_state", "describe_state of the active actions",
            w => w.User.Diagnostics.DescribeState(true), "return w.user.diagnostics.describe_state(true)", Pressed);
        yield return Case.Same("InputUserDiagnostics.describe_state", "describe_state during a capture",
            w => w.User.Diagnostics.DescribeState(), "return w.user.diagnostics.describe_state(false)",
            w =>
            {
                Pressed(w);
                w.User.Rebinding.BeginCapture("fire_key");
            });
        yield return Case.Same("InputUserDiagnostics.describe_state", "describe_state on a closed user",
            w => w.User.Diagnostics.DescribeState(), "return w.user.diagnostics.describe_state(false)",
            w =>
            {
                Pressed(w);
                w.User.Close();
            });

        yield return Case.Many(counters, "the tick counters after a press", Counters, CountersGd, Pressed);
        yield return Case.Many(counters, "the tick counters with a tick from inside a tick",
            Counters, CountersGd,
            w =>
            {
                Pressed(w);
                bool once = false;
                w.User.ActionTriggered += _ =>
                {
                    if (once) return;
                    once = true;
                    w.User.State.Runtime.Tick(1.0 / 60);
                };
                w.Press(w.User, Key.X, false);
                w.Press(w.User, Key.X, true);
            });
        yield return Case.Many(counters, "the tick counters on a closed user", Counters, CountersGd,
            w =>
            {
                Pressed(w);
                w.User.Close();
            });

        yield return Case.Same("InputUserDiagnostics.start_profiling", "start_profiling",
            w => w.User.Diagnostics.StartProfiling(16) != null, "return w.user.diagnostics.start_profiling(16)", Pressed,
            observe: w =>
            {
                w.Tick();
                return new object[] { w.User.Diagnostics.IsProfiling, w.User.Diagnostics.Profiler?.Capacity };
            });
        yield return Case.Same("InputUserDiagnostics.start_profiling", "start_profiling with no room",
            w => w.User.Diagnostics.StartProfiling(0) != null, "return w.user.diagnostics.start_profiling(0)", Pressed,
            observe: w => new object[] { w.User.Diagnostics.IsProfiling, w.User.Diagnostics.Profiler?.Capacity });
        yield return Case.Same("InputUserDiagnostics.start_profiling", "start_profiling with a negative capacity",
            w => w.User.Diagnostics.StartProfiling(-5) != null, "return w.user.diagnostics.start_profiling(-5)", Pressed,
            observe: w => new object[] { w.User.Diagnostics.IsProfiling, w.User.Diagnostics.Profiler?.Capacity });
        yield return Case.Same("InputUserDiagnostics.start_profiling", "start_profiling on a closed user",
            w => w.User.Diagnostics.StartProfiling(16) != null, "return w.user.diagnostics.start_profiling(16)",
            w =>
            {
                Pressed(w);
                w.User.Close();
            });
        yield return Case.Same("InputUserDiagnostics.is_profiling", "is_profiling while profiling",
            w => w.User.Diagnostics.IsProfiling, "return w.user.diagnostics.is_profiling()", Profiling);
        yield return Case.Same("InputUserDiagnostics.stop_profiling", "stop_profiling and save",
            w => StopProfiling(w, RebindScratch + "/profile.json"), $"return w.user.diagnostics.stop_profiling(\"{RebindScratch}/profile.json\")", Profiling,
            observe: w => new[] { w.User.Diagnostics.IsProfiling, ProfilerFile(w) });
        yield return Case.Same("InputUserDiagnostics.stop_profiling", "stop_profiling and drop",
            w => StopProfiling(w, ""), "return w.user.diagnostics.stop_profiling(\"\")", Profiling, observe: w => w.User.Diagnostics.IsProfiling);
        yield return Case.Same("InputUserDiagnostics.stop_profiling", "stop_profiling with none running",
            w => StopProfiling(w, RebindScratch + "/profile.json"), $"return w.user.diagnostics.stop_profiling(\"{RebindScratch}/profile.json\")", Pressed,
            observe: ProfilerFile);
        yield return Case.Same("InputUserDiagnostics.stop_profiling", "stop_profiling on a closed user",
            w => StopProfiling(w, RebindScratch + "/profile.json"), $"return w.user.diagnostics.stop_profiling(\"{RebindScratch}/profile.json\")",
            w =>
            {
                Profiling(w);
                w.User.Close();
            },
            neutral: (int)Error.Unavailable, observe: ProfilerFile);

        yield return Case.Same("InputUserDiagnostics.start_hardware_monitor", "start_hardware_monitor",
            w => w.User.Diagnostics.StartHardwareMonitor() != null, "return w.user.diagnostics.start_hardware_monitor()", Pressed,
            observe: w => w.User.Diagnostics.HardwareMonitor != null);
        yield return Case.Same("InputUserDiagnostics.start_hardware_monitor", "start_hardware_monitor on a closed user",
            w => w.User.Diagnostics.StartHardwareMonitor() != null, "return w.user.diagnostics.start_hardware_monitor()", Closed);
        yield return Case.Same("InputUserDiagnostics.stop_hardware_monitor", "stop_hardware_monitor",
            w => w.User.Diagnostics.StopHardwareMonitor() != null, "return w.user.diagnostics.stop_hardware_monitor()",
            w =>
            {
                Pressed(w);
                w.User.Diagnostics.StartHardwareMonitor();
            },
            observe: w => w.User.Diagnostics.HardwareMonitor != null);
        yield return Case.Same("InputUserDiagnostics.stop_hardware_monitor", "stop_hardware_monitor with none running",
            w => w.User.Diagnostics.StopHardwareMonitor() != null, "return w.user.diagnostics.stop_hardware_monitor()", Pressed);
        yield return Case.Same("InputUserDiagnostics.stop_hardware_monitor", "stop_hardware_monitor on a closed user",
            w => w.User.Diagnostics.StopHardwareMonitor() != null, "return w.user.diagnostics.stop_hardware_monitor()", Closed);
    }
}
