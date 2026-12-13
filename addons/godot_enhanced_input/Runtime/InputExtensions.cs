using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GodotEnhancedInput;

/// <summary>What an extension adds to the plugin (<see cref="InputExtensionInfo.Capabilities"/>), for diagnostics and tools.</summary>
[Flags]
public enum ExtensionCapabilities
{
    /// <summary>Nothing declared.</summary>
    None = 0,
    /// <summary>One or more <see cref="InputBackend"/>s (devices and their controls).</summary>
    Backend = 1 << 0,
    /// <summary>Rumble, lights or handheld vibration (<see cref="IHapticsOutput"/>, <see cref="InputBackend.Rumble(InputDeviceInfo, float, float, float)"/>).</summary>
    Haptics = 1 << 1,
    /// <summary>Force feedback (<see cref="IForceFeedbackOutput"/>, <see cref="InputBackend.SetForceFeedback"/>).</summary>
    ForceFeedback = 1 << 2,
    /// <summary>Adaptive trigger resistance (<see cref="IAdaptiveTriggerOutput"/>).</summary>
    AdaptiveTriggers = 1 << 3,
    /// <summary>Custom value payloads (<see cref="ICustomInputPayload"/>, <see cref="CustomPayloads.Register"/>).</summary>
    CustomPayloads = 1 << 4,
    /// <summary>Modifiers of its own (<see cref="InputModifier"/>).</summary>
    Modifiers = 1 << 5,
    /// <summary>Triggers of its own (<see cref="InputTrigger"/>).</summary>
    Triggers = 1 << 6,
    /// <summary>Conditions of its own (<see cref="InputCondition"/>).</summary>
    Conditions = 1 << 7,
    /// <summary>Sequence nodes of its own (<see cref="SequenceNode"/>).</summary>
    SequenceNodes = 1 << 8,
    /// <summary>Raw input observers (<see cref="IRawInputObserver"/>): telemetry and analysis.</summary>
    Observers = 1 << 9,
}

/// <summary>
/// Describes a third-party extension of the plugin: who it is, which plugin versions it works with, what it adds and
/// which other extensions it needs. Registered with <see cref="InputExtensions.Register"/>; optional (an extension works
/// unregistered), but a registered one is refused at once with a clear reason when it does not fit, and is named in
/// diagnostics. docs/extensions.md.
/// </summary>
public sealed class InputExtensionInfo
{
    /// <summary>Describes extension <paramref name="id"/> at <paramref name="version"/>.</summary>
    /// <param name="id">A reverse domain name, lower case: "com.example.customdevices".</param>
    /// <param name="version">Its own semantic version: "1.2.0".</param>
    public InputExtensionInfo(string id, string version)
    {
        Id = id ?? string.Empty;
        Version = version ?? string.Empty;
    }

    /// <summary>A reverse domain name, lower case ("com.example.customdevices"): also the namespace of its payload type ids and device types.</summary>
    public string Id { get; }

    /// <summary>Its own semantic version ("1.2.0").</summary>
    public string Version { get; }

    /// <summary>A name for people ("Custom Device Support"); the id when empty.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// The plugin versions it works with, as a range: comparators separated by spaces, all of which must hold
    /// (">=1.0.0 &lt;2.0.0"). Empty: any version. <see cref="InputExtensions.Satisfies"/>.
    /// </summary>
    public string RequiresPlugin { get; init; } = string.Empty;

    /// <summary>What it adds.</summary>
    public ExtensionCapabilities Capabilities { get; init; }

    /// <summary>Other extensions it needs, by id, each with a version range (empty: any version). They must be registered first.</summary>
    public IReadOnlyDictionary<string, string> Dependencies { get; init; } = new Dictionary<string, string>();

    /// <inheritdoc/>
    public override string ToString() => $"{(Name.Length > 0 ? Name : Id)} {Version} ({Id})";
}

/// <summary>Why <see cref="InputExtensions.Register"/> refused an extension (or <see cref="Registered"/>).</summary>
public enum ExtensionRegistration
{
    /// <summary>Registered.</summary>
    Registered,
    /// <summary>The id is not a lower-case reverse domain name ("com.example.thing").</summary>
    InvalidId,
    /// <summary>Its version, or one of its ranges, is not a semantic version.</summary>
    InvalidVersion,
    /// <summary>This plugin version is outside <see cref="InputExtensionInfo.RequiresPlugin"/>.</summary>
    IncompatiblePlugin,
    /// <summary>A dependency is not registered, or its version is outside the range asked for.</summary>
    MissingDependency,
    /// <summary>An extension with the same id is registered already (unregister it first).</summary>
    DuplicateId,
}

/// <summary>
/// The registry of third-party extensions (docs/extensions.md, "Registration"). Registration checks an extension against
/// this plugin version and its dependencies once, at startup, so a mismatch is a clear message rather than a failure
/// deep in a tick. Nothing is loaded or discovered: an extension registers itself from its own code (an autoload's
/// <c>_EnterTree</c>, a module initializer).
/// </summary>
public static class InputExtensions
{
    /// <summary>This plugin's version (the one in plugin.cfg; a test keeps them equal).</summary>
    public const string PluginVersion = "1.0.0-alpha.6";

    private static readonly object Gate = new();
    private static readonly List<InputExtensionInfo> List = new();

    /// <summary>The registered extensions, in the order they registered.</summary>
    public static IReadOnlyList<InputExtensionInfo> Registered { get { lock (Gate) return List.ToArray(); } }

    /// <summary>The registered extension with <paramref name="id"/>, or null.</summary>
    public static InputExtensionInfo Find(string id)
    {
        lock (Gate) return List.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.Ordinal));
    }

    /// <summary>
    /// Registers an extension once it fits: a valid id and version, this plugin version within its range, every
    /// dependency registered within its range and no other extension with its id. A refusal leaves nothing registered.
    /// </summary>
    /// <param name="info">The extension.</param>
    /// <param name="reason">Why it was refused, for people (empty when registered).</param>
    /// <remarks>
    /// The registry keeps its own copy of <paramref name="info"/>, taken before it is checked: changing the dictionary
    /// passed as <see cref="InputExtensionInfo.Dependencies"/> afterwards changes nothing, and <see cref="Registered"/>
    /// and <see cref="Find"/> hand out that copy, whose dependencies cannot be changed.
    /// </remarks>
    public static ExtensionRegistration Register(InputExtensionInfo info, out string reason)
    {
        ArgumentNullException.ThrowIfNull(info);
        info = Copy(info);
        reason = string.Empty;
        if (!IdPattern.IsMatch(info.Id))
        {
            reason = $"\"{info.Id}\" is not a lower-case reverse domain name such as \"com.example.thing\".";
            return ExtensionRegistration.InvalidId;
        }
        if (!SemanticVersion.TryParse(info.Version, out _))
        {
            reason = $"{info.Id}: \"{info.Version}\" is not a semantic version such as \"1.2.0\".";
            return ExtensionRegistration.InvalidVersion;
        }
        if (!TrySatisfies(PluginVersion, info.RequiresPlugin, out bool fits))
        {
            reason = $"{info.Id}: the plugin range \"{info.RequiresPlugin}\" is not a version range such as \">=1.0.0 <2.0.0\".";
            return ExtensionRegistration.InvalidVersion;
        }
        if (!fits)
        {
            reason = $"{info.Id} {info.Version} needs Godot Enhanced Input {info.RequiresPlugin}; this is {PluginVersion}.";
            return ExtensionRegistration.IncompatiblePlugin;
        }
        lock (Gate)
        {
            foreach (var pair in info.Dependencies)
            {
                var dependency = List.FirstOrDefault(e => e.Id == pair.Key);
                if (!TrySatisfies(dependency?.Version ?? "0.0.0", pair.Value, out bool ok))
                {
                    reason = $"{info.Id}: the range \"{pair.Value}\" for {pair.Key} is not a version range.";
                    return ExtensionRegistration.InvalidVersion;
                }
                if (dependency == null || !ok)
                {
                    reason = dependency == null
                        ? $"{info.Id} needs {pair.Key} {pair.Value}, which is not registered (register it first)."
                        : $"{info.Id} needs {pair.Key} {pair.Value}; {dependency.Version} is registered.";
                    return ExtensionRegistration.MissingDependency;
                }
            }
            if (List.Any(e => e.Id == info.Id))
            {
                reason = $"{info.Id} is registered already.";
                return ExtensionRegistration.DuplicateId;
            }
            List.Add(info);
        }
        return ExtensionRegistration.Registered;
    }

    /// <inheritdoc cref="Register(InputExtensionInfo, out string)"/>
    public static ExtensionRegistration Register(InputExtensionInfo info) => Register(info, out _);

    /// <summary>
    /// Removes an extension. Refused (false) while another registered extension depends on it, so every registered
    /// extension's dependencies stay registered and within range: unregister the dependents first. False too when none
    /// has that id.
    /// </summary>
    /// <param name="id">The extension's id.</param>
    /// <param name="reason">Why it was refused, for people (empty when removed).</param>
    public static bool Unregister(string id, out string reason)
    {
        lock (Gate)
        {
            var dependents = List.Where(e => e.Dependencies.ContainsKey(id ?? string.Empty)).Select(e => e.Id).ToArray();
            if (dependents.Length > 0)
            {
                reason = $"{id} cannot be unregistered while {string.Join(", ", dependents)} depend{(dependents.Length == 1 ? "s" : "")} on it (unregister {(dependents.Length == 1 ? "it" : "them")} first).";
                return false;
            }
            bool removed = List.RemoveAll(e => e.Id == id) > 0;
            reason = removed ? string.Empty : $"{id} is not registered.";
            return removed;
        }
    }

    /// <inheritdoc cref="Unregister(string, out string)"/>
    public static bool Unregister(string id) => Unregister(id, out _);

    // The registry's own copy: the dependencies in a dictionary nobody else holds, behind a read-only wrapper.
    private static InputExtensionInfo Copy(InputExtensionInfo info) => new(info.Id, info.Version)
    {
        Name = info.Name ?? string.Empty,
        RequiresPlugin = info.RequiresPlugin ?? string.Empty,
        Capabilities = info.Capabilities,
        Dependencies = new ReadOnlyDictionary<string, string>(
            (info.Dependencies ?? new Dictionary<string, string>()).ToDictionary(p => p.Key, p => p.Value ?? string.Empty, StringComparer.Ordinal)),
    };

    /// <summary>
    /// Whether <paramref name="version"/> is within <paramref name="range"/>: comparators (=, &gt;, &gt;=, &lt;, &lt;=, or a
    /// bare version for =) separated by spaces, all of which must hold. Pre-releases order before their release
    /// ("1.0.0-alpha.6" &lt; "1.0.0-beta.1" &lt; "1.0.0"). An empty range holds for any version.
    /// </summary>
    /// <exception cref="FormatException">The version or the range is malformed.</exception>
    public static bool Satisfies(string version, string range)
        => TrySatisfies(version, range, out bool fits) ? fits : throw new FormatException($"\"{version}\" or \"{range}\" is not a semantic version or range.");

    private static readonly Regex IdPattern = new(@"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$", RegexOptions.CultureInvariant);

    private static bool TrySatisfies(string version, string range, out bool fits)
    {
        fits = false;
        if (!SemanticVersion.TryParse(version, out var v)) return false;
        fits = true;
        if (string.IsNullOrWhiteSpace(range)) return true;
        var parts = range.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool preReleaseAllowed = !v.IsPreRelease;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            // ">= 1.0.0": an operator written apart from its version.
            if (part is ">=" or "<=" or ">" or "<" or "=")
            {
                if (i + 1 >= parts.Length) { fits = false; return false; }
                part += parts[++i];
            }
            string op = part.StartsWith(">=", StringComparison.Ordinal) || part.StartsWith("<=", StringComparison.Ordinal) ? part[..2]
                : part[0] is '>' or '<' or '=' ? part[..1] : string.Empty;
            if (!SemanticVersion.TryParse(part[op.Length..], out var bound)) { fits = false; return false; }
            int c = v.CompareTo(bound);
            bool holds = op switch { ">=" => c >= 0, "<=" => c <= 0, ">" => c > 0, "<" => c < 0, _ => c == 0 };
            fits &= holds;
            if (v.IsPreRelease && bound.IsPreRelease && v.SameRelease(bound)) preReleaseAllowed = true;
        }
        // A pre-release is in a range only when the range names a pre-release of that same version: "<2.0.0" means the
        // 1.x line, so a 2.0.0 pre-release (which may already break 1.x) is not in ">=1.0.0 <2.0.0".
        fits &= preReleaseAllowed;
        return true;
    }

    // Semantic versioning 2.0 precedence: major.minor.patch, then pre-release identifiers (numbers below words, a
    // release above all its pre-releases); build metadata is ignored.
    private readonly struct SemanticVersion : IComparable<SemanticVersion>
    {
        private static readonly Regex Pattern = new(
            @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
            RegexOptions.CultureInvariant);

        private readonly int _major, _minor, _patch;
        private readonly string[] _pre;

        private SemanticVersion(int major, int minor, int patch, string[] pre) { _major = major; _minor = minor; _patch = patch; _pre = pre; }

        public bool IsPreRelease => _pre is { Length: > 0 };

        public bool SameRelease(SemanticVersion other) => _major == other._major && _minor == other._minor && _patch == other._patch;

        public static bool TryParse(string text, out SemanticVersion version)
        {
            version = default;
            var m = text == null ? null : Pattern.Match(text);
            if (m is not { Success: true }) return false;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major)
                || !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
                || !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int patch)) return false;
            version = new SemanticVersion(major, minor, patch, m.Groups[4].Success ? m.Groups[4].Value.Split('.') : Array.Empty<string>());
            return true;
        }

        public int CompareTo(SemanticVersion other)
        {
            int c = _major.CompareTo(other._major);
            if (c == 0) c = _minor.CompareTo(other._minor);
            if (c == 0) c = _patch.CompareTo(other._patch);
            if (c != 0) return c;
            var a = _pre ?? Array.Empty<string>();
            var b = other._pre ?? Array.Empty<string>();
            if (a.Length == 0 || b.Length == 0) return b.Length.CompareTo(a.Length);   // a release is above its pre-releases
            for (int i = 0; i < a.Length && i < b.Length; i++)
            {
                // Numeric identifiers (no leading zeros) compare as numbers of any size: by length, then digit by digit.
                bool an = IsNumeric(a[i]);
                bool bn = IsNumeric(b[i]);
                c = an && bn ? (a[i].Length != b[i].Length ? a[i].Length.CompareTo(b[i].Length) : string.CompareOrdinal(a[i], b[i]))
                    : an ? -1 : bn ? 1 : string.CompareOrdinal(a[i], b[i]);
                if (c != 0) return c;
            }
            return a.Length.CompareTo(b.Length);
        }

        private static bool IsNumeric(string identifier)
        {
            foreach (char ch in identifier) if (ch is < '0' or > '9') return false;
            return identifier.Length > 0;
        }
    }
}
