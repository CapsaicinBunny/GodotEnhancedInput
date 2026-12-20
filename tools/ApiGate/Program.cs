using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace GodotEnhancedInput.ApiGate;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            var options = Options.Parse(args.Skip(1));
            return args.FirstOrDefault() switch
            {
                "list" => List(options),
                "diff" => Diff(options),
                "judge" => JudgeOrRefuse(options),
                "trust-record" => TrustRecord(options),
                _ => Usage(),
            };
        }
        catch (GateException e)
        {
            Console.Error.WriteLine("api-gate: " + e.Message);
            return 2;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            usage:
              api-gate list  --assembly <GodotEnhancedInput.dll> --out <dir> [--source <repo or package root>] [--refs <dir>]
              api-gate diff  --baseline-dir <dir> --candidate-dir <dir>
              api-gate trust-record --root <checkout> --repository <owner/name> --baseline <commit> --checker-tree <tree>
              api-gate judge --repository <owner/name> --baseline <commit> --candidate <commit>
                             --baseline-dir <dir> --candidate-dir <dir> [--package-dir <dir>]
                             --trusted-root <default-branch checkout> --checker-tree <git tree of tools/ApiGate there>
                             [--candidate-root <candidate checkout> --candidate-checker-tree <tree>]
                             [--also-candidate <commit> ...]   (a merge commit's parents)
                             --approvals <dir> --out <dir>
            """);
        return 64;
    }

    // Writes PublicApi.<tier>.txt for each tier (as the test's GEI_WRITE_API=1 would), ScriptSurface.txt and
    // Defaults.txt, from metadata only.
    private static int List(Options o)
    {
        string dll = o.Required("assembly"), outDir = o.Required("out");
        using var context = Open(dll, o.All("refs"));
        var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(dll));
        var listing = new Listing(assembly, context);
        Directory.CreateDirectory(outDir);
        foreach (var (tier, text) in listing.DescribeAll())
            File.WriteAllText(Path.Combine(outDir, $"PublicApi.{tier}.txt"), text);
        using var il = new IlText(Path.GetFullPath(dll));
        var (surface, defaults) = new Surface(assembly, listing, il, o.Optional("source")).Describe();
        File.WriteAllText(Path.Combine(outDir, "ScriptSurface.txt"), surface);
        File.WriteAllText(Path.Combine(outDir, "Defaults.txt"), defaults);
        return 0;
    }

    private static int Diff(Options o)
    {
        var entries = Gate.Difference(o.Required("baseline-dir"), o.Required("candidate-dir"));
        Console.Write(Gate.Text(entries));
        Console.Error.WriteLine($"{entries.Count} differences, sha256:{Gate.Sha256(Gate.Text(entries))}");
        return entries.Count == 0 ? 0 : 1;
    }

    // A judge that cannot judge (no trust record, a stale one, a missing listing) still leaves a failing verdict.
    private static int JudgeOrRefuse(Options o)
    {
        try { return Judge(o); }
        catch (GateException e)
        {
            string outDir = o.Required("out");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "verdict.txt"), $"fail\nthe gate refused to judge: {e.Message}\n");
            File.WriteAllText(Path.Combine(outDir, "summary.md"), $"## API compatibility gate\n\n**Fail.** The gate refused to judge: {e.Message}\n");
            File.WriteAllText(Path.Combine(outDir, "diff.txt"), "");
            Console.Error.WriteLine("api-gate: " + e.Message);
            return 1;
        }
    }

    /// <summary>
    /// The verdict, in --out: verdict.txt ("pass" or "fail" and why), diff.txt, record.txt (what the owner would sign to
    /// approve exactly this difference) and summary.md. Exit 0 for pass, 1 for fail.
    /// </summary>
    private static int Judge(Options o)
    {
        string outDir = o.Required("out");
        Directory.CreateDirectory(outDir);
        string repository = o.Required("repository"), baseline = o.Required("baseline"), candidate = o.Required("candidate");
        string trusted = o.Required("trusted-root");
        string signers = Path.Combine(trusted, ".github", "api-gate", "allowed_signers");
        var summary = new StringBuilder("## API compatibility gate\n\n");
        var problems = new List<string>();
        var notes = new List<string>();

        // 1. The judge itself: the default branch's trust record, signed, pins this checker, workflow, policy and signers.
        var (pinned, _) = Gate.CheckTrust(trusted, o.Required("checker-tree"), repository, signers);
        if (pinned != baseline) problems.Add($"the baseline given ({baseline}) is not the one the trust record pins ({pinned})");

        // 2. A candidate that changes the judge, its policy or its signers needs a new trust record signed with the
        //    default branch's keys (never keys the candidate brings).
        if (o.Optional("candidate-root") is { } candidateRoot)
        {
            var mine = Gate.TrustFields(trusted, o.Required("checker-tree"));
            var theirs = Gate.TrustFields(candidateRoot, o.Required("candidate-checker-tree"));
            bool trustRecordChanged = !SameFile(Path.Combine(trusted, ".github/api-gate/trust.txt"), Path.Combine(candidateRoot, ".github/api-gate/trust.txt"));
            if (!mine.SequenceEqual(theirs) || trustRecordChanged)
            {
                try
                {
                    var (theirBaseline, _) = Gate.CheckTrust(candidateRoot, o.Required("candidate-checker-tree"), repository, signers);
                    notes.Add($"The candidate changes the judge's trust root with a trust record the owner signed (baseline {theirBaseline}).");
                }
                catch (GateException e) { problems.Add("the candidate changes the judge's trust root: " + e.Message); }
            }
        }

        // 3. The difference, and the packaged candidate's agreement with the source build.
        var entries = Gate.Difference(o.Required("baseline-dir"), o.Required("candidate-dir"));
        string diff = Gate.Text(entries);
        File.WriteAllText(Path.Combine(outDir, "diff.txt"), diff);
        if (o.Optional("package-dir") is { } packageDir)
        {
            var packaged = Gate.Difference(o.Required("candidate-dir"), packageDir);
            if (packaged.Count > 0)
            {
                problems.Add($"the packaged add-on's API differs from the source build's in {packaged.Count} places");
                File.WriteAllText(Path.Combine(outDir, "package-diff.txt"), Gate.Text(packaged));
            }
        }

        // 4. Which differences need approval (policy.txt on the default branch), and whether a signed record approves them.
        var policy = Policy(Path.Combine(trusted, ".github", "api-gate", "policy.txt"));
        var blocking = entries.Where(e => policy.Blocks(e)).ToList();
        string record = Gate.ApprovalRecord(repository, baseline, candidate, diff);
        File.WriteAllText(Path.Combine(outDir, "record.txt"), record);
        string approvedBy = null;
        var refused = new List<string>();
        if (blocking.Count > 0)
        {
            foreach (var file in Directory.Exists(o.Required("approvals")) ? Directory.EnumerateFiles(o.Required("approvals"), "*.approval").Order(StringComparer.Ordinal) : Enumerable.Empty<string>())
            {
                // The candidate itself, or (on the default branch) a parent of its merge commit: the pull request head
                // the owner approved, with exactly this difference.
                string why = null;
                foreach (var c in o.All("also-candidate").Prepend(candidate))
                {
                    why = Gate.CheckApproval(file, file + ".sig", signers, repository, baseline, c, diff);
                    if (why == null) { approvedBy = Path.GetFileName(file) + (c == candidate ? "" : $" (for {c}, which this merges)"); break; }
                }
                if (approvedBy != null) break;
                refused.Add($"{Path.GetFileName(file)}: {why}");
            }
            if (approvedBy == null) problems.Add($"{blocking.Count} API differences need the owner's signed approval and none approves them");
        }

        bool pass = problems.Count == 0;
        File.WriteAllText(Path.Combine(outDir, "verdict.txt"), (pass ? "pass" : "fail") + "\n" + string.Concat(problems.Select(p => p + "\n")));
        summary.Append(pass ? "**Pass.** " : "**Fail.** ")
            .Append($"Baseline `{baseline}`, candidate `{candidate}`: {entries.Count} differences ({blocking.Count} needing approval), diff sha256 `{Gate.Sha256(diff)}`.\n\n");
        foreach (var p in problems) summary.Append($"- {p}\n");
        foreach (var n in notes) summary.Append($"- {n}\n");
        if (approvedBy != null) summary.Append($"- Approved by the signed record `{approvedBy}`.\n");
        foreach (var r in refused) summary.Append($"- Refused record {r}\n");
        if (entries.Count > 0)
        {
            summary.Append("\n<details><summary>Differences</summary>\n\n```\n").Append(string.Concat(entries.Take(400).Select(e => e + "\n")));
            if (entries.Count > 400) summary.Append($"({entries.Count - 400} more in diff.txt)\n");
            summary.Append("```\n</details>\n");
        }
        if (blocking.Count > 0 && approvedBy == null)
            summary.Append("\nTo approve exactly these differences, sign record.txt (artifact) with the owner's key:\n\n```\n")
                .Append(record).Append("```\n\n`ssh-keygen -Y sign -f <key> -n ").Append(Gate.ApprovalNamespace).Append(" record.txt`, then add record.txt and record.txt.sig to the approvals branch as `<name>.approval` and `<name>.approval.sig`.\n");
        File.WriteAllText(Path.Combine(outDir, "summary.md"), summary.ToString());
        Console.Write(summary);
        return pass ? 0 : 1;
    }

    // The trust record for a checkout, for the owner to review and sign (ssh-keygen -Y sign -n gei-api-trust).
    private static int TrustRecord(Options o)
    {
        string root = o.Required("root"), baseline = o.Required("baseline");
        var text = new StringBuilder("gei-api-trust 1\n")
            .Append($"repository {o.Required("repository")}\n")
            .Append($"baseline {baseline}\n")
            .Append($"baseline-addon-tree {o.Required("baseline-addon-tree")}\n");
        foreach (var (name, value) in Gate.TrustFields(root, o.Required("checker-tree"))) text.Append($"{name} {value}\n");
        Console.Write(text);
        return 0;
    }

    private static bool SameFile(string a, string b)
        => File.Exists(a) == File.Exists(b) && (!File.Exists(a) || File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b)));

    private sealed record PolicyRules(HashSet<string> Block, HashSet<string> Report)
    {
        public bool Blocks(string entry) => !Report.Contains(entry[..entry.IndexOf(':')]);
    }

    // "block <file>" or "report <file>" per line; a file not named blocks.
    private static PolicyRules Policy(string path)
    {
        var rules = new PolicyRules(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var line in File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var parts = line.Split(' ', 2);
            (parts[0] switch { "block" => rules.Block, "report" => rules.Report, _ => throw new GateException($"policy: {line}") }).Add(parts[1]);
        }
        return rules;
    }

    /// <summary>
    /// A metadata-only context for the assembly: its own directory (Godot's assemblies beside it), any further reference
    /// directories, and this runtime's framework assemblies as the core library. Nothing is loaded for execution.
    /// </summary>
    public static MetadataLoadContext Open(string assemblyPath, IEnumerable<string> referenceDirectories)
    {
        if (!File.Exists(assemblyPath)) throw new GateException($"no assembly at {assemblyPath}");
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string dir)
        {
            foreach (var dll in Directory.EnumerateFiles(dir, "*.dll"))
                paths.TryAdd(Path.GetFileNameWithoutExtension(dll), dll);
        }
        paths[Path.GetFileNameWithoutExtension(assemblyPath)] = Path.GetFullPath(assemblyPath);
        Add(Path.GetDirectoryName(Path.GetFullPath(assemblyPath)));
        foreach (var dir in referenceDirectories) Add(dir);
        Add(RuntimeEnvironment.GetRuntimeDirectory());
        return new MetadataLoadContext(new PathAssemblyResolver(paths.Values), "System.Private.CoreLib");
    }
}

public sealed class GateException(string message) : Exception(message);

internal sealed class Options
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);

    public static Options Parse(IEnumerable<string> args)
    {
        var o = new Options();
        string key = null;
        foreach (var a in args)
        {
            if (a.StartsWith("--", StringComparison.Ordinal)) { key = a[2..]; o._values.TryAdd(key, new List<string>()); }
            else if (key != null) { o._values[key].Add(a); key = null; }
            else throw new GateException($"unexpected argument {a}");
        }
        return o;
    }

    public string Required(string name) => Optional(name) ?? throw new GateException($"--{name} is required");
    public string Optional(string name) => _values.TryGetValue(name, out var v) && v.Count > 0 ? v[^1] : null;
    public IEnumerable<string> All(string name) => _values.TryGetValue(name, out var v) ? v : [];
}
