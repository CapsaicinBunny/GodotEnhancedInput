using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BindingGenerator.Core;

internal sealed record AnalyzerOptions
{
    /// <summary>
    /// Every member must be classified on purpose: a hand-written method for a member the naming rules cover is an error
    /// (delete it and let the generator write it, or mark the member [ScriptManual]). CI runs with it (--strict);
    /// without it they are only reported.
    /// </summary>
    public bool Strict { get; init; }
}

/// <summary>
/// Reads the script API from the plugin's source: the [ScriptApi] types, how each public member reaches scripts, every
/// script method that exists or must be generated, and everything wrong with them.
/// </summary>
internal sealed class Analyzer
{
    private const string Ns = "GodotEnhancedInput.";

    private readonly SourceSet _source;
    private readonly AnalyzerOptions _options;
    private readonly List<Diagnostic> _diagnostics = new();
    private readonly INamedTypeSymbol? _api, _bind, _manual, _ignore, _only, _enum, _parameter, _return, _read, _reads, _entry;

    // Adapters ([ScriptParameter], [ScriptReturn]): a C# type scripts pass as a Variant, by the name of its resolver;
    // a C# type scripts get converted, by its converter.
    private readonly Dictionary<ITypeSymbol, string> _parameterAdapters = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ITypeSymbol, (string Call, ITypeSymbol Returns)> _returnAdapters = new(SymbolEqualityComparer.Default);

    // Types that are not [ScriptApi] whose static members have forms placed on a script type (host forwarders, D4).
    private readonly HashSet<INamedTypeSymbol> _hosts = new(SymbolEqualityComparer.Default);

    private sealed record Classification(MemberClass Class, string[] Forms, string? Reason, string? Setter, INamedTypeSymbol? On, string Location)
    {
        public bool Property { get; init; }
        public string? Via { get; init; }
        public string? Refused { get; init; }
        public bool Reads { get; init; }
        /// <summary>Forms that each go through their own adapter (several [ScriptBind(..., Via)] for one member).</summary>
        public IReadOnlyList<(string Form, string? Via, string? Refused)>? ViaForms { get; init; }
        /// <summary>For a property: the adapter its setter goes through.</summary>
        public string? SetterVia { get; init; }
    }

    /// <summary>How a generated form calls its member.</summary>
    private enum FormKind { Full, Short, Setter, Property, PropertySetter, Read }

    /// <summary>One form to generate: its name, the member (the overload) it calls, and how.</summary>
    private sealed record FormSpec(string Name, ISymbol Symbol, FormKind Kind)
    {
        public ReadEntry? Read { get; init; }
        public string? Via { get; init; }
        public string? Refused { get; init; }
        /// <summary>For a method whose overloads are not classified one by one: how many it has (it cannot be generated).</summary>
        public int Overloads { get; init; }
    }

    /// <summary>A typed read of the assembly's [ScriptRead] list: as a type, or as a structured kind and its converter.</summary>
    private sealed record ReadEntry(string Form, ITypeSymbol? Type, string? Kind, string? Converter, string Location);

    private readonly List<ReadEntry> _readList = new();
    private readonly Dictionary<(INamedTypeSymbol, string), Classification> _classified = new(new KeyComparer());
    // A classification on one overload of a method (scripts have no overloads: each overload names its own forms).
    private readonly Dictionary<ISymbol, Classification> _overloads = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<(INamedTypeSymbol, string), (string Reason, string Location)> _scriptOnly = new(new KeyComparer());

    public Analyzer(SourceSet source, AnalyzerOptions? options = null)
    {
        _source = source;
        _options = options ?? new AnalyzerOptions();
        var c = source.Compilation;
        _api = c.GetTypeByMetadataName(Ns + "ScriptApiAttribute");
        _bind = c.GetTypeByMetadataName(Ns + "ScriptBindAttribute");
        _manual = c.GetTypeByMetadataName(Ns + "ScriptManualAttribute");
        _ignore = c.GetTypeByMetadataName(Ns + "ScriptIgnoreAttribute");
        _only = c.GetTypeByMetadataName(Ns + "ScriptOnlyAttribute");
        _enum = c.GetTypeByMetadataName(Ns + "ScriptEnumAttribute");
        _parameter = c.GetTypeByMetadataName(Ns + "ScriptParameterAttribute");
        _return = c.GetTypeByMetadataName(Ns + "ScriptReturnAttribute");
        _read = c.GetTypeByMetadataName(Ns + "ScriptReadAttribute");
        _reads = c.GetTypeByMetadataName(Ns + "ScriptReadsAttribute");
        _entry = c.GetTypeByMetadataName(Ns + "ScriptEntryAttribute");
    }

    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    public ApiModel Run()
    {
        if (_api == null)
        {
            Error("SB001", "No GodotEnhancedInput.ScriptApiAttribute in the source: nothing to analyze.");
            return new ApiModel(Array.Empty<TypeEntry>(), Array.Empty<EnumEntry>());
        }

        var types = ScriptTypes();
        ReadAdapters();
        ReadTypedReads();
        ReadClassifications(types);

        // A type with script methods that is not [ScriptApi] escapes every check here.
        foreach (var t in AllTypes().Where(t => t.DeclaredAccessibility == Accessibility.Public && TypeMapper.IsGodotObject(t)
                                                && !types.Contains(t, SymbolEqualityComparer.Default)))
            if (ScriptForms(t).FirstOrDefault() is { } form)
                Error("SB018", $"{t.Name} has script methods ({form.Name}…) but is not [ScriptApi]: add it, so its members are classified and checked.", Where(form));

        // Pass 1: each member's forms, and which script method each form claims (on its own type or another).
        var members = new Dictionary<INamedTypeSymbol, List<(MemberEntry Entry, ISymbol[] Symbols, List<FormSpec> Specs)>>(SymbolEqualityComparer.Default);
        foreach (var type in types)
            members[type] = PublicMembers(type).Select(group => Classify(type, group)).ToList();
        // A host's forwarded members only: the rest of a type that is not [ScriptApi] is not script API.
        foreach (var type in _hosts)
            members[type] = PublicMembers(type).Where(g => _classified.ContainsKey((type, g[0].Name))).Select(group => Classify(type, group)).ToList();

        // Pass 2: each type's script methods: hand-written ones and the ones to generate.
        var handWritten = new Dictionary<INamedTypeSymbol, Dictionary<string, List<ISymbol>>>(SymbolEqualityComparer.Default);
        Dictionary<string, List<ISymbol>> HandWritten(INamedTypeSymbol t)
        {
            if (!handWritten.TryGetValue(t, out var map))
                handWritten[t] = map = ScriptForms(t).GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            return map;
        }

        var methods = new Dictionary<INamedTypeSymbol, List<ScriptMethod>>(SymbolEqualityComparer.Default);
        var claimed = new HashSet<(INamedTypeSymbol, string)>(new KeyComparer());
        foreach (var type in types.Concat(_hosts))
            foreach (var (entry, symbols, specs) in members[type])
            {
                if (entry.Class == MemberClass.CSharpOnly) continue;
                var on = entry.FormsOn != null ? types.Concat(AllTypes()).First(t => t.Name == entry.FormsOn) : type;
                if (!methods.ContainsKey(on)) methods[on] = new List<ScriptMethod>();
                if (entry.Class == MemberClass.Manual)
                {
                    foreach (var form in entry.Forms)
                    {
                        claimed.Add((on, form));
                        var existing = HandWritten(on).GetValueOrDefault(form);
                        if (existing == null)
                            Error("SB010", $"{entry.Type}.{entry.Member} is [ScriptManual] with \"{form}\", but {on.Name} has no method {form}.", Where(symbols[0]));
                        else methods[on].AddRange(existing.Select(m => Describe(on, m, FormOrigin.Manual, entry.Member, entry.Reason)));
                    }
                    continue;
                }
                foreach (var spec in specs)
                {
                    string form = spec.Name;
                    claimed.Add((on, form));
                    var existing = HandWritten(on).GetValueOrDefault(form);
                    // Generated: by the rules or by [ScriptBind].
                    // A form placed on another type (a host forwarder) is that type's: its guard and adapters are the host's.
                    var generated = Generate(entry.FormsOn != null ? on : type, entry, spec, report: existing == null);
                    if (spec.Kind == FormKind.PropertySetter)
                    {
                        // The set accessor of the script property just generated: one script member, read and assigned.
                        int at = methods[on].FindLastIndex(m => m.Name == form && m.IsProperty && m.Origin == FormOrigin.Generated);
                        if (generated != null && at >= 0) methods[on][at] = WithSetter(methods[on][at], generated);
                        continue;
                    }
                    if (existing == null)
                    {
                        if (generated != null) methods[on].Add(generated);
                        continue;
                    }
                    foreach (var hand in existing)
                    {
                        var described = Describe(on, hand, FormOrigin.HandWritten, entry.Member, null) with
                        {
                            Reproduction = generated == null ? Reproduction.Custom : Compare(hand, generated, spec.Symbol),
                        };
                        methods[on].Add(described);

                    }
                }
            }

        // Script-only capabilities (D13): a generated entry point for an internal adapter, with no C# API of its own.
        foreach (var type in types)
            foreach (var adapter in type.GetMembers().OfType<IMethodSymbol>())
                foreach (var a in adapter.GetAttributes().Where(a => Is(a, _entry)))
                {
                    if (a.ConstructorArguments is not [{ Value: string form }, { Value: string summary }] || string.IsNullOrWhiteSpace(summary))
                    {
                        Error("SB049", $"[ScriptEntry] on {type.Name}.{adapter.Name} needs the script name and what it does.", Where(a));
                        continue;
                    }
                    if (adapter.DeclaredAccessibility == Accessibility.Public || adapter.IsStatic)
                    {
                        Error("SB049", $"[ScriptEntry] on {type.Name}.{adapter.Name}: an entry point's adapter is a private instance method ([IgnoreMember]), not C# API.", Where(a));
                        continue;
                    }
                    if (!Naming.IsScriptName(form)) Error("SB016", $"\"{form}\" (for {type.Name}.{adapter.Name}) is not a snake_case script name.", Where(a));
                    if (!claimed.Add((type, form)))
                    {
                        Error("SB050", $"{type.Name}.{form} is a [ScriptEntry] and also another binding's form.", Where(a));
                        continue;
                    }
                    if (HandWritten(type).ContainsKey(form))
                    {
                        Error("SB050", $"{type.Name}.{form} is a [ScriptEntry], and a hand-written {form} is in the way: delete it.", Where(a));
                        continue;
                    }
                    var entry = new MemberEntry(type.Name, adapter.Name, "method", MemberClass.Generated, new[] { form }, summary, null, true);
                    var spec = new FormSpec(form, adapter, FormKind.Full) { Via = adapter.Name, Refused = Named(a, "Refused") };
                    if (Generate(type, entry, spec, report: true) is not { } generated) continue;
                    if (!methods.ContainsKey(type)) methods[type] = new List<ScriptMethod>();
                    methods[type].Add(generated with { Member = null, Reason = summary, Summary = summary, Cref = null });
                }

        // Script-only methods, and any script method nothing claims (a C# member renamed or removed under it).
        // "*": every script method of the type (a scope of script functions, with no C# API behind it).
        foreach (var ((type, _), (reason, location)) in _scriptOnly.Where(x => x.Key.Item2 == "*").ToList())
        {
            _scriptOnly.Remove((type, "*"));
            if (members.TryGetValue(type, out var list) && list.FirstOrDefault(m => m.Entry.Class != MemberClass.CSharpOnly) is { Entry: { } bound })
                Error("SB019", $"{type.Name} is all [ScriptOnly] but its C# member {bound.Member} is bound too: mark it [ScriptIgnore].", location);
            foreach (var name in HandWritten(type).Keys) _scriptOnly.TryAdd((type, name), (reason, location));
        }
        foreach (var ((type, name), (reason, location)) in _scriptOnly)
        {
            if (!methods.ContainsKey(type)) methods[type] = new List<ScriptMethod>();
            if (!HandWritten(type).TryGetValue(name, out var found))
            {
                Error("SB012", $"[ScriptOnly] names {type.Name}.{name}, which does not exist.", location);
                continue;
            }
            if (!claimed.Add((type, name)))
                Error("SB013", $"{type.Name}.{name} is [ScriptOnly] but also the binding of a C# member.", location);
            methods[type].AddRange(found.Select(m => Describe(type, m, FormOrigin.ScriptOnly, null, reason)));
        }
        foreach (var type in types)
            foreach (var (name, list) in HandWritten(type))
                if (!claimed.Contains((type, name)))
                    Error("SB014", $"{type.Name}.{name} is a script method with no C# member: bind it to the member it stands for " +
                                   $"([ScriptManual(\"{name}\")] on it), or mark it [ScriptOnly(reason)] if scripts alone need it.", Where(list[0]));

        // D16: no public script method is written by hand. One is an error under --strict (a warning otherwise), unless it
        // is an allow-listed exception: [ScriptManual] with a Reason and a Plan, listed every run until it is generated.
        foreach (var (type, list) in methods)
            foreach (var m in list.Where(m => m.Origin is FormOrigin.HandWritten or FormOrigin.Manual or FormOrigin.ScriptOnly))
            {
                if (m.Origin == FormOrigin.Manual && m.Reason != null)
                    _diagnostics.Add(new Diagnostic(Severity.Warning, "SB054", $"{type.Name}.{m.Name} is written by hand, an allow-listed exception: {m.Reason}.", m.Location ?? ""));
                else
                    _diagnostics.Add(new Diagnostic(_options.Strict ? Severity.Error : Severity.Warning, "SB054",
                        $"{type.Name}.{m.Name} is written by hand ({m.Origin}): generate it ([ScriptBind], through an adapter with Via if scripts pass " +
                        "it differently, or [ScriptEntry] for a script-only capability), or allow-list it ([ScriptManual] with Reason and Plan).", m.Location ?? ""));
            }

        // Godot binds a script class's methods whatever their C# access: an internal snake_case method is still one
        // scripts can call (has_method is true), so it is part of what they see until it is renamed or removed.
        foreach (var type in types)
            foreach (var m in type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary && !m.IsStatic
                         && m.DeclaredAccessibility != Accessibility.Public && Naming.IsScriptName(m.Name) && !m.IsImplicitlyDeclared))
            {
                if (!methods.ContainsKey(type)) methods[type] = new List<ScriptMethod>();
                methods[type].Add(Describe(type, m, FormOrigin.NotPublic, null, $"{m.DeclaredAccessibility.ToString().ToLowerInvariant()} in C#, callable from scripts"));
                _diagnostics.Add(new Diagnostic(_options.Strict ? Severity.Error : Severity.Warning, "SB038",
                    $"{type.Name}.{m.Name} is {m.DeclaredAccessibility.ToString().ToLowerInvariant()}, but Godot exposes it to scripts anyway " +
                    "(C# access does not hide a method from Godot): make it public script API, or give it a C# name (PascalCase) or remove it.", Where(m)));
            }

        var tiers = TypeTiers();
        var entries = types.Select(t =>
            {
                string tier = tiers.GetValueOrDefault(t) ?? "Unsupported";
                var list = Merge(methods.GetValueOrDefault(t) ?? new List<ScriptMethod>())
                    .Select(m => MemberTier(t, m) is { } own && own != tier ? m with { Tier = own } : m).ToList();
                var own = members[t].Select(m => m.Entry)
                    .Concat(_hosts.SelectMany(h => members[h].Select(m => m.Entry).Where(e => e.FormsOn == t.Name)));
                return new TypeEntry(t.Name, t.BaseType?.Name ?? "", BaseChain(t),
                    own.OrderBy(m => m.Member, StringComparer.Ordinal).ThenBy(m => m.Type, StringComparer.Ordinal).ToList(), list)
                { Tier = tier };
            })
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        // Forms placed on a type that is not [ScriptApi] (FormsOn) still count: they are its script methods.
        foreach (var (type, list) in methods)
            if (!types.Contains(type, SymbolEqualityComparer.Default))
                Error("SB015", $"Script methods are placed on {type.Name}, which is not [ScriptApi].", Where(type));

        CheckSignatures(entries, types);
        return new ApiModel(entries, Enums());
    }

    // One script method claimed by several members (Set and TrySet both bound by set_layout) is listed once.
    private static List<ScriptMethod> Merge(List<ScriptMethod> methods)
        => methods.GroupBy(m => (m.Name, m.Origin == FormOrigin.Generated ? "generated " + m.Member : m.Location))
            .Select(g => g.Count() == 1 ? g.First()
                : g.First() with { Member = string.Join(", ", g.Select(m => m.Member).Where(m => m != null).Distinct().OrderBy(m => m, StringComparer.Ordinal)) })
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToList();

    // ------------------------------------------------------------------
    //  Types and classifications
    // ------------------------------------------------------------------

    private List<INamedTypeSymbol> ScriptTypes()
    {
        var types = new List<INamedTypeSymbol>();
        foreach (var a in AssemblyAttributes(_api))
            foreach (var arg in a.ConstructorArguments.SelectMany(x => x.Kind == TypedConstantKind.Array ? (IEnumerable<TypedConstant>)x.Values : new[] { x }))
                if (arg.Value is INamedTypeSymbol t) Add(t, a);
        foreach (var t in AllTypes())
            foreach (var a in t.GetAttributes().Where(a => Is(a, _api)))
                Add(t, a);
        return types.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();

        void Add(INamedTypeSymbol t, AttributeData a)
        {
            if (types.Contains(t, SymbolEqualityComparer.Default)) Error("SB002", $"{t.Name} is [ScriptApi] twice.", Where(a));
            else if (!TypeMapper.IsGodotObject(t)) Error("SB003", $"{t.Name} is [ScriptApi] but not a Godot object: scripts cannot hold it.", Where(a));
            else types.Add(t);
        }
    }

    private void ReadClassifications(List<INamedTypeSymbol> types)
    {
        // On the assembly: (Type type, string member, ...).
        foreach (var attribute in new[] { _bind, _manual, _ignore, _only })
            foreach (var a in AssemblyAttributes(attribute))
            {
                if (a.ConstructorArguments.Length < 2 || a.ConstructorArguments[0].Value is not INamedTypeSymbol type
                    || a.ConstructorArguments[1].Value is not string member)
                {
                    Error("SB004", $"[{attribute!.Name}] on the assembly needs the type and the member.", Where(a));
                    continue;
                }
                var rest = a.ConstructorArguments.Skip(2).ToArray();
                if (Is(a, _only))
                {
                    if (member != "*" && !type.GetMembers(member).OfType<IMethodSymbol>().Any())
                        Error("SB012", $"[ScriptOnly] names {type.Name}.{member}, which does not exist.", Where(a));
                    AddScriptOnly(type, member, (string?)rest.FirstOrDefault().Value, Where(a));
                    continue;
                }
                // A static member's forms may be placed on a script type (On): a host forwarder (D4), from any type.
                bool hosted = Is(a, _bind) && a.NamedArguments.Any(n => n.Key == "On")
                              && type.GetMembers(member).Where(m => m.DeclaredAccessibility == Accessibility.Public).All(m => m.IsStatic);
                if (!types.Contains(type, SymbolEqualityComparer.Default) && !hosted)
                    Error("SB005", $"[{attribute!.Name}] names {type.Name}.{member}, but {type.Name} is not [ScriptApi].", Where(a));
                if (hosted && !types.Contains(type, SymbolEqualityComparer.Default)) _hosts.Add(type);
                if (!type.GetMembers(member).Any(m => m.DeclaredAccessibility == Accessibility.Public))
                {
                    Error("SB006", $"[{attribute!.Name}] names {type.Name}.{member}, which is not a public member: update the classification.", Where(a));
                    continue;
                }
                AddClassification(type, member, a, rest);
            }

        // On a member. On a method with overloads, the attribute classifies that overload only.
        foreach (var type in types)
            foreach (var m in type.GetMembers())
            {
                var overload = m is IMethodSymbol && type.GetMembers(m.Name).OfType<IMethodSymbol>()
                    .Count(o => o.MethodKind == MethodKind.Ordinary && o.DeclaredAccessibility == Accessibility.Public) > 1 ? m : null;
                foreach (var a in m.GetAttributes())
                {
                    if (Is(a, _only)) AddScriptOnly(type, m.Name, (string?)a.ConstructorArguments.FirstOrDefault().Value, Where(a));
                    else if (Is(a, _bind) || Is(a, _manual) || Is(a, _ignore)) AddClassification(type, m.Name, a, a.ConstructorArguments.ToArray(), overload);
                    else if (Is(a, _reads))
                    {
                        if (m is not IMethodSymbol { IsGenericMethod: true, Parameters.Length: 1 })
                            Error("SB044", $"[ScriptReads] on {type.Name}.{m.Name}: it goes on a generic read of one action (Read<T>(action)).", Where(a));
                        else if (!_overloads.TryAdd(m, new Classification(MemberClass.Generated, _readList.Select(r => r.Form).ToArray(), null, null, null, Where(a)) { Reads = true }))
                            Error("SB008", $"{type.Name}.{m.Name} is classified twice.", Where(a));
                    }
                }
            }
    }

    // The assembly's typed reads ([ScriptRead]): one list for every reader's generic read (D6).
    private void ReadTypedReads()
    {
        foreach (var a in AssemblyAttributes(_read))
        {
            switch (a.ConstructorArguments)
            {
                case [{ Value: string form }, { Value: ITypeSymbol type }]:
                    _readList.Add(new ReadEntry(form, type, null, null, Where(a)));
                    break;
                case [{ Value: string form }, { Value: string kindName }, { Value: string converter }] when SyntaxFacts.IsValidIdentifier(kindName):
                    _readList.Add(new ReadEntry(form, null, kindName, converter, Where(a)));
                    break;
                default:
                    Error("SB045", "[ScriptRead] needs a script name and a type, or a structured kind and its converter.", Where(a));
                    continue;
            }
            if (!Naming.IsScriptName(_readList[^1].Form)) Error("SB016", $"\"{_readList[^1].Form}\" ([ScriptRead]) is not a snake_case script name.", Where(a));
            if (_readList.Count(r => r.Form == _readList[^1].Form) > 1) Error("SB045", $"[ScriptRead] lists {_readList[^1].Form} twice.", Where(a));
        }
    }

    private void AddScriptOnly(INamedTypeSymbol type, string method, string? reason, string location)
    {
        if (string.IsNullOrWhiteSpace(reason)) Error("SB007", $"[ScriptOnly] on {type.Name}.{method} needs a reason.", location);
        if (!_scriptOnly.TryAdd((type, method), (reason ?? "", location))) Error("SB008", $"{type.Name}.{method} is [ScriptOnly] twice.", location);
    }

    private void AddClassification(INamedTypeSymbol type, string member, AttributeData a, TypedConstant[] args, ISymbol? overload = null)
    {
        string[] Strings() => args.SelectMany(x => x.Kind == TypedConstantKind.Array ? (IEnumerable<TypedConstant>)x.Values : new[] { x })
            .Select(x => x.Value as string).Where(s => s != null).ToArray()!;
        string? Named(string name) => a.NamedArguments.FirstOrDefault(n => n.Key == name).Value.Value as string;
        INamedTypeSymbol? NamedType(string name) => a.NamedArguments.FirstOrDefault(n => n.Key == name).Value.Value as INamedTypeSymbol;

        Classification c;
        if (Is(a, _ignore))
        {
            var reason = Strings().FirstOrDefault();
            if (string.IsNullOrWhiteSpace(reason)) Error("SB007", $"[ScriptIgnore] on {type.Name}.{member} needs a reason.", Where(a));
            c = new Classification(MemberClass.CSharpOnly, Array.Empty<string>(), reason, null, null, Where(a));
        }
        else if (Is(a, _manual))
        {
            var forms = Strings();
            if (forms.Length == 0) Error("SB009", $"[ScriptManual] on {type.Name}.{member} names no script method.", Where(a));
            // D16: a hand-written binding is an allow-listed exception only with why it is one and how it goes away.
            string? why = Named("Reason"), plan = Named("Plan");
            c = new Classification(MemberClass.Manual, forms, why != null && plan != null ? $"{why} (plan: {plan})" : null, null, NamedType("On"), Where(a));
        }
        else c = new Classification(MemberClass.Generated, Strings(), null, Named("Setter"), NamedType("On"), Where(a))
        {
            Property = a.NamedArguments.FirstOrDefault(n => n.Key == "Property").Value.Value is true,
            Via = Named("Via"),
            Refused = Named("Refused"),
            SetterVia = Named("SetterVia"),
        };
        // Several forms of one member, each through its own adapter or directly: one [ScriptBind(form, Via)] per form.
        if (c.Class == MemberClass.Generated && c.Forms.Length == 1 && !c.Property)
        {
            var existing = overload != null ? _overloads.GetValueOrDefault(overload) : _classified.GetValueOrDefault((type, member));
            if (existing is { Class: MemberClass.Generated, Property: false } && (existing.ViaForms != null || existing.Forms.Length == 1)
                && (c.Via != null || existing.Via != null || existing.ViaForms != null))
            {
                var forms = existing.ViaForms ?? new[] { (existing.Forms[0], existing.Via, existing.Refused) };
                var merged = existing with { Forms = existing.Forms.Append(c.Forms[0]).ToArray(), ViaForms = forms.Append((c.Forms[0], c.Via, c.Refused)).ToList() };
                if (overload != null) _overloads[overload] = merged; else _classified[(type, member)] = merged;
                return;
            }
        }

        foreach (var form in c.Forms.Append(c.Setter).Where(f => f != null))
            if (!Naming.IsScriptName(form!)) Error("SB016", $"\"{form}\" (for {type.Name}.{member}) is not a snake_case script name.", Where(a));
        if (overload != null)
        {
            if (c.Class == MemberClass.Manual) Error("SB046", $"[ScriptManual] on one overload of {type.Name}.{member}: classify the overloads one by one with [ScriptBind] or [ScriptIgnore].", Where(a));
            if (!_overloads.TryAdd(overload, c)) Error("SB008", $"This overload of {type.Name}.{member} is classified twice.", Where(a));
        }
        else if (!_classified.TryAdd((type, member), c)) Error("SB008", $"{type.Name}.{member} is classified twice.", Where(a));
    }

    // The public members of a type that need a classification, grouped by name (a method's overloads are one member).
    private IEnumerable<ISymbol[]> PublicMembers(INamedTypeSymbol type)
        => type.GetMembers()
            .Where(m => m.DeclaredAccessibility == Accessibility.Public && !m.IsImplicitlyDeclared && !Naming.IsScriptName(m.Name))
            .Where(m => m switch
            {
                IMethodSymbol method => method.MethodKind == MethodKind.Ordinary && !method.IsOverride && !method.Name.StartsWith('_')
                                        && method.Name is not ("ToString" or "Equals" or "GetHashCode" or "Dispose")
                                        && !method.Name.StartsWith("EmitSignal", StringComparison.Ordinal),
                IPropertySymbol property => !property.IsOverride && !IsExported(property),
                IFieldSymbol field => !IsExported(field),
                IEventSymbol e => !IsSignal(type, e),
                _ => false,
            })
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.ToArray());

    private (MemberEntry, ISymbol[], List<FormSpec>) Classify(INamedTypeSymbol type, ISymbol[] group)
    {
        var first = group[0];
        string kind = first switch { IMethodSymbol => "method", IPropertySymbol => "property", IEventSymbol => "event", _ => "field" };
        var specs = new List<FormSpec>();
        _classified.TryGetValue((type, first.Name), out var c);
        bool ownOverloads = group.Length > 1 && group.Any(o => _overloads.ContainsKey(o));
        if (c != null && c.Class == MemberClass.Manual && ownOverloads)
            Error("SB046", $"{type.Name}.{first.Name} is [ScriptManual] as a whole and classified on an overload.", c.Location);
        // [ScriptIgnore] on the name of an overloaded member with overloads of its own: the reason of the others.
        if (c != null && c.Class != MemberClass.Generated && !(c.Class == MemberClass.CSharpOnly && ownOverloads))
            return (new MemberEntry(type.Name, first.Name, kind, c.Class, c.Forms, c.Reason, c.On?.Name, true), group, specs);

        // Generated, by the rules or [ScriptBind].
        switch (first)
        {
            case IPropertySymbol p:
                // Its getter: a method (get_p, or the name [ScriptBind] gives), or with Property a script property (user.layouts).
                specs.Add(new FormSpec(c?.Forms.FirstOrDefault() ?? Naming.Getter(p.Name), p, c?.Property == true ? FormKind.Property : FormKind.Full) { Via = c?.Via, Refused = c?.Refused });
                // A script property's public setter makes it assignable (options.name = "p1"); otherwise a setter is a method (set_p).
                if (p.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } && c?.Property == true && c.Setter == null && c.SetterVia == null)
                    specs.Add(new FormSpec(specs[0].Name, p, FormKind.PropertySetter));
                else if (p.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false }) specs.Add(new FormSpec(c?.Setter ?? Naming.Setter(p.Name), p, FormKind.Setter) { Via = c?.SetterVia });
                else if (c?.Setter != null) Error("SB017", $"[ScriptBind] gives {type.Name}.{p.Name} a setter, but it has no public one.", c.Location);
                break;
            case IMethodSymbol when group.Length == 1:
                specs.AddRange(MethodForms((IMethodSymbol)first, c ?? _overloads.GetValueOrDefault(first), Naming.Method(first.Name)));
                break;
            case IMethodSymbol:
            {
                // Overloads: scripts have none, so each overload names its own forms ([ScriptBind] or [ScriptIgnore] on it).
                if (c != null && c.Class != MemberClass.CSharpOnly) Error("SB046", $"{type.Name}.{first.Name} has {group.Length} overloads: classify each one on itself, not the name.", c.Location);
                if (!group.Any(o => _overloads.ContainsKey(o)))
                {
                    // None classified: one form by the rules, which cannot be generated (its hand-written form stays custom).
                    specs.Add(new FormSpec(Naming.Method(first.Name), first, FormKind.Full) { Overloads = group.Length });
                    break;
                }
                var reasons = new List<string>();
                foreach (var o in group.Cast<IMethodSymbol>())
                {
                    if (!_overloads.TryGetValue(o, out var oc) && c?.Class != MemberClass.CSharpOnly)
                    {
                        Error("SB021", $"{type.Name}.{o.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)} is one of {group.Length} overloads, " +
                                       "and scripts have no overloads: give it its own [ScriptBind(names)] or [ScriptIgnore(reason)].", Where(o));
                        continue;
                    }
                    oc ??= c!;
                    if (oc.Class == MemberClass.CSharpOnly) { reasons.Add(oc.Reason ?? ""); continue; }
                    specs.AddRange(MethodForms(o, oc, null));
                }
                if (specs.Count == 0)
                    return (new MemberEntry(type.Name, first.Name, kind, MemberClass.CSharpOnly, Array.Empty<string>(), string.Join("; ", reasons.Distinct()), null, true), group, specs);
                break;
            }
            default:
                // A C# event or field has no generated binding: it must say how scripts get the same.
                Error("SB020", $"{type.Name}.{first.Name} is a public {kind} with no binding: mark it [ScriptManual(forms)] or [ScriptIgnore(reason)].", Where(first));
                return (new MemberEntry(type.Name, first.Name, kind, MemberClass.CSharpOnly, Array.Empty<string>(), "unclassified", null, false), group, specs);
        }
        bool explicitly = c != null || group.Any(o => _overloads.ContainsKey(o));
        // A static member's forms on another script type (On): every bound form must be a static's.
        var on = c?.On ?? group.Select(o => _overloads.GetValueOrDefault(o)?.On).FirstOrDefault(t => t != null);
        if (on != null && specs.Any(f => !f.Symbol.IsStatic))
            Error("SB048", $"{type.Name}.{first.Name} places its forms on {on.Name}, but is not static: only a static member's forms can be placed on another type.", c?.Location ?? Where(first));
        return (new MemberEntry(type.Name, first.Name, kind, MemberClass.Generated, specs.Select(f => f.Name).ToList(), null, on?.Name, explicitly), group, specs);
    }

    // The forms of one method (or overload): by the rules, the names [ScriptBind] gives (two: the short form, without the
    // optional parameters, then the full one), or the typed reads ([ScriptReads]).
    private List<FormSpec> MethodForms(IMethodSymbol m, Classification? c, string? byRule)
    {
        var list = new List<FormSpec>();
        if (c?.Reads == true)
        {
            list.AddRange(_readList.Select(r => new FormSpec(r.Form, m, FormKind.Read) { Read = r }));
            return list;
        }
        if (c?.ViaForms != null)
        {
            list.AddRange(c.ViaForms.Select(v => new FormSpec(v.Form, m, FormKind.Full) { Via = v.Via, Refused = v.Refused }));
            return list;
        }
        var names = c?.Forms ?? Array.Empty<string>();
        if (names.Length == 0)
        {
            if (byRule == null) { Error("SB021", $"[ScriptBind] on an overload of {m.ContainingType.Name}.{m.Name} names no script method.", c?.Location); return list; }
            names = new[] { byRule };
        }
        if (names.Length > 2) Error("SB047", $"[ScriptBind] gives {m.ContainingType.Name}.{m.Name} {names.Length} names: one, or a short and a full form.", c?.Location);
        if (names.Length == 2)
        {
            if (!m.Parameters.Any(p => p.HasExplicitDefaultValue))
                Error("SB047", $"[ScriptBind] gives {m.ContainingType.Name}.{m.Name} a short and a full form, but it has no optional parameter.", c?.Location);
            list.Add(new FormSpec(names[0], m, FormKind.Short) { Via = c?.Via, Refused = c?.Refused });
            list.Add(new FormSpec(names[1], m, FormKind.Full) { Via = c?.Via, Refused = c?.Refused });
            return list;
        }
        list.Add(new FormSpec(names[0], m, FormKind.Full) { Via = c?.Via, Refused = c?.Refused });
        return list;
    }

    // ------------------------------------------------------------------
    //  Generated forms
    // ------------------------------------------------------------------

    // Attributes of a member that its generated form carries too: the user-feature contract marks ([UserRead],
    // [UserChange]) and the member's compatibility tier ([ApiTier]).
    private static readonly HashSet<string> CopiedAttributes = new(StringComparer.Ordinal)
    {
        "GodotEnhancedInput.UserReadAttribute", "GodotEnhancedInput.UserChangeAttribute", "GodotEnhancedInput.ApiTierAttribute",
    };

    private static IReadOnlyList<string> AttributesOf(ISymbol symbol, bool copiedOnly)
        => symbol.GetAttributes()
            .Where(a => !copiedOnly || CopiedAttributes.Contains(a.AttributeClass?.ToDisplayString() ?? ""))
            .Select(a => a.ApplicationSyntaxReference?.GetSyntax().ToString() ?? a.AttributeClass!.Name)
            .ToList();

    // A script property with its set accessor: scripts assign it as they read it. A property whose setter takes an enum
    // crosses as the setter's 64-bit int (U-C), so its getter answers the enum's number in the same type.
    private static ScriptMethod WithSetter(ScriptMethod getter, ScriptMethod setter)
    {
        string type = setter.Parameters[0].CSharpType;
        bool asNumber = type != getter.CSharpReturn;
        return getter with
        {
            Writable = true,
            Setter = setter,
            CSharpReturn = type,
            Body = asNumber ? $"({type}){getter.Body}" : getter.Body,
        };
    }

    // The method the generator writes for one form of a member, or null (with an error) when it cannot write one.
    private ScriptMethod? Generate(INamedTypeSymbol type, MemberEntry entry, FormSpec spec, bool report)
    {
        if (GenerateForm(type, entry, spec, report, GuardOf(type, spec)) is not { } m) return null;
        var attributes = AttributesOf(spec.Symbol, copiedOnly: true).ToList();
        // A property's binding carries the user-feature marks too: on a user feature, its getter reads and its setter changes.
        if (spec.Symbol is IPropertySymbol && IsUserFeature(type))
            attributes.Insert(0, m.Parameters.Count == 0 ? "UserRead" : "UserChange");
        if (ReturnsCollection(m))
        {
            // A script form that returns a Godot Array or Dictionary (#169) is GDScript's alone: written private (C# code
            // uses the C# member), kept for scripts by a [ScriptReachable] decision (so each is an entry of the approved
            // list, SB055), and its collection's C# wrapper is disposed on the engine thread once Godot's glue has its
            // own reference (ScriptCollectionRelease). A script property cannot be released that way.
            if (m.IsProperty)
            {
                if (report)
                    _diagnostics.Add(new Diagnostic(Severity.Error, "SB057",
                        $"{entry.Type}.{entry.Member}: its script property {m.Name} returns a Godot collection; a collection crosses to scripts through a method, whose wrapper the plugin releases (#169).", Where(spec.Symbol)));
                return null;
            }
            m = m with { Private = true, Body = $"{Release}({m.Body})" };
        }
        var released = m.Parameters.Where(IsReleasedArgument).Select(p => p.Name).ToList();
        if (released.Count > 0)
        {
            // A script form that takes a Variant (an action or context by name or object, a value, a reason; #169 option B)
            // is GDScript's alone too: Godot's glue hands it a copy of the script's argument that nothing else disposes, so
            // the form disposes that copy when it returns, on every path (checks, refusals, exceptions). Only the glue's
            // copy is released: the action, context or value it names stays the game's. A script property assigned a
            // Variant could not do that from its setter. A Godot collection parameter (an Array or a Dictionary) is the same
            // case: the glue wraps the script's collection in a managed wrapper for the call that nothing else disposes, so
            // the form disposes the wrapper; the collection and its elements stay the script's.
            if (m.IsProperty || spec.Kind == FormKind.PropertySetter)
            {
                if (report)
                    _diagnostics.Add(new Diagnostic(Severity.Error, "SB057",
                        $"{entry.Type}.{entry.Member}: its script property {m.Name} takes a Variant or a Godot collection; it crosses from scripts through a method, which releases Godot's copy or wrapper of it (#169).", Where(spec.Symbol)));
                return null;
            }
            m = m with { Private = true, ReleasedArguments = released };
        }
        if (m.Private)
            attributes.Add($"ScriptReachable({SymbolDisplay.FormatLiteral(ReachableReason(m), quote: true)})");
        return m with { Attributes = attributes, Cref = Cref(spec.Symbol, type) };
    }

    /// <summary>The [ScriptReachable] reason of a form made GDScript's alone (#169): what it releases.</summary>
    public static string ReachableReason(ScriptMethod m)
    {
        if (m.ReleasedArguments.Count == 0) return ReleasedReason;
        bool collections = m.Parameters.Any(p => m.ReleasedArguments.Contains(p.Name) && IsCollectionArgument(p));
        if (!collections) return ReturnsCollection(m) ? ReleasedBothReason : ArgumentsReason;
        return ReturnsCollection(m) || m.Parameters.Any(IsVariant) ? ReleasedMixedReason : CollectionArgumentsReason;
    }

    /// <summary>Whether a script form's parameter is a Variant, which Godot's glue copies for the call (#169).</summary>
    public static bool IsVariant(BindingParameter p) => p.CSharpType is "Variant" or "Godot.Variant" or "global::Godot.Variant";

    /// <summary>Whether a script form's parameter is a Godot collection, which Godot's glue wraps for the call (#169).</summary>
    public static bool IsCollectionArgument(BindingParameter p)
    {
        string type = p.CSharpType.StartsWith("global::", StringComparison.Ordinal) ? p.CSharpType["global::".Length..] : p.CSharpType;
        return type is "Godot.Collections.Array" or "Godot.Collections.Dictionary"
            || type.StartsWith("Godot.Collections.Array<", StringComparison.Ordinal) || type.StartsWith("Godot.Collections.Dictionary<", StringComparison.Ordinal);
    }

    /// <summary>Whether a script form releases what Godot's glue made for this parameter when it returns (#169).</summary>
    public static bool IsReleasedArgument(BindingParameter p) => IsVariant(p) || IsCollectionArgument(p);

    /// <summary>What a collection form hands its collection to (#169).</summary>
    public const string Release = "global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling";

    /// <summary>The [ScriptReachable] reason of every collection-returning script form (#169).</summary>
    public const string ReleasedReason = "GDScript's form, not C# API: its collection is released on the engine thread once Godot holds it (#169)";

    /// <summary>The [ScriptReachable] reason of every script form that takes a Variant and returns no collection (#169 option B).</summary>
    public const string ArgumentsReason = "GDScript's form, not C# API: the Variant arguments Godot's glue copies for it are released when it returns (#169)";

    /// <summary>The [ScriptReachable] reason of every collection-returning script form that takes a Variant (#169 options A and B).</summary>
    /// <summary>The [ScriptReachable] reason of every script form that takes a Godot collection and returns none (#169).</summary>
    public const string CollectionArgumentsReason = "GDScript's form, not C# API: the collection wrappers Godot's glue makes for its arguments are released when it returns (#169)";

    /// <summary>The [ScriptReachable] reason of a script form that takes a Godot collection and also a Variant, or returns a collection (#169).</summary>
    public const string ReleasedMixedReason = "GDScript's form, not C# API: the Variant copies and collection wrappers Godot's glue makes for its arguments are released when it returns, and a collection it returns once Godot holds it (#169)";

    public const string ReleasedBothReason = "GDScript's form, not C# API: its collection is released on the engine thread once Godot holds it, and the Variant arguments Godot's glue copies for it when it returns (#169)";

    /// <summary>Whether a script form returns a Godot Array or Dictionary (typed or not).</summary>
    public static bool ReturnsCollection(ScriptMethod m)
        => m.CSharpReturn is { } r && (r == "Godot.Collections.Array" || r == "Godot.Collections.Dictionary"
            || r.StartsWith("Godot.Collections.Array<", StringComparison.Ordinal) || r.StartsWith("Godot.Collections.Dictionary<", StringComparison.Ordinal)
            || r.StartsWith("global::Godot.Collections.", StringComparison.Ordinal));

    // The cref of a member: its name, with the parameter types when it has overloads (Read{T}(EnhancedInputAction)),
    // and its type's name when it is placed on another type (On = typeof(...): InputMapBridge.Enabled). A generated
    // file imports only Godot, so a parameter type from another namespace is written in full (System.Action{...}).
    private static string Cref(ISymbol member, INamedTypeSymbol onType)
    {
        string owner = SymbolEqualityComparer.Default.Equals(member.ContainingType, onType) ? "" : member.ContainingType.Name + ".";
        if (member is not IMethodSymbol m || member.ContainingType.GetMembers(member.Name).Length == 1) return owner + member.Name;
        string generic = m.IsGenericMethod ? "{" + string.Join(",", m.TypeParameters.Select(t => t.Name)) + "}" : "";
        var format = SymbolDisplayFormat.MinimallyQualifiedFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes);
        var full = new SymbolDisplayFormat(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters, miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);
        bool imported(ITypeSymbol t) => t switch
        {
            _ when t.SpecialType != SpecialType.None => true,
            ITypeParameterSymbol => true,
            IArrayTypeSymbol a => imported(a.ElementType),
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n => imported(n.TypeArguments[0]),
            INamedTypeSymbol { IsGenericType: true } => false,
            _ => t.ContainingNamespace?.ToDisplayString() is "GodotEnhancedInput" or "Godot",
        };
        string Param(IParameterSymbol p) => (p.RefKind == RefKind.Out ? "out " : p.RefKind == RefKind.Ref ? "ref " : p.RefKind == RefKind.In ? "in " : "")
                                            + p.Type.ToDisplayString(imported(p.Type) ? format : full).Replace('<', '{').Replace('>', '}');
        return $"{owner}{m.Name}{generic}({string.Join(", ", m.Parameters.Select(Param))})";
    }

    // D7: on a type with the shared script-call contract (IScriptCalls) every form reports a caller error instead of
    // throwing it; a change (a member marked [UserChange], or a setter of one, or any setter of a user feature) also
    // answers whether it ran when the member returns nothing.
    private static Guard GuardOf(INamedTypeSymbol type, FormSpec spec)
    {
        if (!type.AllInterfaces.Any(i => i.ToDisplayString() == Ns + "IScriptCalls")) return Guard.None;
        var member = spec.Symbol;
        bool setter = spec.Kind is FormKind.Setter or FormKind.PropertySetter;
        bool change = member is IMethodSymbol && HasMark(member, "UserChangeAttribute")
                      || setter && (IsUserFeature(type) || HasMark(member, "UserChangeAttribute"));
        return change ? Guard.Change : Guard.Catch;
    }

    private static bool HasMark(ISymbol member, string attribute)
        => member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Ns + attribute);

    // A type whose IScriptCalls.ScriptOpen is not the default: a user feature (FeatureAccess.Open), or one implementing it.
    private static bool ChecksOpen(INamedTypeSymbol type)
        => IsUserFeature(type) || type.GetMembers().Any(m => m.Name == Ns + "IScriptCalls.ScriptOpen");

    private static bool IsUserFeature(INamedTypeSymbol type)
        => type.AllInterfaces.Any(i => i.ToDisplayString() == "GodotEnhancedInput.IUserFeature");

    private ScriptMethod? GenerateForm(INamedTypeSymbol type, MemberEntry entry, FormSpec spec, bool report, Guard guard)
    {
        var generated = GenerateCall(type, entry, spec, report, guard);
        if (generated != null && spec.Kind == FormKind.Property) generated = generated with { IsProperty = true };
        if (generated != null && spec.Refused != null) generated = generated with { Refused = spec.Refused };
        if (generated == null || guard == Guard.None) return generated;
        if (guard == Guard.Change && ChecksOpen(type)) generated = generated with { OpenBeforeLookup = true };
        // A void change answers whether it ran: false when an argument or the member refused it. So does one that returns
        // its own object for chaining (a tester's Tick(): scripts do not chain).
        if (guard == Guard.Change && spec.Via == null && (generated.CSharpReturn == "void" || spec.Symbol is IMethodSymbol { ReturnType: var r } && SymbolEqualityComparer.Default.Equals(r, type)))
            return generated with { Guard = guard, VoidAsBool = true, CSharpReturn = "bool", Returns = new BindingType(VariantKind.Bool, "bool") };
        return generated with { Guard = guard };
    }

    private ScriptMethod? GenerateCall(INamedTypeSymbol type, MemberEntry entry, FormSpec spec, bool report, Guard guard)
    {
        string form = spec.Name;
        string where = Where(spec.Symbol);
        if (spec.Overloads > 1)
        {
            Fail($"{entry.Type}.{entry.Member} has {spec.Overloads} overloads, and scripts have no overloads: give each its own " +
                 "[ScriptBind(names)] or [ScriptIgnore(reason)].");
            return null;
        }
        if (spec.Via != null) return Adapted();
        if (spec.Kind == FormKind.Read) return TypedRead();
        switch (spec.Symbol)
        {
            case IPropertySymbol p:
            {
                bool setter = spec.Kind is FormKind.Setter or FormKind.PropertySetter;
                // A script property's setter takes C#'s "value" (the emitter writes it as the property's set accessor).
                bool propertySetter = spec.Kind == FormKind.PropertySetter;
                if (p.IsIndexer) { Fail($"{entry.Type}.{p.Name} is an indexer."); return null; }
                if (setter)
                {
                    string valueName = propertySetter ? "value" : Naming.Parameter(char.ToLowerInvariant(p.Name[0]) + p.Name[1..]);
                    if (_parameterAdapters.TryGetValue(p.Type, out var converterName) && Converter(type, converterName, p.Type) is (string convert, ITypeSymbol takes))
                    {
                        if (guard == Guard.None) { Fail($"{entry.Type}.{p.Name}'s setter takes a converted value, and {type.Name} has no script-call guard (IScriptCalls)."); return null; }
                        return new ScriptMethod(type.Name, form, new[] { ConvertedParameter(valueName, takes, p.Type) },
                            BindingType.Void, FormOrigin.Generated, p.Name, null)
                        { Body = $"{Self(p)} = {convert}({Escape(valueName)})", CSharpReturn = "void" };
                    }
                    var t = TypeMapper.Map(p.Type, out var why);
                    if (t == null) { Fail($"{entry.Type}.{p.Name}'s setter cannot be generated: {why}."); return null; }
                    string parameterName = propertySetter ? "value" : Naming.Parameter(char.ToLowerInvariant(p.Name[0]) + p.Name[1..]);
                    if (p.Type.TypeKind == TypeKind.Enum)
                    {
                        // A property assignment answers nothing anyway: a refused number is reported and leaves the value.
                        if (guard != Guard.Change && !propertySetter)
                        {
                            Fail($"{entry.Type}.{p.Name}'s setter takes an enum, which scripts pass as any int, and a setter cannot answer that it " +
                                 "refused one: only a change on a type with IScriptCalls (whose setters answer whether they ran) can take one.");
                            return null;
                        }
                        return new ScriptMethod(type.Name, form, new[] { new BindingParameter(parameterName, t, "long") }, BindingType.Void, FormOrigin.Generated, p.Name, null)
                        {
                            Pre = new[] { $"if (!global::GodotEnhancedInput.ScriptArguments.Enum({Escape(parameterName)}, \"{form}\", \"{parameterName}\", out {TypeMapper.CSharpName(p.Type)} enum0)) {{refused}}" },
                            Body = $"{Self(p)} = enum0", CSharpReturn = "void",
                        };
                    }
                    var parameter = new BindingParameter(parameterName, t, TypeMapper.CSharpName(p.Type));
                    return new ScriptMethod(type.Name, form, new[] { parameter }, BindingType.Void, FormOrigin.Generated, p.Name, null)
                    { Body = $"{Self(p)} = {Escape(parameter.Name)}", CSharpReturn = "void" };
                }
                return Returning(p.Type, Self(p), Array.Empty<BindingParameter>(), p.Name);
            }
            case IMethodSymbol m:
            {
                if (m.IsGenericMethod) { Fail($"{entry.Type}.{m.Name} is generic: give scripts typed forms by hand ([ScriptManual])."); return null; }
                var parameters = new List<BindingParameter>();
                var arguments = new List<string>();
                var pre = new List<string>();
                // The short form (D15) passes the required arguments only: the optional ones take the member's own defaults.
                foreach (var p in spec.Kind == FormKind.Short ? m.Parameters.Where(p => !p.HasExplicitDefaultValue) : m.Parameters)
                {
                    if (p.RefKind != RefKind.None) { Fail($"{entry.Type}.{m.Name} has a {p.RefKind.ToString().ToLowerInvariant()} parameter ({p.Name})."); return null; }
                    if (p.IsParams) { Fail($"{entry.Type}.{m.Name} takes params ({p.Name})."); return null; }
                    // A full form takes every argument (script methods keep every argument explicit).
                    var name = Naming.Parameter(p.Name);
                    if (_parameterAdapters.TryGetValue(p.Type, out var resolverName) && Converter(type, resolverName, p.Type) is (string converter, ITypeSymbol takes))
                    {
                        // A converter (Variant) -> T that throws a caller error for a value it refuses: inside the guard,
                        // which reports it and answers the neutral value (D7). Only a guarded type can take one.
                        if (guard == Guard.None)
                        {
                            Fail($"{entry.Type}.{m.Name}: {p.Name} is converted by {resolverName}, which throws for a refused value, and {type.Name} has no script-call guard (IScriptCalls).");
                            return null;
                        }
                        parameters.Add(ConvertedParameter(name, takes, p.Type));
                        arguments.Add($"{converter}({Escape(name)})");
                        continue;
                    }
                    if (_parameterAdapters.TryGetValue(p.Type, out resolverName))
                    {
                        if (Resolver(type, resolverName, p.Type) is not { } resolver)
                        {
                            Fail($"{entry.Type}.{m.Name}: {p.Name} is a {p.Type.Name}, which scripts pass through {resolverName}, and " +
                                 $"{type.Name} has no {resolverName}(Variant, string) returning {p.Type.Name}.");
                            return null;
                        }
                        string local = "resolved" + pre.Count;
                        pre.Add($"if ({resolver}({Escape(name)}, \"{form}\") is not {{ }} {local}) {{refused}}");
                        parameters.Add(new BindingParameter(name, BindingType.Variant, "Variant") { Accepts = p.Type.Name });
                        arguments.Add(local);
                        continue;
                    }
                    var t = TypeMapper.Map(p.Type, out var why);
                    if (t == null) { Fail($"{entry.Type}.{m.Name} cannot be generated: parameter {p.Name}: {why}."); return null; }
                    if (p.Type.TypeKind == TypeKind.Enum)
                    {
                        // An enum crosses as a 64-bit int: one its type cannot hold is refused (D8); which values the member
                        // accepts is the member's own contract, so no other check is added here.
                        string local = "enum" + pre.Count;
                        pre.Add($"if (!global::GodotEnhancedInput.ScriptArguments.Enum({Escape(name)}, \"{form}\", \"{name}\", out {TypeMapper.CSharpName(p.Type)} {local})) {{refused}}");
                        parameters.Add(new BindingParameter(name, t, "long"));
                        arguments.Add(local);
                        continue;
                    }
                    parameters.Add(new BindingParameter(name, t, TypeMapper.CSharpName(p.Type)));
                    arguments.Add(Escape(name));
                }
                var call = $"{Self(m)}({string.Join(", ", arguments)})";
                var method = Returning(m.ReturnType, call, parameters, m.Name);
                if (method == null || pre.Count == 0) return method;
                if (m.ReturnsVoid && guard != Guard.Change)
                {
                    Fail($"{entry.Type}.{m.Name} returns nothing, so a script cannot tell a refused argument (an action it cannot resolve, " +
                         "a number its enum cannot hold) from a call: write its form by hand ([ScriptManual]).");
                    return null;
                }
                // Unresolved or refused (reported): the neutral value, without calling the member.
                return method with { Pre = pre };
            }
            default:
                return null;
        }

        ScriptMethod? Returning(ITypeSymbol returnType, string expression, IReadOnlyList<BindingParameter> parameters, string member)
        {
            // A ulong (an epoch, a tick count, a version) is a script int: Godot's ints are signed 64-bit.
            if (returnType.SpecialType == SpecialType.System_UInt64)
                return new ScriptMethod(type.Name, form, parameters, new BindingType(VariantKind.Int, "int"), FormOrigin.Generated, member, null)
                { Body = $"unchecked((long){expression})", CSharpReturn = "long" };
            var direct = TypeMapper.Map(returnType, out var why);
            if (direct != null)
                return new ScriptMethod(type.Name, form, parameters, direct, FormOrigin.Generated, member, null)
                { Body = expression, CSharpReturn = TypeMapper.CSharpName(returnType) };
            if (TypeMapper.Convertible(returnType) is { } converted)
                return new ScriptMethod(type.Name, form, parameters, converted.Type, FormOrigin.Generated, member, null, converted.Conversion)
                {
                    Body = converted.Conversion == Conversion.ToTypedArray ? $"new {converted.CSharpType}({expression})" : $"[.. {expression}]",
                    CSharpReturn = converted.CSharpType,
                };
            if (_returnAdapters.TryGetValue(returnType, out var adapter) && TypeMapper.Map(adapter.Returns, out _) is { } adapted)
                return new ScriptMethod(type.Name, form, parameters, adapted, FormOrigin.Generated, member, null)
                { Body = $"{adapter.Call}({expression})", CSharpReturn = TypeMapper.CSharpName(adapter.Returns) };
            // A list of values with a converter (snapshots): an Array of the converted values.
            if (TypeMapper.ElementOfList(returnType) is { } element && _returnAdapters.TryGetValue(element, out var each)
                && TypeMapper.Map(each.Returns, out _) is { Kind: VariantKind.Dictionary })
                return new ScriptMethod(type.Name, form, parameters, new BindingType(VariantKind.Array, "Array"), FormOrigin.Generated, member, null)
                { Body = $"global::GodotEnhancedInput.ScriptArguments.ArrayOf({expression}, x => {each.Call}(x))", CSharpReturn = "Godot.Collections.Array" };
            // A change whose result cannot reach a script (a C#-only object) answers whether it ran.
            if (guard == Guard.Change)
                return new ScriptMethod(type.Name, form, parameters, BindingType.Void, FormOrigin.Generated, member, null) { Body = expression, CSharpReturn = "void" };
            Fail($"{entry.Type}.{member} cannot be generated: it returns {returnType.ToDisplayString()}: {why}. Write its form by hand " +
                 "([ScriptManual]) or mark it [ScriptIgnore].");
            return null;
        }

        // A form through a shared internal adapter (Via): the adapter's parameters, after the object and before the
        // script method's name, are the script parameters; it answers what the form returns.
        ScriptMethod? Adapted()
        {
            // Type.Method: static, taking the object first. Method: an instance method of the type (private: it is the
            // type's own conversion), taking the script arguments and the method name.
            int split = spec.Via!.LastIndexOf('.');
            var adapter = split <= 0
                ? type.GetMembers(spec.Via).OfType<IMethodSymbol>()
                    .FirstOrDefault(a => !a.IsStatic && a.Parameters.Length >= 1 && a.Parameters[^1].Type.SpecialType == SpecialType.System_String)
                : AllTypes().Where(t => t.Name == spec.Via[..split])
                    .SelectMany(t => t.GetMembers(spec.Via[(split + 1)..]).OfType<IMethodSymbol>())
                    .FirstOrDefault(a => a.IsStatic && a.Parameters.Length >= 2 && a.Parameters[^1].Type.SpecialType == SpecialType.System_String
                                         && _source.Compilation.ClassifyConversion(type, a.Parameters[0].Type).IsImplicit);
            if (adapter == null)
            {
                Fail($"{entry.Type}.{entry.Member}: Via names {spec.Via}, which is not a static Type.Method taking the {type.Name}, the script arguments " +
                     $"and the method name, or an instance method of {type.Name} taking the script arguments and the method name.");
                return null;
            }
            bool instance = !adapter.IsStatic;
            var parameters = new List<BindingParameter>();
            foreach (var p in adapter.Parameters.Skip(instance ? 0 : 1).SkipLast(1))
            {
                var t = TypeMapper.Map(p.Type, out var why);
                if (t == null || p.RefKind != RefKind.None) { Fail($"{entry.Type}.{entry.Member}: the adapter {spec.Via} takes {p.Name}, which scripts cannot pass: {why}."); return null; }
                // A Variant the adapter resolves as the member's own parameter of that name (a context, an action) is
                // documented as what it accepts, as the member's direct form would be.
                string? accepts = p.Type.SpecialType == SpecialType.None && TypeMapper.CSharpName(p.Type) == "Variant"
                                  && (spec.Symbol as IMethodSymbol)?.Parameters.FirstOrDefault(q => q.Name == p.Name) is { } own
                                  && own.Type.TypeKind == TypeKind.Class && _parameterAdapters.ContainsKey(own.Type) ? own.Type.Name : null;
                // A long the adapter reads as the member's own enum parameter of that name (checking that the enum can
                // hold it) is documented as that enum, as the member's direct form would be.
                if (p.Type.SpecialType == SpecialType.System_Int64
                    && (spec.Symbol as IMethodSymbol)?.Parameters.FirstOrDefault(q => q.Name == p.Name) is { Type.TypeKind: TypeKind.Enum } named)
                    t = TypeMapper.Map(named.Type, out _)!;
                parameters.Add(new BindingParameter(Naming.Parameter(p.Name), t, TypeMapper.CSharpName(p.Type)) { Accepts = accepts });
            }
            string arguments = string.Concat(parameters.Select(p => Escape(p.Name) + ", ")) + $"\"{form}\"";
            var call = instance ? $"{spec.Via}({arguments})" : $"global::GodotEnhancedInput.{spec.Via}(this, {arguments})";
            return Returning(adapter.ReturnType, call, parameters, entry.Member);
        }

        // A typed read of the assembly's list (D6): through the shared generic read, converted when the type does not cross as it is.
        ScriptMethod? TypedRead()
        {
            var m = (IMethodSymbol)spec.Symbol;
            var r = spec.Read!;
            var action = new BindingParameter(Naming.Parameter(m.Parameters[0].Name), BindingType.Variant, "Variant") { Accepts = m.Parameters[0].Type.Name };
            const string Reads = "global::GodotEnhancedInput.ScriptActionReads";
            if (r.Kind != null)
                return new ScriptMethod(type.Name, form, new[] { action }, new BindingType(VariantKind.Dictionary, "Dictionary"), FormOrigin.Generated, entry.Member, null)
                {
                    Body = $"{Reads}.Structured(this, {Escape(action.Name)}, global::GodotEnhancedInput.ActionValueKind.{r.Kind}, v => global::GodotEnhancedInput.{r.Converter}(v), \"{form}\")",
                    CSharpReturn = "Godot.Collections.Dictionary",
                };
            var read = $"{Reads}.Get<{TypeMapper.CSharpName(r.Type!)}>(this, {Escape(action.Name)}, \"{form}\")";
            if (TypeMapper.Map(r.Type!, out _) is { } direct)
                return new ScriptMethod(type.Name, form, new[] { action }, direct, FormOrigin.Generated, entry.Member, null) { Body = read, CSharpReturn = TypeMapper.CSharpName(r.Type!) };
            if (_returnAdapters.TryGetValue(r.Type!, out var adapter) && TypeMapper.Map(adapter.Returns, out _) is { } adapted)
                return new ScriptMethod(type.Name, form, new[] { action }, adapted, FormOrigin.Generated, entry.Member, null)
                { Body = $"{adapter.Call}({read})", CSharpReturn = TypeMapper.CSharpName(adapter.Returns) };
            Fail($"[ScriptRead] {form}: {r.Type!.Name} does not cross into scripts and has no [ScriptReturn] converter.");
            return null;
        }

        void Fail(string message)
        {
            if (report) Error("SB021", message, where);
        }
    }

    // The adapters the assembly declares. A converter is Type.Method: a static method of one parameter, of the adapted type.
    private void ReadAdapters()
    {
        foreach (var a in AssemblyAttributes(_parameter))
        {
            if (a.ConstructorArguments is [{ Value: ITypeSymbol type }, { Value: string resolver }] && resolver.Split('.').All(SyntaxFacts.IsValidIdentifier))
            {
                if (!_parameterAdapters.TryAdd(type, resolver)) Error("SB042", $"{type.Name} has two [ScriptParameter] adapters.", Where(a));
            }
            else Error("SB042", "[ScriptParameter] needs a type and the name of its resolver method.", Where(a));
        }
        foreach (var a in AssemblyAttributes(_return))
        {
            if (a.ConstructorArguments is not [{ Value: ITypeSymbol type }, { Value: string converter }] || converter.LastIndexOf('.') <= 0)
            {
                Error("SB043", "[ScriptReturn] needs a type and its converter (Type.Method).", Where(a));
                continue;
            }
            int split = converter.LastIndexOf('.');
            var method = AllTypes().Where(t => t.Name == converter[..split])
                .SelectMany(t => t.GetMembers(converter[(split + 1)..]).OfType<IMethodSymbol>())
                .FirstOrDefault(m => m.IsStatic && m.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, type));
            if (method == null) Error("SB043", $"[ScriptReturn] for {type.Name}: no static {converter}({type.Name}).", Where(a));
            else if (!_returnAdapters.TryAdd(type, (converter, method.ReturnType))) Error("SB043", $"{type.Name} has two [ScriptReturn] converters.", Where(a));
        }
    }

    // A converter of a script value to the parameter type, (V) -> T, where V is the type scripts pass (a Variant, or a
    // type that crosses as it is, such as an int for an enum whose -1 means "none"): static (Type.Method), or an
    // instance method of the type or of an interface it implements. Null when there is none of that shape.
    private (string Call, ITypeSymbol Takes)? Converter(INamedTypeSymbol type, string name, ITypeSymbol returns)
    {
        bool Fits(IMethodSymbol m) => m.Parameters.Length == 1 && m.Parameters[0].RefKind == RefKind.None
                                      && (m.Parameters[0].Type.ToDisplayString() == "Godot.Variant" || TypeMapper.Map(m.Parameters[0].Type, out _) != null)
                                      && SymbolEqualityComparer.Default.Equals(m.ReturnType, returns);
        int split = name.LastIndexOf('.');
        if (split > 0)
            return AllTypes().Where(t => t.Name == name[..split]).SelectMany(t => t.GetMembers(name[(split + 1)..]).OfType<IMethodSymbol>())
                .FirstOrDefault(m => m.IsStatic && Fits(m)) is { } s ? ("global::GodotEnhancedInput." + name, s.Parameters[0].Type) : null;
        for (var t = type; t != null; t = t.BaseType)
            if (t.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(m => !m.IsStatic && Fits(m)) is { } own) return (name, own.Parameters[0].Type);
        foreach (var i in type.AllInterfaces)
            if (i.GetMembers(name).OfType<IMethodSymbol>().FirstOrDefault(m => !m.IsStatic && Fits(m)) is { } declared) return ($"(({i.Name})this).{name}", declared.Parameters[0].Type);
        return null;
    }

    // The script parameter a converter takes: a Variant (saying which C# type it accepts), or the converter's own type.
    private static BindingParameter ConvertedParameter(string name, ITypeSymbol takes, ITypeSymbol target)
        => takes.ToDisplayString() == "Godot.Variant"
            ? new BindingParameter(name, BindingType.Variant, "Variant") { Accepts = TypeMapper.CSharpName(target) }
            : new BindingParameter(name, TypeMapper.Map(takes, out _)!, TypeMapper.CSharpName(takes)) { Accepts = TypeMapper.CSharpName(target) };

    // How generated code inside the type calls a resolver: by name, or through the interface that declares it
    // explicitly. Null when the type has none of the shape (Variant, string) -> T.
    private static string? Resolver(INamedTypeSymbol type, string name, ITypeSymbol returns)
    {
        bool Fits(IMethodSymbol m) => !m.IsStatic && m.Parameters.Length == 2 && m.Parameters[0].Type.ToDisplayString() == "Godot.Variant"
                                      && m.Parameters[1].Type.SpecialType == SpecialType.System_String
                                      && SymbolEqualityComparer.Default.Equals(m.ReturnType, returns);
        for (var t = type; t != null; t = t.BaseType)
            if (t.GetMembers(name).OfType<IMethodSymbol>().Any(Fits)) return name;
        foreach (var i in type.AllInterfaces)
            if (i.GetMembers(name).OfType<IMethodSymbol>().Any(Fits)) return $"(({i.Name})this).{name}";
        return null;
    }

    // ------------------------------------------------------------------
    //  Compatibility tiers (ApiTier): the assembly's lists, and [ApiTier] on a member
    // ------------------------------------------------------------------

    private Dictionary<INamedTypeSymbol, string> TypeTiers()
    {
        var map = new Dictionary<INamedTypeSymbol, string>(SymbolEqualityComparer.Default);
        var attribute = _source.Compilation.GetTypeByMetadataName(Ns + "ApiTierAttribute");
        foreach (var a in AssemblyAttributes(attribute))
            if (a.ConstructorArguments is [var tier, { Kind: TypedConstantKind.Array } list] && TierName(tier) is { } name)
                foreach (var t in list.Values)
                    if (t.Value is INamedTypeSymbol type) map[type.OriginalDefinition] = name;
        return map;
    }

    private static string? TierName(TypedConstant tier)
        => tier.Type is INamedTypeSymbol e
            ? e.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, tier.Value))?.Name
            : null;

    private static string? OwnTier(ISymbol? symbol)
        => symbol?.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Ns + "ApiTierAttribute")
            is { ConstructorArguments: [var tier, ..] } ? TierName(tier) : null;

    // A script method's own tier: [ApiTier] on its hand-written form, else on its C# member.
    private static string? MemberTier(INamedTypeSymbol type, ScriptMethod method)
    {
        if (method.Origin != FormOrigin.Generated && OwnTier(type.GetMembers(method.Name).FirstOrDefault()) is { } own) return own;
        if (method.Member == null) return null;
        foreach (var name in method.Member.Split(", "))
            if (OwnTier(type.GetMembers(name).FirstOrDefault()) is { } tier) return tier;
        return null;
    }

    /// <summary>How generated code reaches its type's shared script-call contract (D7).</summary>
    public const string ScriptCalls = "((global::GodotEnhancedInput.IScriptCalls)this)";

    private static string? Named(AttributeData a, string name) => a.NamedArguments.FirstOrDefault(n => n.Key == name).Value.Value as string;

    private static string Self(ISymbol member) => member.IsStatic ? $"{member.ContainingType.Name}.{member.Name}" : member.Name;

    /// <summary>A script parameter name that is a C# keyword (event, object…) needs an @ in the generated code.</summary>
    public static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    // ------------------------------------------------------------------
    //  Hand-written forms
    // ------------------------------------------------------------------

    // The script methods and script properties (snake_case, public) a type declares.
    private static IEnumerable<ISymbol> ScriptForms(INamedTypeSymbol type)
        => ScriptMethods(type).Cast<ISymbol>().Concat(type.GetMembers().OfType<IPropertySymbol>()
            .Where(p => p.DeclaredAccessibility == Accessibility.Public && Naming.IsScriptName(p.Name) && !p.IsImplicitlyDeclared));

    private static IEnumerable<IMethodSymbol> ScriptMethods(INamedTypeSymbol type)
        => type.GetMembers().OfType<IMethodSymbol>()
            .Where(m => m.MethodKind == MethodKind.Ordinary && m.DeclaredAccessibility == Accessibility.Public && Naming.IsScriptName(m.Name)
                        && !m.Name.StartsWith('_') && !m.IsImplicitlyDeclared);

    private ScriptMethod Describe(INamedTypeSymbol type, ISymbol form, FormOrigin origin, string? member, string? reason)
    {
        if (form is IPropertySymbol property)
            return new ScriptMethod(type.Name, property.Name, Array.Empty<BindingParameter>(),
                TypeMapper.Map(property.Type, out _) ?? new BindingType(VariantKind.Variant, "<" + property.Type.ToDisplayString() + ">"), origin, member, reason)
            { Location = Where(property), IsProperty = true, Writable = property.SetMethod is { DeclaredAccessibility: Accessibility.Public } };
        var method = (IMethodSymbol)form;
        var parameters = method.Parameters.Select(p => new BindingParameter(p.Name.TrimStart('@'),
            TypeMapper.Map(p.Type, out _) ?? new BindingType(VariantKind.Variant, "<" + p.Type.ToDisplayString() + ">"), TypeMapper.CSharpName(p.Type))).ToList();
        var returns = TypeMapper.Map(method.ReturnType, out _) ?? new BindingType(VariantKind.Variant, "<" + method.ReturnType.ToDisplayString() + ">");
        return new ScriptMethod(type.Name, method.Name, parameters, returns, origin, member, reason) { Location = Where(method) };
    }

    // How close a hand-written form is to the one the generator writes: same script signature, and a body that only
    // forwards to the member (optionally wrapped in the conversion of its return).
    private Reproduction Compare(ISymbol hand, ScriptMethod generated, ISymbol member)
    {
        if (hand is IPropertySymbol script)
        {
            // A script property for a C# property: the same type and a getter that only returns it.
            var p = Describe(hand.ContainingType, hand, FormOrigin.HandWritten, null, null);
            if (!Equals(p.Returns, generated.Returns)) return Reproduction.Signature;
            return script.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is PropertyDeclarationSyntax { ExpressionBody.Expression: var e }
                   && SymbolEqualityComparer.Default.Equals(_source.Compilation.GetSemanticModel(e.SyntaxTree).GetSymbolInfo(e).Symbol, member)
                ? Reproduction.Exact : Reproduction.Custom;
        }
        var mapped = Describe(hand.ContainingType, hand, FormOrigin.HandWritten, null, null);
        var pairs = mapped.Parameters.Zip(generated.Parameters).Select(p => (p.First.Type, p.Second.Type)).Append((mapped.Returns, generated.Returns)).ToList();
        if (mapped.Parameters.Count != generated.Parameters.Count || pairs.Any(p => !Equals(p.Item1, p.Item2) && !EnumAsInt(p.Item1, p.Item2)))
            return Reproduction.Signature;
        if (!Forwards((IMethodSymbol)hand, member)) return Reproduction.Custom;
        if (pairs.Any(p => EnumAsInt(p.Item1, p.Item2))) return Reproduction.EnumAsInt;
        if (!AttributesOf(hand, copiedOnly: false).SequenceEqual(generated.Attributes)) return Reproduction.Attributes;
        return mapped.Parameters.Zip(generated.Parameters).All(p => p.First.Name == p.Second.Name) ? Reproduction.Exact : Reproduction.ParameterNames;
    }

    // An int in the hand-written form where the member has an enum: scripts see an int either way.
    private static bool EnumAsInt(BindingType hand, BindingType generated) => hand.Kind == VariantKind.Int && generated.Kind == VariantKind.Enum;

    private bool Forwards(IMethodSymbol hand, ISymbol member)
    {
        if (hand.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not MethodDeclarationSyntax syntax) return false;
        var expression = syntax.ExpressionBody?.Expression
                         ?? (syntax.Body?.Statements is [ReturnStatementSyntax r] ? r.Expression
                             : syntax.Body?.Statements is [ExpressionStatementSyntax e] ? e.Expression : null);
        if (expression == null) return false;
        var model = _source.Compilation.GetSemanticModel(syntax.SyntaxTree);

        // An enum returned as an int: (int)x.
        if (expression is CastExpressionSyntax { Type: PredefinedTypeSyntax { Keyword.Text: "int" } } cast) expression = cast.Expression;
        // The conversion of a list return: new(...) / new Array<T>(...) / [.. x].
        if (expression is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [var only] }) expression = only.Expression;
        else if (expression is CollectionExpressionSyntax { Elements: [SpreadElementSyntax spread] }) expression = spread.Expression;

        var parameters = hand.Parameters;
        switch (expression)
        {
            case AssignmentExpressionSyntax { Left: var left, Right: IdentifierNameSyntax right }
                when parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(left).Symbol, member)
                     && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(right).Symbol, parameters[0]):
                return true;
            case InvocationExpressionSyntax invocation
                when SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(invocation).Symbol?.OriginalDefinition, member)
                     && invocation.ArgumentList.Arguments.Count == parameters.Length
                     && invocation.ArgumentList.Arguments.Select((a, i) => (a, i))
                         .All(x => x.a.NameColon == null && x.a.RefKindKeyword.IsKind(SyntaxKind.None)
                                   && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(x.a.Expression).Symbol, parameters[x.i])):
                return true;
            case IdentifierNameSyntax or MemberAccessExpressionSyntax
                when parameters.Length == 0 && member is IPropertySymbol
                     && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(expression).Symbol, member):
                return true;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------
    //  What Godot exposes (any language)
    // ------------------------------------------------------------------

    private void CheckSignatures(List<TypeEntry> entries, List<INamedTypeSymbol> types)
    {
        foreach (var type in types)
        {
            foreach (var group in ScriptMethods(type).GroupBy(m => m.Name))
            {
                var list = group.ToList();
                if (list.Count > 1)
                    Error("SB030", $"{type.Name}.{group.Key} is overloaded: Godot binds one method per name, so scripts see only one of them.", Where(list[1]));
                foreach (var m in list)
                {
                    if (m.IsStatic) Error("SB031", $"{type.Name}.{m.Name} is static: scripts call instance methods (put it on the host).", Where(m));
                    if (m.IsGenericMethod) Error("SB032", $"{type.Name}.{m.Name} is generic: Godot does not bind it.", Where(m));
                    foreach (var p in m.Parameters)
                    {
                        if (p.RefKind != RefKind.None) Error("SB033", $"{type.Name}.{m.Name}: parameter {p.Name} is {p.RefKind.ToString().ToLowerInvariant()}: Godot does not bind it.", Where(m));
                        if (p.HasExplicitDefaultValue) Error("SB034", $"{type.Name}.{m.Name}: parameter {p.Name} has a default value: script methods keep every argument explicit.", Where(m));
                        if (TypeMapper.Map(p.Type, out var why) == null)
                            Error("SB035", $"{type.Name}.{m.Name} is not exposed to scripts: parameter {p.Name}: {why}.", Where(m));
                    }
                    if (TypeMapper.Map(m.ReturnType, out var whyReturn) == null)
                        Error("SB035", $"{type.Name}.{m.Name} is not exposed to scripts: its return: {whyReturn}.", Where(m));
                }
            }
            foreach (var p in type.GetMembers().Where(m => m is IFieldSymbol && m.DeclaredAccessibility == Accessibility.Public && Naming.IsScriptName(m.Name)))
                Error("SB036", $"{type.Name}.{p.Name} is a public snake_case field: script bindings are methods or properties.", Where(p));
            foreach (var p in type.GetMembers().OfType<IPropertySymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public && Naming.IsScriptName(m.Name)))
                if (TypeMapper.Map(p.Type, out var why) == null)
                    Error("SB035", $"{type.Name}.{p.Name} is not exposed to scripts: {why}.", Where(p));
        }

        // Two generated forms of one name on a type (two members whose rules give the same name).
        foreach (var t in entries)
            foreach (var g in t.Methods.Where(m => m.Origin == FormOrigin.Generated).GroupBy(m => m.Name).Where(g => g.Count() > 1))
                Error("SB037", $"{t.Name}.{g.Key} would be generated for {string.Join(" and ", g.Select(m => m.Member))}: give one [ScriptBind(name)].");
    }

    // The Godot classes a type derives from, nearest first (for a target's own name checks).
    private static IReadOnlyList<string> BaseChain(INamedTypeSymbol type)
    {
        var chain = new List<string>();
        for (var t = type.BaseType; t != null && t.SpecialType != SpecialType.System_Object; t = t.BaseType) chain.Add(t.ToDisplayString());
        return chain;
    }

    /// <summary>The script names Godot's own classes in a type's base chain already use (snake_case of their public members).</summary>
    public IReadOnlyDictionary<string, string> InheritedGodotNames(string typeName)
    {
        var type = AllTypes().FirstOrDefault(t => t.Name == typeName);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var t = type?.BaseType; t != null; t = t.BaseType)
        {
            if (!TypeMapper.IsGodot(t)) continue;
            foreach (var m in t.GetMembers().Where(m => m.DeclaredAccessibility == Accessibility.Public && !m.IsStatic))
            {
                if (m is IMethodSymbol { MethodKind: MethodKind.Ordinary } method && !method.Name.StartsWith('_')) names.TryAdd(Naming.Snake(m.Name), t.Name);
                else if (m is IPropertySymbol property)
                {
                    names.TryAdd(Naming.Getter(property.Name), t.Name);
                    names.TryAdd("get_" + Naming.Snake(property.Name), t.Name);
                    if (property.SetMethod != null) names.TryAdd(Naming.Setter(property.Name), t.Name);
                }
            }
        }
        return names;
    }

    // ------------------------------------------------------------------
    //  Enums
    // ------------------------------------------------------------------

    private IReadOnlyList<EnumEntry> Enums()
    {
        var list = new List<EnumEntry>();
        foreach (var a in AssemblyAttributes(_enum))
        {
            if (a.ConstructorArguments is not [{ Value: INamedTypeSymbol { TypeKind: TypeKind.Enum } type }, { Value: string name }])
            {
                Error("SB040", "[ScriptEnum] needs an enum type and its script name.", Where(a));
                continue;
            }
            bool flags = type.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
            // In the order .NET lists an enum's names (Enum.GetNames): by value as unsigned, declaration order for ties.
            var members = type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
                .Select((f, i) => (f.Name, Value: Convert.ToInt64(f.ConstantValue, System.Globalization.CultureInfo.InvariantCulture), i))
                .OrderBy(x => unchecked((ulong)x.Value)).ThenBy(x => x.i)
                .Select(x => (x.Name, x.Value)).ToList();
            if (list.Any(e => e.ScriptName == name)) Error("SB041", $"Two enums are published as {name}.", Where(a));
            list.Add(new EnumEntry(name, type.Name, flags, members));
        }
        return list;
    }

    // ------------------------------------------------------------------
    //  Helpers
    // ------------------------------------------------------------------

    private IEnumerable<AttributeData> AssemblyAttributes(INamedTypeSymbol? attribute)
        => attribute == null ? Enumerable.Empty<AttributeData>() : _source.Compilation.Assembly.GetAttributes().Where(a => Is(a, attribute));

    private static bool Is(AttributeData a, INamedTypeSymbol? attribute) => attribute != null && SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute);

    private IEnumerable<INamedTypeSymbol> AllTypes()
    {
        var stack = new Stack<INamespaceOrTypeSymbol>();
        stack.Push(_source.Compilation.Assembly.GlobalNamespace);
        while (stack.Count > 0)
            foreach (var member in stack.Pop().GetMembers())
            {
                if (member is INamedTypeSymbol t) { yield return t; stack.Push(t); }
                else if (member is INamespaceSymbol n) stack.Push(n);
            }
    }

    private static bool IsExported(ISymbol member) => member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is "Godot.ExportAttribute");

    // A C# event Godot raises as a signal: [Signal] declares its delegate as <Name>EventHandler.
    private static bool IsSignal(INamedTypeSymbol type, IEventSymbol e)
        => type.GetTypeMembers(e.Name + "EventHandler").Any(d => d.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Godot.SignalAttribute"));

    private string Where(ISymbol symbol) => Where(symbol.Locations.FirstOrDefault(l => l.IsInSource));

    private string Where(AttributeData a) => Where(a.ApplicationSyntaxReference?.GetSyntax().GetLocation());

    private string Where(Location? location)
    {
        if (location == null || !location.IsInSource) return "";
        var span = location.GetLineSpan();
        return $"{span.Path}:{span.StartLinePosition.Line + 1}";
    }

    private void Error(string code, string message, string? location = null) => _diagnostics.Add(new Diagnostic(Severity.Error, code, message, location));

    private sealed class KeyComparer : IEqualityComparer<(INamedTypeSymbol, string)>
    {
        public bool Equals((INamedTypeSymbol, string) x, (INamedTypeSymbol, string) y)
            => SymbolEqualityComparer.Default.Equals(x.Item1, y.Item1) && x.Item2 == y.Item2;

        public int GetHashCode((INamedTypeSymbol, string) obj) => HashCode.Combine(SymbolEqualityComparer.Default.GetHashCode(obj.Item1), obj.Item2);
    }
}
