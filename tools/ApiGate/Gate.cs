using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GodotEnhancedInput.ApiGate;

/// <summary>
/// The comparison and the owner's records. A difference between the baseline's listings and the candidate's passes only
/// with an approval record that names this baseline, this candidate and the sha256 of exactly this difference, signed
/// (ssh-keygen -Y sign, namespace <see cref="ApprovalNamespace"/>) by a key in the allowed signers file the judge takes
/// from the default branch. The trust record (namespace <see cref="TrustNamespace"/>) pins the baseline and the hashes of
/// the judge itself, so a change to the judge, its policy or the signers is refused until the owner signs a new one.
/// </summary>
public static partial class Gate
{
    public const string ApprovalNamespace = "gei-api-approval";
    public const string TrustNamespace = "gei-api-trust";

    /// <summary>The files a listing directory holds, in the order their differences are reported.</summary>
    public static readonly string[] Files =
        { "PublicApi.Gameplay.txt", "PublicApi.Extension.txt", "PublicApi.Tooling.txt", "PublicApi.Unsupported.txt", "ScriptSurface.txt" };

    // ------------------------------------------------------------------ the difference

    /// <summary>
    /// Every difference, one line each, <c>File: - Type :: member</c> (or a whole type, or a type's header line). Blocks are
    /// keyed by the type's name, not its whole header, so a changed header (base type, modifiers, tier, uid) is reported
    /// as itself and the type's member changes are still listed under it.
    /// </summary>
    /// The build configurations the gate compares. Godot's SDK defines TOOLS in Debug (the editor) only, so a member inside
    /// <c>#if TOOLS</c> (or outside it) exists in some of them and not others; an exported game is built ExportDebug or
    /// ExportRelease.
    public static readonly string[] Configurations = { "Debug", "ExportDebug", "ExportRelease" };

    /// <see cref="Difference"/> for every one of <see cref="Configurations"/>, each listing in a folder named after its
    /// configuration; entries read <c>Configuration/File: ...</c>. A configuration with no listings fails closed.
    public static List<string> DifferenceByConfiguration(string baselineDir, string candidateDir)
        => Configurations.SelectMany(c => Difference(Path.Combine(baselineDir, c), Path.Combine(candidateDir, c)).Select(e => c + "/" + e)).ToList();

    public static List<string> Difference(string baselineDir, string candidateDir)
    {
        var entries = new List<string>();
        foreach (var file in Files)
        {
            string a = Read(Path.Combine(baselineDir, file)), b = Read(Path.Combine(candidateDir, file));
            var before = Blocks(a);
            var after = Blocks(b);
            foreach (var type in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
            {
                bool had = before.TryGetValue(type, out var old), has = after.TryGetValue(type, out var now);
                if (!has) { entries.Add($"{file}: - {old.Header}"); foreach (var l in old.Lines) entries.Add($"{file}: - {type} :: {l.Trim()}"); continue; }
                if (!had) { entries.Add($"{file}: + {now.Header}"); foreach (var l in now.Lines) entries.Add($"{file}: + {type} :: {l.Trim()}"); continue; }
                if (old.Header != now.Header) { entries.Add($"{file}: - {old.Header}"); entries.Add($"{file}: + {now.Header}"); }
                foreach (var l in old.Lines.Except(now.Lines, StringComparer.Ordinal)) entries.Add($"{file}: - {type} :: {l.Trim()}");
                foreach (var l in now.Lines.Except(old.Lines, StringComparer.Ordinal)) entries.Add($"{file}: + {type} :: {l.Trim()}");
            }
        }
        return entries;
    }

    private static string Read(string path)
        => File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : throw new GateException($"no listing at {path}");

    private sealed record Block(string Header, List<string> Lines);

    private static Dictionary<string, Block> Blocks(string listing)
    {
        var blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
        Block current = null;
        foreach (var line in listing.Split('\n'))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] != ' ')
            {
                string key = TypeKey(line);
                // A members-only header is its own block: the same type can head a tier's own block and another's.
                if (line.EndsWith(Listing.MembersOnly, StringComparison.Ordinal)) key += Listing.MembersOnly;
                if (blocks.ContainsKey(key)) throw new GateException($"two blocks for {key}");
                blocks[key] = current = new Block(line, new List<string>());
            }
            else current?.Lines.Add(line);
        }
        return blocks;
    }

    // The type's name in a header line: the token after its kind ("class", "record struct", "script" ...).
    private static string TypeKey(string header)
    {
        // An [Obsolete("...")] prefix first: its message may hold any word.
        if (header.StartsWith("[Obsolete(", StringComparison.Ordinal) && header.IndexOf(")] ", StringComparison.Ordinal) is var end and > 0)
            header = header[(end + 3)..];
        var m = HeaderName().Match(header);
        return m.Success ? m.Groups[2].Value : header;
    }

    [GeneratedRegex(@"(?:^|\s)(script|enum|interface|record struct|struct|delegate|record|class) ([^\s(<:]+(?:<[^>]*>)?)")]
    private static partial Regex HeaderName();

    public static string Text(List<string> entries) => string.Concat(entries.Select(e => e + "\n"));

    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string Sha256File(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    // ------------------------------------------------------------------ records

    /// <summary>The approval record the owner signs for this difference: what they approve, and nothing else.</summary>
    public static string ApprovalRecord(string repository, string baseline, string candidate, string diffText)
        => "gei-api-approval 1\n"
           + $"repository {repository}\n"
           + $"baseline {Commit(baseline)}\n"
           + $"candidate {Commit(candidate)}\n"
           + $"diff sha256:{Sha256(diffText)}\n"
           + $"entries {diffText.Count(c => c == '\n')}\n";

    private static string Commit(string sha)
        => Regex.IsMatch(sha, "^[0-9a-f]{40}$") ? sha : throw new GateException($"not a full commit id: {sha}");

    /// <summary>
    /// Whether the signed record approves exactly this: its first six lines must be the record for this repository,
    /// baseline, candidate and difference (later lines may only be notes, "note ..."), and its signature must verify
    /// against the allowed signers for <see cref="ApprovalNamespace"/>. Returns why not, or null.
    /// </summary>
    public static string CheckApproval(string recordPath, string signaturePath, string allowedSigners,
        string repository, string baseline, string candidate, string diffText)
    {
        var record = File.ReadAllText(recordPath);
        if (record.Contains('\r')) return "the record has carriage returns";
        var expected = ApprovalRecord(repository, baseline, candidate, diffText);
        if (!record.StartsWith(expected, StringComparison.Ordinal)) return "the record does not name this baseline, candidate and difference";
        var rest = record[expected.Length..].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (rest.Any(l => !l.StartsWith("note ", StringComparison.Ordinal))) return "the record has lines other than notes after its binding";
        return VerifySignature(recordPath, signaturePath, allowedSigners, ApprovalNamespace);
    }

    /// <summary>ssh-keygen -Y verify for a signer the allowed signers file names; returns why not, or null.</summary>
    public static string VerifySignature(string dataPath, string signaturePath, string allowedSigners, string ns)
    {
        if (!File.Exists(signaturePath)) return "no signature";
        var (code, output) = Run("ssh-keygen", ["-Y", "find-principals", "-s", signaturePath, "-f", allowedSigners], null);
        if (code != 0) return "the signature is not by an allowed signer";
        foreach (var principal in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (verified, _) = Run("ssh-keygen", ["-Y", "verify", "-f", allowedSigners, "-I", principal, "-n", ns, "-s", signaturePath], dataPath);
            if (verified == 0) return null;
        }
        return $"the signature does not verify for namespace {ns}";
    }

    private static (int Code, string Output) Run(string file, string[] args, string stdinPath)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdinPath != null, UseShellExecute = false };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start) ?? throw new GateException($"cannot run {file}");
        if (stdinPath != null)
        {
            using (var input = File.OpenRead(stdinPath)) input.CopyTo(p.StandardInput.BaseStream);
            p.StandardInput.Close();
        }
        string output = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output);
    }

    // ------------------------------------------------------------------ the trust record

    /// <summary>
    /// Everything on the trusted revision that can change a verdict, pinned by the trust record: the checker, the gate's
    /// workflow, scripts, policy and keys, the composite action that installs .NET, and every build input the build job
    /// takes from the trusted revision (project file, lock file, project.godot, .editorconfig, the consumer project
    /// template) plus the files MSBuild and NuGet would pick up if they appeared (global.json, nuget.config,
    /// Directory.Build.*, Directory.Packages.props). A path that does not exist is pinned as missing, so adding it is a
    /// change too. The trust record and its signature are the only files under .github/api-gate it does not pin.
    /// </summary>
    public static readonly string[] TrustRoot =
    {
        "tools/ApiGate",
        ".github/workflows/api-gate.yml",
        ".github/api-gate",
        ".github/actions/setup-dotnet",
        "GodotEnhancedInput.csproj",
        "packages.lock.json",
        "project.godot",
        ".editorconfig",
        ".github/consumer-smoke/ConsumerSmoke.csproj.template",
        ".github/consumer-smoke/project.godot",
        "global.json",
        "nuget.config",
        "NuGet.Config",
        "NuGet.config",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Build.rsp",
        "Directory.Packages.props",
    };

    private static readonly string[] TrustRecordFiles = { ".github/api-gate/trust.txt", ".github/api-gate/trust.txt.sig" };

    /// <summary>
    /// The pins of <see cref="TrustRoot"/> at an exact commit, read from git (never a working tree, so nothing untracked
    /// or locally edited counts): each path's blobs and their ids, hashed; "missing" for a path the commit lacks.
    /// </summary>
    public static IReadOnlyDictionary<string, string> TrustFields(string repo, string commit)
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in TrustRoot)
        {
            var (code, listing) = Run("git", ["-C", repo, "ls-tree", "-r", "--full-tree", Commit(commit), "--", path], null);
            if (code != 0) throw new GateException($"git ls-tree failed for {commit}:{path}");
            var lines = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(l => !TrustRecordFiles.Contains(l[(l.IndexOf('\t') + 1)..], StringComparer.Ordinal)).ToList();
            fields["pin " + path] = lines.Count == 0 ? "missing" : "sha256:" + Sha256(string.Concat(lines.Select(l => l + "\n")));
        }
        return fields;
    }

    /// <summary>A file at an exact commit, written to a temporary file (for ssh-keygen), or null when the commit lacks it.</summary>
    public static string FileAt(string repo, string commit, string path)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-C", repo, "show", $"{Commit(commit)}:{path}" }) start.ArgumentList.Add(a);
        using var p = Process.Start(start) ?? throw new GateException("cannot run git");
        using var bytes = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(bytes);
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) return null;
        string file = Path.Combine(Path.GetTempPath(), "api-gate-" + Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(path));
        File.WriteAllBytes(file, bytes.ToArray());
        return file;
    }

    public static string Git(string repo, params string[] args)
    {
        var (code, output) = Run("git", ["-C", repo, .. args], null);
        return code == 0 ? output.Trim() : null;
    }

    /// <summary>The trust record's text for a commit, for the owner to review and sign (namespace gei-api-trust).</summary>
    public static string TrustRecord(string repo, string commit, string repository, string baseline)
    {
        var text = new StringBuilder("gei-api-trust 1\n")
            .Append($"repository {repository}\n")
            .Append($"baseline {Commit(baseline)}\n")
            .Append($"baseline-addon-tree {Git(repo, "rev-parse", $"{baseline}:addons/godot_enhanced_input") ?? throw new GateException("the baseline has no add-on")}\n");
        foreach (var (name, value) in TrustFields(repo, commit)) text.Append($"{name} {value}\n");
        return text.ToString();
    }

    /// <summary>
    /// Checks the trust record of an exact commit: signed for <see cref="TrustNamespace"/> by a key in
    /// <paramref name="allowedSigners"/> (always the trusted revision's), for this repository, with every pin equal to
    /// the commit's own <see cref="TrustFields"/> and nothing it does not know. Returns the baseline it pins (and its add-on
    /// tree), or throws why not.
    /// </summary>
    public static (string Baseline, string AddonTree) CheckTrust(string repo, string commit, string repository, string allowedSigners)
    {
        string record = FileAt(repo, commit, TrustRecordFiles[0]) ?? throw new GateException($"no trust record (.github/api-gate/trust.txt) at {commit}");
        string signature = FileAt(repo, commit, TrustRecordFiles[1]);
        var why = VerifySignature(record, signature ?? record + ".none", allowedSigners, TrustNamespace);
        if (why != null) throw new GateException("the trust record is not signed by the owner: " + why);
        var text = File.ReadAllText(record);
        if (text.Contains('\r')) throw new GateException("the trust record has carriage returns");
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.FirstOrDefault() != "gei-api-trust 1") throw new GateException("the trust record has no header");
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1).Where(l => !l.StartsWith("note ", StringComparison.Ordinal)))
        {
            int cut = line.LastIndexOf(' ');
            if (cut <= 0 || !fields.TryAdd(line[..cut], line[(cut + 1)..])) throw new GateException($"the trust record has a malformed or repeated line: {line}");
        }
        if (fields.GetValueOrDefault("repository") != repository) throw new GateException("the trust record is for another repository");
        var actual = TrustFields(repo, commit);
        foreach (var (name, value) in actual)
            if (!fields.TryGetValue(name, out var pinned) || pinned != value)
                throw new GateException($"the trust record pins {name[4..]} as {pinned ?? "nothing"}, but it is {value}: a change to the judge needs a new signed trust record");
        var unknown = fields.Keys.Where(k => !actual.ContainsKey(k) && k is not ("repository" or "baseline" or "baseline-addon-tree")).ToList();
        if (unknown.Count > 0) throw new GateException("the trust record has fields this checker does not know: " + string.Join(", ", unknown));
        string baseline = Commit(fields.GetValueOrDefault("baseline") ?? "");
        string tree = fields.GetValueOrDefault("baseline-addon-tree") ?? throw new GateException("the trust record pins no add-on tree");
        if (Git(repo, "rev-parse", $"{baseline}:addons/godot_enhanced_input") != tree)
            throw new GateException("the baseline's add-on tree is not the one the trust record pins");
        return (baseline, tree);
    }
}
