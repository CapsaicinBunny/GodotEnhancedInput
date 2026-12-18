using BindingGenerator.Core;
using BindingGenerator.Targets;

namespace BindingGenerator;

/// <summary>
/// dotnet run --project tools/BindingGenerator -- [--check | --write | --annotate] [--report FILE] [--strict] [--target NAME] [--root DIR]
/// dotnet run --project tools/BindingGenerator -- --check-built [BIN] [--root DIR]
///   --check   (default) fail when the source breaks a binding rule or a generated file is missing, stale or extra.
///   --write   rewrite every generated file (and delete stale ones); refuses while the source breaks a rule.
///   --report  also write a Markdown report: every member's classification, every hand-written method and how close the
///             generator's version of it is.
///   --strict  a public script method written by hand is an error (SB054, D16), unless it is an allow-listed exception
///             ([ScriptManual] with a Reason and a Plan), and so is a nonpublic member Godot registers for scripts.
///   --annotate maintenance, not generation: mark [IgnoreMember] what Godot would register for scripts beside the
///             generated API (SB052, SB053), the one edit outside the generated files; then run --check. --check and
///             --write never edit the C# source.
///   --check-built the compiled plugin of every build configuration (BIN/Debug, BIN/ExportDebug, BIN/ExportRelease, each
///             GodotEnhancedInput.dll; BIN defaults to .godot/mono/temp/bin): what Godot's generators really registered
///             for scripts there, against SB052 and the approved list (SB055). Build the three configurations first.
/// </summary>
internal static class Program
{
    private static readonly IScriptTarget[] AllTargets = { new GDScriptTarget() };

    public static int Main(string[] args)
    {
        bool write = false, strict = false, annotate = false, checkBuilt = false;
        string? report = null, root = null, targetName = null, bin = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check": break;
                case "--write": write = true; break;
                case "--strict": strict = true; break;
                case "--annotate": annotate = true; break;
                case "--check-built":
                    checkBuilt = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) bin = args[++i];
                    break;
                case "--report" when i + 1 < args.Length: report = args[++i]; break;
                case "--root" when i + 1 < args.Length: root = args[++i]; break;
                case "--target" when i + 1 < args.Length: targetName = args[++i]; break;
                case "-h" or "--help":
                    Console.WriteLine("usage: BindingGenerator [--check | --write | --annotate] [--report FILE] [--strict] [--target gdscript] [--root DIR]");
                    Console.WriteLine("       BindingGenerator --check-built [BIN] [--root DIR]");
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument {args[i]} (see --help).");
                    return 2;
            }
        }

        root ??= FindRoot(Directory.GetCurrentDirectory());
        if (root == null)
        {
            Console.Error.WriteLine("No repository root (a folder with GodotEnhancedInput.csproj) above the current folder; pass --root.");
            return 2;
        }
        if (checkBuilt) return CheckBuilt(root, bin ?? Path.Combine(root, ".godot", "mono", "temp", "bin"));
        var targets = AllTargets.Where(t => targetName == null || t.Name == targetName).ToList();
        if (targets.Count == 0)
        {
            Console.Error.WriteLine($"No target {targetName}; known: {string.Join(", ", AllTargets.Select(t => t.Name))}.");
            return 2;
        }

        var result = Generator.Run(root, new AnalyzerOptions { Strict = strict }, targets);
        foreach (var d in result.Diagnostics.OrderBy(d => d.Severity).ThenBy(d => d.Location, StringComparer.Ordinal)) Console.WriteLine(d);
        Console.WriteLine(Report.Summary(result.Model));
        if (Report.Kept(result.Kept) is { Length: > 0 } kept) Console.WriteLine(kept);
        if (report != null)
        {
            File.WriteAllText(report, Report.Markdown(result.Model, result.Diagnostics, result.Kept));
            Console.WriteLine($"Report: {report}");
        }

        int errors = result.Diagnostics.Count(d => d.Severity == Severity.Error);
        if (annotate)
        {
            // SB052 and SB053 are what --annotate fixes, so they do not block it.
            if (result.Diagnostics.Count(d => d.Severity == Severity.Error && d.Code is not ("SB052" or "SB053")) is var blocking && blocking > 0)
            {
                Console.Error.WriteLine($"{blocking} error(s): nothing changed. Fix the source first.");
                return 1;
            }
            var marked = Annotations.HideRegistered(root, result);
            Console.WriteLine(marked.Count == 0 ? "Nothing to mark." : string.Join("\n", marked));
            Console.WriteLine("Now run: dotnet run --project tools/BindingGenerator -- --check");
            return 0;
        }
        if (write)
        {
            // What Godot registers (SB052, SB053) is checked, never written: it does not change a generated file.
            if (result.Diagnostics.Count(d => d.Severity == Severity.Error && d.Code is not ("SB052" or "SB053")) > 0)
            {
                Console.Error.WriteLine($"{errors} error(s): nothing written. Fix the source first.");
                return 1;
            }
            var changes = Generator.Write(root, result);
            Console.WriteLine(changes.Count == 0 ? "Generated files are current." : string.Join("\n", changes));
            return 0;
        }

        var stale = Generator.Compare(root, result);
        foreach (var s in stale) Console.WriteLine($"error SB100: {s} (run: {CSharpBindingEmitter.Command})");
        if (errors + stale.Count > 0)
        {
            Console.Error.WriteLine($"Binding check failed: {errors} error(s), {stale.Count} generated file(s) out of date.");
            return 1;
        }
        Console.WriteLine("Binding check passed.");
        return 0;
    }

    // --check-built: each configuration's compiled assembly, read from its metadata (BuiltSurface).
    private static int CheckBuilt(string root, string bin)
    {
        var approved = Approvals.Load(root);
        var addon = Path.Combine(root, Generator.AddonRelative);
        var newest = Directory.EnumerateFiles(addon, "*.cs", SearchOption.AllDirectories).Max(File.GetLastWriteTimeUtc);
        int errors = 0;
        var images = new Dictionary<BuildConfiguration, (byte[] Image, string Shown)>();
        foreach (var configuration in BuildConfiguration.All)
        {
            var dll = Path.Combine(bin, configuration.Name, "GodotEnhancedInput.dll");
            var shown = Path.GetRelativePath(root, dll).Replace('\\', '/');
            if (!File.Exists(dll))
                Error($"no {configuration.Name} build at {shown}: build the configuration first (dotnet build GodotEnhancedInput.csproj -c {configuration.Name}).");
            else if (File.GetLastWriteTimeUtc(dll) < newest)
                Error($"{shown} is older than the plugin's source: rebuild the {configuration.Name} configuration.");
            else images[configuration] = (File.ReadAllBytes(dll), shown);
        }
        // SB052 covers the classes games ship, as in the source check: those the ExportRelease build has.
        if (!images.TryGetValue(BuildConfiguration.ExportRelease, out var release)) return Failed();
        var shipped = BuiltSurface.Types(release.Image);
        foreach (var (configuration, (image, shown)) in images)
        {
            List<BuiltSurface.Reached> reached;
            try { reached = BuiltSurface.Plugin(BuiltSurface.Read(image)); }
            catch (InvalidDataException e)
            {
                Error($"{shown}: the script surface cannot be read: {e.Message}");
                continue;
            }
            var problems = BuiltSurface.Check(reached, approved, configuration.Name, shown, shipped);
            foreach (var p in problems) Console.WriteLine(p);
            errors += problems.Count(p => p.Severity == Severity.Error);
            var nonPublic = reached.Where(r => r.NonPublic).ToList();
            var groups = nonPublic.GroupBy(r => r.Rule ?? (r.Decision != null ? "[ScriptReachable]" : shipped.Contains(r.DeclaringType) ? "unclassified" : "editor-only class"))
                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Count()}: {g.Key}");
            var decided = reached.Where(r => r.Decision != null).Select(r => $"{r.DeclaringType}.{r.Name}").ToList();
            Console.WriteLine($"{configuration.Name} ({shown}): {reached.Count} member(s) of the plugin's classes registered for scripts, {nonPublic.Count} nonpublic " +
                              $"({string.Join(", ", groups)}); kept by [ScriptReachable]: {(decided.Count > 0 ? string.Join("; ", decided) : "none")}.");
        }
        return errors > 0 ? Failed() : Passed();

        void Error(string message)
        {
            Console.WriteLine("error SB056: " + message);
            errors++;
        }
        int Failed()
        {
            Console.Error.WriteLine($"Built script surface check failed: {errors} error(s).");
            return 1;
        }
        static int Passed()
        {
            Console.WriteLine("Built script surface check passed.");
            return 0;
        }
    }

    private static string? FindRoot(string from)
    {
        for (var dir = new DirectoryInfo(from); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GodotEnhancedInput.csproj"))) return dir.FullName;
        return null;
    }
}
