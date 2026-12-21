using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The plugin's public API, written out as text and checked in, one listing per <see cref="ApiTier"/> (<c>Api/PublicApi.Gameplay.txt</c> and so on), so every change to it shows
/// up in review as a diff of that file (api-proposal.md §8, "The API snapshot"). Phase 3 replaces entry points: each
/// replacement updates the file on purpose. Run with <c>GEI_WRITE_API=1</c> to rewrite it from the current build.
/// Members Godot's source generators add (marked <see cref="EditorBrowsableState.Never"/>) are left out. The test
/// project builds in Debug only, so editor types (<c>#if TOOLS</c>) are part of the listing.
/// </summary>
public sealed class PublicApiTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The directory of the checked-in listings, one per <see cref="ApiTier"/>: <c>PublicApi.Gameplay.txt</c> and so on.</summary>
    public static string SnapshotDirectory
    {
        get
        {
            var project = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "GodotProjectDir")?.Value ?? "..";
            return Path.Combine(project, "GodotEnhancedInput.Tests", "Api");
        }
    }

    public static string SnapshotPathFor(ApiTier tier) => Path.Combine(SnapshotDirectory, $"PublicApi.{tier}.txt");

    // Each tier has its own baseline, so a change to an editor widget or a diagnostics view shows up apart from the
    // gameplay and extension contracts (api-tiers.md).
    [Theory]
    [InlineData(ApiTier.Gameplay)]
    [InlineData(ApiTier.Extension)]
    [InlineData(ApiTier.Tooling)]
    [InlineData(ApiTier.Unsupported)]
    public void ThePublicApi_MatchesTheCheckedInSnapshot(ApiTier tier)
    {
        string current = Describe(typeof(EnhancedInput).Assembly, tier);
        string path = SnapshotPathFor(tier);
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1")
        {
            File.WriteAllText(path, current);
            return;
        }
        Assert.True(File.Exists(path), $"No API snapshot at {path}: run once with GEI_WRITE_API=1.");
        var changes = Compare(File.ReadAllText(path).Replace("\r\n", "\n"), current);
        if (changes.Count == 0) return;
        var report = new StringBuilder($"The {tier} API changed. If that is intended, run with GEI_WRITE_API=1 and review the diff of Api/PublicApi.{tier}.txt.\n");
        foreach (var line in changes.Take(80)) report.Append(line).Append('\n');
        if (changes.Count > 80) report.Append($"({changes.Count - 80} more)\n");
        Assert.Fail(report.ToString());
    }

    // Every public type is in exactly one baseline, and the editor and the demo never reach the supported tiers.
    [Fact]
    public void EveryPublicType_IsInOneTier_AndEditorAndDemoAreNotSupported()
    {
        var assembly = typeof(EnhancedInput).Assembly;
        var all = Blocks(Describe(assembly));
        // A type's members spread over the tiers' listings (a member can be in another tier than its type) and add up
        // to the whole type: every member in exactly one listing, the type itself in its own tier's.
        var split = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var owned = new List<string>();
        foreach (var t in Enum.GetValues<ApiTier>())
            foreach (var (header, lines) in Blocks(Describe(assembly, t)))
            {
                string type = header.EndsWith(MembersOnly, StringComparison.Ordinal) ? header[..^MembersOnly.Length] : header;
                if (type == header) owned.Add(type);
                if (!split.TryGetValue(type, out var into)) split[type] = into = new List<string>();
                into.AddRange(lines);
            }
        Assert.Equal(all.Keys.Order(StringComparer.Ordinal), owned.Order(StringComparer.Ordinal));
        foreach (var (type, lines) in all)
            Assert.Equal(lines.Order(StringComparer.Ordinal), split[type].Order(StringComparer.Ordinal));
        foreach (var type in assembly.GetTypes().Where(IsVisible))
        {
            var tier = ApiTiers.Of(type);
            foreach (var script in type.GetCustomAttributes<Godot.ScriptPathAttribute>())
            {
                if (script.Path.Contains("/Editor/")) Assert.True(tier is ApiTier.Tooling or ApiTier.Unsupported, $"{type} is an editor type in {tier}");
                if (script.Path.Contains("_demo/")) Assert.Equal(ApiTier.Unsupported, tier);
            }
        }
    }

    // How ApiTiers.Of answers: a list's tier, a nested type its outermost type's, the editor's scripts Tooling, the demo
    // and anything unlisted Unsupported; a member its own marking, else its type's.
    [Fact]
    public void ApiTiersOf_GoesByTheLists_TheOutermostType_WhereTheScriptLives_AndAMembersOwnMarking()
    {
        Assert.Throws<ArgumentNullException>(() => ApiTiers.Of((Type)null));
        Assert.Throws<ArgumentNullException>(() => ApiTiers.Of((MemberInfo)null));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(typeof(InputUser)));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(typeof(HoldTrigger)));   // a built-in stage is not the extension contract
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(typeof(InputUserLayouts.LayoutChangedEventHandler)));   // nested: its outer type's
        Assert.Equal(ApiTier.Extension, ApiTiers.Of(typeof(InputTrigger)));
        Assert.Equal(ApiTier.Extension, ApiTiers.Of(typeof(TriggerMemory)));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(typeof(SourceKey)));   // a listed struct
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(BindingValidator)));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(ApiTiers)));   // the classification itself
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(EnhancedInputPlugin)));   // the editor plugin's script, in no list
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(EnhancedInputDock)));   // a script under the editor folder, in no list
        Assert.Equal(ApiTier.Unsupported, ApiTiers.Of(typeof(GodotEnhancedInput.Demo.DemoInput)));
        Assert.Equal(ApiTier.Unsupported, ApiTiers.Of(typeof(GodotEnhancedInput.Demo.DemoInput.GameplayContext)));   // nested in the demo
        Assert.Equal(ApiTier.Unsupported, ApiTiers.Of(typeof(CodeTrigger)));   // public, in no list: no promise until classified
        Assert.Equal(ApiTier.Unsupported, ApiTiers.Of(typeof(string)));
        Assert.True(ApiTiers.IsClassified(typeof(HoldTrigger)));
        Assert.True(ApiTiers.IsClassified(typeof(EnhancedInputDock)));
        Assert.True(ApiTiers.IsClassified(typeof(GodotEnhancedInput.Demo.DemoInput.GameplayContext)));
        Assert.False(ApiTiers.IsClassified(typeof(CodeTrigger)));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(InputSequence).GetMethod(nameof(InputSequence.LayOut))));
        Assert.Equal(ApiTier.Extension, ApiTiers.Of(typeof(ActionValue).GetMethod(nameof(ActionValue.ToQuaternion))));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(typeof(InputSequence).GetProperty(nameof(InputSequence.Nodes))));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(typeof(InputSource).GetProperty(nameof(InputSource.CompositeDepth))));
    }

    private static readonly int[] Promise = { 3, 2, 1, 0 };   // by ApiTier: Gameplay, Extension, Tooling, Unsupported

    // The lists name each type once (a type in two lists would silently take the last one's tier), and only public
    // top-level types (a nested type follows its outer type, so listing it does nothing). An assembly list names types;
    // a member's marking names none.
    [Fact]
    public void TheTierLists_NameEachPublicTopLevelTypeOnce()
    {
        var assembly = typeof(EnhancedInput).Assembly;
        var named = new Dictionary<Type, List<ApiTier>>();
        foreach (var list in assembly.GetCustomAttributes<ApiTierAttribute>())
        {
            Assert.NotEmpty(list.Types);
            foreach (var type in list.Types)
            {
                Assert.NotNull(type);
                if (!named.TryGetValue(type, out var tiers)) named[type] = tiers = new List<ApiTier>();
                tiers.Add(list.Tier);
            }
        }
        var twice = named.Where(e => e.Value.Count > 1).Select(e => $"{e.Key} ({string.Join(", ", e.Value)})").ToList();
        Assert.True(twice.Count == 0, "Types named in more than one tier list: " + string.Join("; ", twice));
        var misplaced = named.Keys.Where(t => !t.IsPublic || t.IsNested || t.Assembly != assembly).Select(t => t.FullName).Order(StringComparer.Ordinal).ToList();
        Assert.True(misplaced.SequenceEqual(KnownMisplacedListEntries),
            "Listed types that are not public top-level types of the plugin: " + string.Join(", ", misplaced));
        foreach (var member in MarkedMembers(assembly))
            Assert.All(member.GetCustomAttributes<ApiTierAttribute>(false), a => Assert.Empty(a.Types));
    }

    // docs/api-tiers.md: "A member can sit in a lower tier than its type". A marking that raises a member's promise above
    // its type's (a Gameplay member of a Tooling type), repeats the type's tier, sits on a member nobody outside can see,
    // or is given twice is a mistake.
    [Fact]
    public void AMembersTierMarking_OnlyLowersItsPromise_AndOnlyOnAVisibleMember()
    {
        var wrong = new List<string>();
        foreach (var member in MarkedMembers(typeof(EnhancedInput).Assembly))
        {
            var marks = member.GetCustomAttributes<ApiTierAttribute>(false).ToList();
            var own = ApiTiers.Of(member.DeclaringType);
            string name = $"{member.DeclaringType.Name}.{member.Name}";
            if (marks.Count > 1) wrong.Add($"{name} is marked {marks.Count} times");
            if (Promise[(int)marks[0].Tier] >= Promise[(int)own]) wrong.Add($"{name} is marked {marks[0].Tier} on a {own} type");
            // A generated private script form (#169) is GDScript's API: it keeps the tier of the C# member it comes from.
            bool scriptForm = member is MethodInfo method && GdscriptValidationTests.IsScriptForm(method);
            if (!IsVisible(member.DeclaringType) || !MemberIsVisible(member) && !scriptForm) wrong.Add($"{name} is marked but not public");
        }
        Assert.True(wrong.SequenceEqual(KnownMarkingMistakes), string.Join("\n", wrong));
    }

    // Production mistakes these two tests have found, listed so the suite stays green and still fails on a new one (or
    // when one is fixed: then the list is emptied). Both found on PR 98 are fixed on recovery/alpha-6 (checked in Step 8):
    // InputMapBridge is public again and rightly listed, and InputBackend.ReportCurrentState is no longer marked with the
    // tier its type already has.
    internal static readonly string[] KnownMisplacedListEntries = { };
    internal static readonly string[] KnownMarkingMistakes = { };

    // A stable member (Gameplay or Extension) makes a promise about every type its signature names. It never names an
    // Unsupported type (the demo, or a type nobody classified), and no stable type derives from or implements one. The
    // Tooling types stable members name are listed here, so a new one is a decision someone reviews (each is a gameplay
    // member that hands out a type that "may change in a minor version"). Godot calls GDScript's snake_case members
    // like any other, so this covers the GDScript surface too.
    private static readonly string[] StableMembersNamingTooling =
    {
        "CompoundSlot.CanTake -> InputControlEntry",
    };

    [Fact]
    public void StableMembers_NameNoUnsupportedType_AndOnlyTheListedToolingTypes()
    {
        var assembly = typeof(EnhancedInput).Assembly;
        var unsupported = new List<string>();
        var tooling = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in assembly.GetTypes().Where(IsVisible))
        {
            var typeTier = ApiTiers.Of(type);
            if (typeTier is ApiTier.Gameplay or ApiTier.Extension)
                foreach (var named in new[] { type.BaseType }.Concat(type.GetInterfaces()).Where(t => t != null).SelectMany(Named))
                    if (named.Assembly == assembly && IsVisible(named) && ApiTiers.Of(named) is ApiTier.Unsupported or ApiTier.Tooling)
                        unsupported.Add($"{type.Name} : {named.Name} ({ApiTiers.Of(named)})");
            foreach (var member in type.GetMembers(Declared))
            {
                if (!MemberIsVisible(member) || Hidden(member) || member.IsDefined(typeof(CompilerGeneratedAttribute))) continue;
                if (member is MethodInfo { IsSpecialName: true } accessor && !accessor.Name.StartsWith("op_", StringComparison.Ordinal)) continue;   // via its property or event
                if (ApiTiers.Of(member) is not (ApiTier.Gameplay or ApiTier.Extension)) continue;
                foreach (var named in Signature(member).SelectMany(Named).Distinct())
                {
                    if (named.Assembly != assembly || !IsVisible(named)) continue;
                    var tier = ApiTiers.Of(named);
                    if (tier == ApiTier.Unsupported) unsupported.Add($"{type.Name}.{member.Name} -> {named.Name}");
                    else if (tier == ApiTier.Tooling) tooling.Add($"{type.Name}.{member.Name} -> {named.Name}");
                }
            }
        }
        Assert.True(unsupported.Count == 0, "Stable API that names an Unsupported type: " + string.Join(", ", unsupported));
        Assert.Equal(StableMembersNamingTooling, tooling);
    }

    private static IEnumerable<MemberInfo> MarkedMembers(Assembly assembly)
        => assembly.GetTypes().SelectMany(t => t.GetMembers(Declared)).Where(m => m is not Type && m.IsDefined(typeof(ApiTierAttribute), false));

    private static bool MemberIsVisible(MemberInfo member) => member switch
    {
        MethodBase m => Visible(m),
        PropertyInfo p => (p.GetMethod is { } g && Visible(g)) || (p.SetMethod is { } s && Visible(s)),
        EventInfo e => e.AddMethod is { } add && Visible(add),
        FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
        _ => false,
    };

    private static IEnumerable<Type> Signature(MemberInfo member) => member switch
    {
        MethodInfo m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType),
        ConstructorInfo c => c.GetParameters().Select(p => p.ParameterType),
        PropertyInfo p => p.GetIndexParameters().Select(i => i.ParameterType).Append(p.PropertyType),
        FieldInfo f => new[] { f.FieldType },
        EventInfo e => new[] { e.EventHandlerType },
        _ => Type.EmptyTypes,
    };

    // A type and the types it is made of: element types, generic arguments and the generic definition.
    private static IEnumerable<Type> Named(Type type)
    {
        if (type.HasElementType) return Named(type.GetElementType());
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
            return type.GetGenericArguments().SelectMany(Named).Append(type.GetGenericTypeDefinition());
        return new[] { type };
    }

    // ApiTiers.Of(member) says a property's accessors follow the property: reflection over methods (the getter) gets the
    // property's tier, not its type's.
    [Fact]
    public void AMarkedPropertysAccessor_IsInThePropertysTier()
    {
        var depth = typeof(InputSource).GetProperty(nameof(InputSource.CompositeDepth));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(depth));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(depth.GetMethod));
        var nodes = typeof(InputSequence).GetProperty(nameof(InputSequence.Nodes));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(nodes.GetMethod));
        Assert.Equal(ApiTier.Gameplay, ApiTiers.Of(nodes.SetMethod));
        var composite = typeof(InputSource).GetMethod("get_" + nameof(InputSource.CompositeDepth));
        Assert.Equal(ApiTier.Tooling, ApiTiers.Of(composite));
    }

    // A public type nobody classified is not a promise by accident: it is Unsupported, and this fails until a list in
    // Runtime/ApiTier.cs or Runtime/ApiTier.Gameplay.cs names it (or its script lives in the editor or the demo).
    [Fact]
    public void EveryPublicType_IsClassifiedExplicitly()
    {
        var unclassified = typeof(EnhancedInput).Assembly.GetTypes().Where(IsVisible).Where(t => !t.IsNested && !ApiTiers.IsClassified(t))
            .Select(t => t.FullName).Order(StringComparer.Ordinal).ToList();
        Assert.True(unclassified.Count == 0, "Public types in no API tier (name each in Runtime/ApiTier.cs or ApiTier.Gameplay.cs): " + string.Join(", ", unclassified));
    }

    // Each type's member lines compared with the same type's: a line removed from one type is a change even when
    // another type has the same line.
    public static List<string> Compare(string expected, string actual)
    {
        var before = Blocks(expected);
        var after = Blocks(actual);
        var changes = new List<string>();
        foreach (var type in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            bool had = before.TryGetValue(type, out var old), has = after.TryGetValue(type, out var now);
            if (!has) { changes.Add("- " + type); continue; }
            if (!had) { changes.Add("+ " + type); continue; }
            foreach (var line in old.Except(now)) changes.Add($"- {type} :: {line.Trim()}");
            foreach (var line in now.Except(old)) changes.Add($"+ {type} :: {line.Trim()}");
        }
        return changes;
    }

    private static Dictionary<string, List<string>> Blocks(string listing)
    {
        var blocks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string> current = null;
        foreach (var line in listing.Split('\n'))
        {
            if (line.Length == 0) continue;
            if (line[0] != ' ') blocks[line] = current = new List<string>();
            else current?.Add(line);
        }
        return blocks;
    }

    [Fact]
    public void TheListing_IsStable_AndLeavesOutGeneratedMembers()
    {
        string a = Describe(typeof(EnhancedInput).Assembly);
        Assert.Equal(a, Describe(typeof(EnhancedInput).Assembly));
        Assert.Contains("class GodotEnhancedInput.EnhancedInput : Godot.Node", a);
        Assert.DoesNotContain("InvokeGodotClassMethod", a);
        Assert.DoesNotContain(".MethodName", a);
        Assert.DoesNotContain(".GodotInternal", a);
        Assert.Contains("public static bool op_Equality(", a);
    }

    // The runtime under the users is internal (phase 3, slice 4e): no public type, member, parameter, event or base
    // names it, so extensions and games reach it only through InputUser and the extension contexts.
    [Fact]
    public void ThePublicApi_NeverExposesTheRuntime()
    {
        Assert.False(typeof(InputPlayer).IsPublic);
        Assert.False(typeof(InputPlayer).IsVisible);
        string listing = Describe(typeof(EnhancedInput).Assembly);
        Assert.DoesNotContain("InputPlayer", listing);
    }

    [Fact]
    public void AMemberRemovedFromOneType_IsAChange_WhenAnotherTypeHasTheSameLine()
    {
        const string before = "class A\n  public .ctor()\nclass B\n  public .ctor()\n";
        const string after = "class A\nclass B\n  public .ctor()\n";
        Assert.Equal(new[] { "- class A :: public .ctor()" }, Compare(before, after));
    }

    // ------------------------------------------------------------------
    //  Listing
    // ------------------------------------------------------------------

    public static string Describe(Assembly assembly) => Describe(assembly, null);

    /// <summary>The suffix of a type's header in a tier's listing that holds some of its members but not the type.</summary>
    public const string MembersOnly = "  // members only";

    /// <summary>
    /// The listing of one tier's types and members (all of them for null). A member marked for another tier than its
    /// type's is listed in that tier, under its type's header with <see cref="MembersOnly"/>.
    /// </summary>
    public static string Describe(Assembly assembly, ApiTier? tier)
    {
        var text = new StringBuilder();
        foreach (var type in assembly.GetTypes().Where(IsVisible).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            bool own = tier == null || ApiTiers.Of(type) == tier;
            var lines = new List<string>();
            if (type.IsEnum)
            {
                if (own)
                    foreach (var name in Enum.GetNames(type))
                        lines.Add($"  {name} = {Literal(Convert.ChangeType(Enum.Parse(type, name), Enum.GetUnderlyingType(type)))}");
            }
            else
            {
                foreach (var member in type.GetMembers(Declared))
                    if ((tier == null || ApiTiers.Of(member) == tier) && Line(type, member) is { } line) lines.Add("  " + line);
                lines.Sort(StringComparer.Ordinal);
            }
            if (!own && lines.Count == 0) continue;
            text.Append(TypeHeader(type)).Append(own ? "" : MembersOnly).Append('\n');
            foreach (var line in lines) text.Append(line).Append('\n');
        }
        return text.ToString();
    }

    private static bool IsVisible(Type type)
    {
        if (type.IsDefined(typeof(CompilerGeneratedAttribute)) || Hidden(type)) return false;
        for (var t = type; t != null; t = t.DeclaringType)
        {
            if (t.IsNested ? !(t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem) : !t.IsPublic) return false;
            if (t.IsNested && (Hidden(t) || Generated(t))) return false;
        }
        return true;
    }

    // The nested classes Godot's source generators add to every Godot object type.
    private static bool Generated(Type nested)
        => nested.Name is "MethodName" or "PropertyName" or "SignalName" or "GodotInternal"
           && typeof(Godot.GodotObject).IsAssignableFrom(nested.DeclaringType);

    private static bool Hidden(MemberInfo member)
        => member.GetCustomAttribute<EditorBrowsableAttribute>()?.State == EditorBrowsableState.Never;

    private static string TypeHeader(Type type)
    {
        string kind = type.IsEnum ? "enum" : type.IsInterface ? "interface" : type.IsValueType ? (IsRecord(type) ? "record struct" : "struct")
            : typeof(Delegate).IsAssignableFrom(type) ? "delegate" : IsRecord(type) ? "record" : "class";
        var mods = new List<string>();
        if (type.IsClass && !typeof(Delegate).IsAssignableFrom(type))
        {
            if (type.IsAbstract && type.IsSealed) mods.Add("static");
            else if (type.IsAbstract) mods.Add("abstract");
            else if (type.IsSealed) mods.Add("sealed");
        }
        if (type.IsValueType && !type.IsEnum && type.IsDefined(typeof(IsReadOnlyAttribute))) mods.Add("readonly");
        var bases = new List<string>();
        if (type.IsEnum) bases.Add(Name(Enum.GetUnderlyingType(type)));
        else if (type.IsClass && type.BaseType is { } b && b != typeof(object) && !typeof(Delegate).IsAssignableFrom(type)) bases.Add(Name(b));
        if (!typeof(Delegate).IsAssignableFrom(type))
            foreach (var i in type.GetInterfaces().Where(i => i.IsPublic || i.IsNestedPublic).Select(Name).Order(StringComparer.Ordinal))
                if (type.BaseType == null || !type.BaseType.GetInterfaces().Any(x => Name(x) == i)) bases.Add(i);
        string header = Obsolete(type) + string.Join(" ", mods.Append(kind).Append(Name(type)));
        if (typeof(Delegate).IsAssignableFrom(type) && type.GetMethod("Invoke") is { } invoke)
            header += $"({Parameters(invoke)}) -> {Name(invoke.ReturnType)}";
        header = bases.Count > 0 ? header + " : " + string.Join(", ", bases) : header;
        return header + (type.IsGenericTypeDefinition ? Constraints(type.GetGenericArguments().Where(a => a.DeclaringType == type).ToArray()) : "");
    }

    private static bool IsRecord(Type type)
        => type.IsValueType ? type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) != null : type.GetMethod("<Clone>$") != null;

    private static string Line(Type owner, MemberInfo member)
    {
        if (Hidden(member) || member.IsDefined(typeof(CompilerGeneratedAttribute))) return null;
        switch (member)
        {
            case ConstructorInfo c when Visible(c) && !typeof(Delegate).IsAssignableFrom(owner):
                return $"{Obsolete(c)}{Access(c)}{(c.IsStatic ? "static " : "")}.ctor({Parameters(c)})";
            case MethodInfo m when Visible(m) && (!m.IsSpecialName || m.Name.StartsWith("op_")) && !typeof(Delegate).IsAssignableFrom(owner):
                if (m.Name is "<Clone>$" or "Finalize") return null;
                return $"{Obsolete(m)}{Access(m)}{Modifiers(m)}{Return(m.ReturnParameter)} {m.Name}{Generics(m)}({Parameters(m)}){Constraints(m.IsGenericMethodDefinition ? m.GetGenericArguments() : Type.EmptyTypes)}";
            case PropertyInfo p:
            {
                var get = p.GetMethod is { } g && Visible(g) && !Hidden(g) ? g : null;
                var set = p.SetMethod is { } s && Visible(s) && !Hidden(s) ? s : null;
                if (get == null && set == null) return null;
                var any = get != null && set != null ? (get.IsPublic || !set.IsPublic ? get : set) : get ?? set;   // the wider one
                string index = p.GetIndexParameters().Length > 0 ? $"this[{string.Join(", ", p.GetIndexParameters().Select(Parameter))}]" : p.Name;
                bool init = set != null && set.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.Name == "IsExternalInit");
                // Each accessor's own access when it differs from the property's ({ get; protected set; }).
                string Own(MethodInfo accessor) => accessor == any || Access(accessor) == Access(any) ? "" : Access(accessor);
                string accessors = (get != null ? Own(get) + "get; " : "") + (set != null ? Own(set) + (init ? "init; " : "set; ") : "");
                return $"{Obsolete(p)}{Access(any)}{Modifiers(any)}{Return(any == get ? get.ReturnParameter : null, p.PropertyType)} {index} {{ {accessors}}}";
            }
            case FieldInfo f when (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) && !f.IsSpecialName:
                string constant = f.IsLiteral ? $" = {Literal(f.GetRawConstantValue())}" : "";
                string fmods = f.IsLiteral ? "const " : (f.IsStatic ? "static " : "") + (f.IsInitOnly ? "readonly " : "");
                return $"{Obsolete(f)}{(f.IsPublic ? "public " : "protected ")}{fmods}{Name(f.FieldType)} {f.Name}{constant}";
            case EventInfo e when e.AddMethod is { } add && Visible(add):
                return $"{Obsolete(e)}{Access(add)}{(add.IsStatic ? "static " : "")}event {Name(e.EventHandlerType)} {e.Name}";
            case Type:
                return null;   // nested types are listed on their own
        }
        return null;
    }

    private static bool Visible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

    private static string Access(MethodBase m) => m.IsPublic ? "public " : "protected ";

    private static string Modifiers(MethodInfo m)
    {
        if (m.IsStatic) return "static ";
        if (m.DeclaringType.IsInterface) return m.IsAbstract ? "" : "default ";
        if (m.IsAbstract) return "abstract ";
        if (m.IsVirtual && !m.IsFinal)
            return m.GetBaseDefinition() != m ? "override " : m.DeclaringType.IsInterface ? "" : "virtual ";
        if (m.IsVirtual && m.GetBaseDefinition() != m) return "sealed override ";
        return "";
    }

    private static string Obsolete(MemberInfo member)
        => member.GetCustomAttribute<ObsoleteAttribute>() is { } o ? $"[Obsolete({Literal(o.Message)})] " : "";

    // A return type, with ref and ref readonly returns spelled out.
    private static string Return(ParameterInfo returned, Type type = null)
    {
        type ??= returned.ParameterType;
        if (!type.IsByRef) return Name(type);
        bool readOnly = returned?.GetRequiredCustomModifiers().Any(t => t.Name == "InAttribute") == true
                        || returned?.IsDefined(typeof(IsReadOnlyAttribute)) == true;
        return (readOnly ? "ref readonly " : "ref ") + Name(type.GetElementType());
    }

    // where clauses for generic parameters that have constraints.
    private static string Constraints(Type[] parameters)
    {
        var parts = new List<string>();
        foreach (var p in parameters)
        {
            var c = new List<string>();
            var a = p.GenericParameterAttributes;
            if ((a & GenericParameterAttributes.ReferenceTypeConstraint) != 0) c.Add("class");
            if ((a & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) c.Add("struct");
            c.AddRange(p.GetGenericParameterConstraints().Where(t => t != typeof(ValueType)).Select(Name));
            if ((a & GenericParameterAttributes.DefaultConstructorConstraint) != 0 && (a & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0) c.Add("new()");
            if (c.Count > 0) parts.Add($" where {p.Name} : {string.Join(", ", c)}");
        }
        return string.Concat(parts);
    }

    private static string Generics(MethodInfo m)
        => m.IsGenericMethodDefinition ? "<" + string.Join(", ", m.GetGenericArguments().Select(a => a.Name)) + ">" : "";

    private static string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(Parameter));

    private static string Parameter(ParameterInfo p)
    {
        string type = p.ParameterType.IsByRef
            ? (p.IsOut ? "out " : p.IsIn ? "in " : "ref ") + Name(p.ParameterType.GetElementType())
            : (p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "") + Name(p.ParameterType);
        string value = p.HasDefaultValue ? " = " + Literal(p.RawDefaultValue) : "";
        return $"{type} {p.Name}{value}";
    }

    private static string Literal(object value) => value switch
    {
        null => "null",
        string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"",
        bool b => b ? "true" : "false",
        float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
        double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable x => x.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static readonly Dictionary<Type, string> Aliases = new()
    {
        [typeof(void)] = "void", [typeof(bool)] = "bool", [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte",
        [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(int)] = "int", [typeof(uint)] = "uint",
        [typeof(long)] = "long", [typeof(ulong)] = "ulong", [typeof(float)] = "float", [typeof(double)] = "double",
        [typeof(decimal)] = "decimal", [typeof(char)] = "char", [typeof(string)] = "string", [typeof(object)] = "object",
    };

    private static string Name(Type type)
    {
        if (Aliases.TryGetValue(type, out var alias)) return alias;
        if (type.IsGenericParameter) return type.Name;
        if (type.IsArray) return Name(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsPointer) return Name(type.GetElementType()) + "*";
        if (Nullable.GetUnderlyingType(type) is { } inner) return Name(inner) + "?";
        string name = type.IsNested ? Name(type.DeclaringType) + "." + Plain(type) : (type.Namespace is { } ns ? ns + "." : "") + Plain(type);
        if (type.IsGenericType)
        {
            var args = type.GetGenericArguments();
            int own = args.Length - (type.IsNested ? type.DeclaringType.GetGenericArguments().Length : 0);
            if (own > 0) name += "<" + string.Join(", ", args.Skip(args.Length - own).Select(Name)) + ">";
        }
        return name;
    }

    private static string Plain(Type type) => type.Name is var n && n.IndexOf('`') is var i and >= 0 ? n[..i] : type.Name;
}
