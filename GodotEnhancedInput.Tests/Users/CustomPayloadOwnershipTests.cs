using Godot;
using GodotEnhancedInput.Tests.Api.Behavior;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The Variant an <see cref="ICustomInputPayload"/> returns from <see cref="ICustomInputPayload.ToVariant"/> stays the
/// payload's (#169 review): the contract gives GDScript's read no ownership of it, so <c>get_custom</c> copies the value
/// into the dictionary it returns and leaves the payload's Variant as it was, as alpha 6 did. A payload may cache its
/// Variant and hand the same one to every read.
/// <para>
/// The measure for a collection: the native reference count of an object only the payload's cached collection and its
/// test hold. Had a read released the payload's reference to the collection, the collection would be freed with the
/// last script result holding it, and the object would lose that reference while the payload still "holds" it.
/// </para>
/// </summary>
[Collection("Godot")]
public sealed class CustomPayloadOwnershipTests(EngineFixture fixture)
{
    private const string ReaderSource = """
        extends RefCounted
        var kept: Array = []
        func read(user, times: int) -> void:
            for i in times:
                kept.append(user.get_custom("glove"))
        func first_payload() -> Variant:
            return kept[0]["payload"]
        func every_payload_equal() -> bool:
            for r in kept:
                if r["payload"] != kept[0]["payload"]:
                    return false
            return true
        func keep_first_only() -> void:
            kept = [kept[0]]
        func drop() -> void:
            kept.clear()
        func count() -> int:
            return kept.size()
        """;

    public enum Shape { String, Dictionary, Array }

    /// <summary>A payload that makes its Variant once and hands that same Variant to every read.</summary>
    internal sealed class CachedPayload : ICustomInputPayload, IDisposable
    {
        public const string Text = "a cached payload string, read again and again (#169 ownership)";
        public readonly RefCounted Marker = new();
        public Variant Cached;

        public CachedPayload(Shape shape)
        {
            switch (shape)
            {
                case Shape.String:
                    Cached = Variant.From(Text);
                    break;
                case Shape.Dictionary:
                    using (var d = new Godot.Collections.Dictionary { ["text"] = Text, ["marker"] = Marker })
                        Cached = Variant.From(d);   // the Variant's own reference: only it holds the dictionary now
                    break;
                default:
                    using (var a = new Godot.Collections.Array { Text, Marker })
                        Cached = Variant.From(a);
                    break;
            }
        }

        public string TypeId => "test.cached/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => Cached;

        public void Dispose()
        {
            Cached.Dispose();
            Marker.Dispose();
        }
    }

    /// <summary>
    /// Reads of a payload's cached Variant, kept by the script and dropped again, leave the payload's Variant whole: the
    /// collection it holds keeps its reference to what is inside, the payload's own value reads back unchanged, and a
    /// script result kept from the first read still holds the value after later reads.
    /// </summary>
    [Theory]
    [InlineData(Shape.String)]
    [InlineData(Shape.Dictionary)]
    [InlineData(Shape.Array)]
    public void ACachedPayloadVariant_StaysThePayloads_AcrossRepeatedScriptReads(Shape shape)
    {
        using var w = new ParityWorld();
        var glove = Make.Action("glove", ActionValueKind.Custom);
        w.User.PushContext(Make.Context("gloves", Make.Bind(glove, Key.G)));
        var payload = new CachedPayload(shape);
        try
        {
            var injection = w.User.BeginInjection(glove, ActionValue.FromCustom(payload, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated));
            w.Tick();
            Assert.True(injection.IsActive);
            var reader = Reader();
            using Variant user = w.User;
            fixture.Frame(0);
            LifecycleBoundsTests.Collect();
            int baseline = payload.Marker.GetReferenceCount();   // the test's wrapper and, for a collection, the payload's collection
            Assert.Equal(shape == Shape.String ? 1 : 2, baseline);

            // Five reads, all kept; then only the first is kept while five more are read.
            Read(reader, user, 5);
            Assert.True(Bool(reader, "every_payload_equal"));
            Call(reader, "keep_first_only");
            fixture.Frame(0);
            LifecycleBoundsTests.Collect();
            Read(reader, user, 5);
            Assert.Equal(6, Int(reader, "count"));
            Assert.True(Bool(reader, "every_payload_equal"));
            ExpectValue(shape, reader.Call("first_payload"), payload.Marker);   // the earlier result, after later reads

            // Every script result dropped: the payload's collection, and what it holds, are the payload's alone again.
            Call(reader, "drop");
            fixture.Frame(0);
            LifecycleBoundsTests.Collect();
            fixture.Frame(0);
            Assert.True(baseline == payload.Marker.GetReferenceCount(),
                $"the payload's collection lost its reference to its contents ({baseline} references before the reads, {payload.Marker.GetReferenceCount()} after): a read released the payload's own Variant");

            // Checked only once the count above holds: the payload's Variant still reads back as built, and reads again.
            ExpectValue(shape, payload.Cached, payload.Marker, copy: true);
            Read(reader, user, 2);
            ExpectValue(shape, reader.Call("first_payload"), payload.Marker);
            Call(reader, "drop");
            fixture.Frame(0);
            LifecycleBoundsTests.Collect();
            Assert.Equal(baseline, payload.Marker.GetReferenceCount());
        }
        finally { payload.Dispose(); }
    }

    private static void ExpectValue(Shape shape, Variant value, RefCounted marker, bool copy = false)
    {
        try
        {
            switch (shape)
            {
                case Shape.String:
                    Assert.Equal(Variant.Type.String, value.VariantType);
                    Assert.Equal(CachedPayload.Text, value.AsString());
                    break;
                case Shape.Dictionary:
                    Assert.Equal(Variant.Type.Dictionary, value.VariantType);
                    using (var d = value.AsGodotDictionary())
                    using (var text = d["text"])
                    using (var m = d["marker"])
                    {
                        Assert.Equal(CachedPayload.Text, text.AsString());
                        Assert.Same(marker, m.AsGodotObject());
                    }
                    break;
                default:
                    Assert.Equal(Variant.Type.Array, value.VariantType);
                    using (var a = value.AsGodotArray())
                    using (var text = a[0])
                    using (var m = a[1])
                    {
                        Assert.Equal(CachedPayload.Text, text.AsString());
                        Assert.Same(marker, m.AsGodotObject());
                    }
                    break;
            }
        }
        finally
        {
            if (!copy) value.Dispose();   // a script call's answer is the test's; the payload's own Variant is not
        }
    }

    private static RefCounted Reader()
    {
        var script = new GDScript { SourceCode = ReaderSource };
        Assert.Equal(Error.Ok, script.Reload());
        var reader = new RefCounted();
        reader.SetScript(script);
        return reader;
    }

    private static void Read(GodotObject reader, Variant user, int times)
    {
        using var result = reader.Call("read", user, times);
    }

    private static void Call(GodotObject reader, StringName method)
    {
        using var result = reader.Call(method);
    }

    private static bool Bool(GodotObject reader, StringName method)
    {
        using var result = reader.Call(method);
        return result.AsBool();
    }

    private static int Int(GodotObject reader, StringName method)
    {
        using var result = reader.Call(method);
        return result.AsInt32();
    }
}
