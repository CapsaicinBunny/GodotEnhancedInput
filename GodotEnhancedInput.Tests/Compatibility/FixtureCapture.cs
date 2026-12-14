using System.Globalization;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Writes the compatibility fixtures of the version it is built with: its saved schema
/// (<see cref="SavedSchema"/>), one resource file per saved resource type and one scene per saved node type, every
/// stored property set to a value that is not its default, the values each file holds (values.txt), and one file of
/// each JSON format. tools/compat/capture-fixtures.sh copies this file and <see cref="SavedSchema"/> into the test
/// project of a tagged version and runs <see cref="Capture"/> there, so the fixtures are what that version really saved.
/// </summary>
/// <remarks>
/// Only Godot, reflection and the test helpers every version has (Rig, Make) may be used here: nothing of the plugin's
/// API but the few calls in <see cref="CaptureJson"/>, which every captured version shares.
/// </remarks>
[Collection("Godot")]
public class FixtureCapture
{
    /// <summary>Writes the fixtures into the folder named by GEI_CAPTURE_DIR; does nothing without it.</summary>
    [Fact]
    public void Capture()
    {
        string folder = System.Environment.GetEnvironmentVariable("GEI_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(folder)) CaptureInto(folder);
    }

    /// <summary>Writes the fixtures of the code it runs in into <paramref name="folder"/> (an absolute path).</summary>
    internal static void CaptureInto(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "schema.txt"), SavedSchema.Write(SavedSchema.Read()));

        var values = new StringBuilder();
        foreach (var type in SavedSchema.SavedTypes())
        {
            var obj = (GodotObject)Activator.CreateInstance(type);
            try
            {
                FillWithValues(obj);
                bool node = obj is Node;
                string file = System.IO.Path.Combine(folder, node ? "scenes" : "resources", type.Name + (node ? ".tscn" : ".tres"));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                Error saved;
                if (obj is Node n)
                {
                    using var scene = new PackedScene();
                    var packed = scene.Pack(n);
                    saved = packed != Error.Ok ? packed : ResourceSaver.Save(scene, file);
                }
                else saved = ResourceSaver.Save((Resource)obj, file);
                if (saved != Error.Ok)
                {
                    Console.WriteLine($"[FixtureCapture] {type.Name} was not saved: {saved}");
                    continue;
                }
                foreach (var line in SavedValues.Of(obj)) values.Append(type.Name).Append('.').Append(line).Append('\n');
            }
            finally { SavedSchema.Free(obj); }
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "values.txt"), values.ToString());
        CaptureJson(System.IO.Path.Combine(folder, "json"));
    }

    // One file of each JSON format, through the API every captured version has.
    private static void CaptureJson(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        var profile = new InputProfile { Name = "fixture" };
        profile.SetOverride("act_jump", InputSource.ForKey(Key.J));
        profile.SetOverride("act_fire", InputSource.ForMouseButton(MouseButton.Right));
        profile.SetOverride("act_crouch", null);
        profile.SetSetting("look_sensitivity", 1.75);
        profile.SetFlag("invert_y", true);
        profile.Layout = "fx_layout";
        // One override of every kind of source, every stored property set: JSON stores enum members by name (unlike
        // resources, which store numbers), so renaming any member a profile can hold must show up as a fixture that
        // no longer writes back the same.
        foreach (SourceKind kind in Enum.GetValues<SourceKind>())
        {
            var source = new InputSource();
            FillWithValues(source);
            source.Set("Kind", (int)kind);
            source.Set("RawIndex", -1);   // a raw index replaces the named joypad axis or button: keep the names in play
            profile.SetOverride("kind_" + kind.ToString().ToLowerInvariant(), source);
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "profile.json"), profile.ToJson());

        var layout = new TouchLayout { Scale = 1.25f, Opacity = 0.6f };
        layout.Rects["jump"] = new Rect2(10, 20, 64, 48);
        layout.Rects["stick"] = new Rect2(-5.5f, 300, 128, 128);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "touch_layout.json"), layout.ToJson());

        var jump = Make.Action("jump");
        var move = Make.Action("move", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("fixture", Make.Bind(jump, Key.Space),
            Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))));
        rig.Tick();
        rig.Player.StartRecording();
        rig.Player.StartProfiling();
        rig.Press(Key.Space).Tick().Press(Key.W).Press(Key.D).Tick(2).Release(Key.Space).Tick().Release(Key.W).Tick(1, 0.05);
        rig.Player.ClearRawInput(InputEndReason.FocusLost);
        rig.Tick();
        var recording = rig.Player.StopRecording();
        recording.Notes = "fixture";
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "recording.json"), recording.ToJson());
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "profiler_trace.json"), rig.Player.StopProfiling().ToJson());
    }

    // ---- values that are not the defaults -----------------------------------------------------------------------------

    /// <summary>Sets every stored property of <paramref name="obj"/> to a value unlike its default, where one can be made.</summary>
    internal static void FillWithValues(GodotObject obj)
    {
        foreach (var info in SavedSchema.StoredProperties(obj))
        {
            string name = (string)info["name"];
            var value = ValueFor(obj.Get(name), (Variant.Type)(int)info["type"], (PropertyHint)(int)info["hint"], (string)info["hint_string"], name,
                                 SavedSchema.HeldType(obj.GetType(), name));
            if (value.VariantType == Variant.Type.Nil) continue;
            try { obj.Set(name, value); }
            catch (Exception e) { Console.WriteLine($"[FixtureCapture] {obj.GetType().Name}.{name} kept its default: {e.Message}"); }
        }
    }

    private static Variant ValueFor(Variant current, Variant.Type type, PropertyHint hint, string hintString, string name, Type held)
    {
        switch (type)
        {
            case Variant.Type.Bool: return !current.AsBool();
            case Variant.Type.Int:
                if (hint == PropertyHint.Enum)
                {
                    // A name without a number takes the one after the previous name's. A closing "Max" or "SdlMax" (Godot's
                    // JoyAxis and JoyButton end with one) is a count, not a value: the member before it is used.
                    long last = current.AsInt64(), next = 0;
                    foreach (var part in hintString.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var pieces = part.Split(':');
                        long value = pieces.Length > 1 && long.TryParse(pieces[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : next;
                        next = value + 1;
                        if (!pieces[0].Trim().EndsWith("Max", StringComparison.Ordinal)) last = value;
                    }
                    return last == current.AsInt64() ? current : last;   // the last value listed
                }
                if (hint == PropertyHint.Flags) return current.AsInt64() == 3 ? 1 : 3;
                return Ranged(current.AsInt64() + 3, hint, hintString, current.AsInt64() - 1);
            case Variant.Type.Float:
                return Ranged(current.AsDouble() + 0.25, hint, hintString, current.AsDouble() - 0.25);
            case Variant.Type.String: return "fx_" + name.ToLowerInvariant();
            case Variant.Type.StringName: return new StringName("fx_" + name.ToLowerInvariant());
            case Variant.Type.Vector2: return new Vector2(1.5f, -2f);
            case Variant.Type.Vector2I: return new Vector2I(3, -4);
            case Variant.Type.Vector3: return new Vector3(0.5f, 1.5f, -2.5f);
            case Variant.Type.Vector3I: return new Vector3I(1, 2, 3);
            case Variant.Type.Vector4: return new Vector4(0.25f, 0.5f, 0.75f, 1f);
            case Variant.Type.Rect2: return new Rect2(4, 8, 16, 32);
            case Variant.Type.Color: return new Color(0.2f, 0.4f, 0.6f, 0.8f);
            case Variant.Type.PackedStringArray: return new[] { "fx_a", "fx_b" };
            case Variant.Type.PackedFloat32Array: return new[] { 0.5f, 1.5f };
            case Variant.Type.PackedInt32Array: return new[] { 2, 5 };
            case Variant.Type.PackedVector2Array: return new[] { new Vector2(0, 0.25f), new Vector2(1, 0.75f) };
            case Variant.Type.Object:
                return held != null ? (Variant)Instance(held) : hint == PropertyHint.ResourceType && Instance(hintString) is { } made ? made : default;
            case Variant.Type.Array:
            {
                if (hint != PropertyHint.TypeString && hint != PropertyHint.ArrayType) return default;
                var array = current.AsGodotArray().Duplicate();
                int colon = hintString.LastIndexOf(':');
                string element = colon >= 0 ? hintString[(colon + 1)..] : hintString;
                if (held != null)
                {
                    if (Instance(held) is not { } typed) return default;
                    array.Add(typed);
                }
                else if (element.Length > 0 && Instance(element) is { } item) array.Add(item);
                else if (hintString.StartsWith("4", StringComparison.Ordinal)) array.Add("fx_item");
                else return default;
                return array;
            }
            default: return default;
        }
    }

    // Inside a "min,max[,step]" range when the property has one.
    private static Variant Ranged(double wanted, PropertyHint hint, string hintString, double otherwise)
    {
        if (hint != PropertyHint.Range) return wanted;
        var parts = hintString.Split(',');
        if (parts.Length < 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double min)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double max)) return wanted;
        if (wanted >= min && wanted <= max) return wanted;
        if (otherwise >= min && otherwise <= max) return otherwise;
        return (min + max) / 2;
    }

    // A new resource of the C# class: the class itself when a saved type, else its first saved subclass by name.
    private static Resource Instance(Type type)
    {
        if (!typeof(Resource).IsAssignableFrom(type)) return null;
        foreach (var saved in SavedSchema.SavedTypes())
            if (type.IsAssignableFrom(saved)) return (Resource)Activator.CreateInstance(saved);
        return type.Assembly == typeof(Resource).Assembly && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null ? Instance(type.Name) : null;
    }

    // A new resource of the named class: a concrete class of the plugin that is or derives from it (the first by
    // name), or an engine class (a Curve with a point, so it is not empty).
    private static Resource Instance(string className)
    {
        Type found = null;
        foreach (var type in SavedSchema.SavedTypes())
            if (typeof(Resource).IsAssignableFrom(type) && (type.Name == className || InheritsFrom(type, className)))
            {
                found = type;
                break;
            }
        if (found != null) return (Resource)Activator.CreateInstance(found);
        if (className == "Curve")
        {
            var curve = new Curve();
            curve.AddPoint(new Vector2(0, 0.1f));
            curve.AddPoint(new Vector2(1, 0.9f));
            return curve;
        }
        return null;
    }

    private static bool InheritsFrom(Type type, string name)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType) if (t.Name == name) return true;
        return false;
    }
}

/// <summary>The stored values of an object as text, one "Property = value" line each, sorted: what values.txt holds.</summary>
internal static class SavedValues
{
    internal static List<string> Of(GodotObject obj)
    {
        var lines = new List<string>();
        foreach (var info in SavedSchema.StoredProperties(obj))
        {
            string name = (string)info["name"];
            lines.Add($"{name} = {Text(obj.Get(name))}");
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>
    /// A value as text that does not change from one run to the next: an object by its class (a resource's own values
    /// are checked as its own fixture), an array item by item, anything else as Godot writes it.
    /// </summary>
    internal static string Text(Variant value)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Nil: return "null";
            case Variant.Type.Object:
                var obj = value.AsGodotObject();
                return obj == null ? "null" : "<" + ClassOf(obj) + ">";
            case Variant.Type.Array:
                var items = new List<string>();
                foreach (var item in value.AsGodotArray()) items.Add(Text(item));
                return "[" + string.Join(", ", items) + "]";
            case Variant.Type.Dictionary:
                var pairs = new List<string>();
                foreach (var pair in value.AsGodotDictionary()) pairs.Add(Text(pair.Key) + ": " + Text(pair.Value));
                pairs.Sort(StringComparer.Ordinal);
                return "{" + string.Join(", ", pairs) + "}";
            default: return GD.VarToStr(value);
        }
    }

    private static string ClassOf(GodotObject obj)
        => obj.GetType().Assembly == SavedSchema.Plugin ? obj.GetType().Name : obj.GetClass();
}
