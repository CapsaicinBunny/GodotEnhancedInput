using System.Reflection;
using System.Text.Json;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>A trace with the log it is expected to give (a golden file).</summary>
public sealed class GoldenTrace
{
    public InputTrace Trace { get; set; }
    public TraceLog Log { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, InputTrace.Json);

    public static GoldenTrace FromJson(string json) => JsonSerializer.Deserialize<GoldenTrace>(json, InputTrace.Json);
}

/// <summary>Where traces live: golden files and pinned regressions in the test project, failures in a temporary folder.</summary>
public static class TraceFiles
{
    /// <summary>The test project's Harness folder (golden and regression traces are read from the sources, not the build output).</summary>
    public static string HarnessDir
    {
        get
        {
            var project = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "GodotProjectDir")?.Value ?? "..";
            return Path.Combine(project, "GodotEnhancedInput.Tests", "Harness");
        }
    }

    public static string GoldenDir => Path.Combine(HarnessDir, "Golden");

    public static string RegressionDir => Path.Combine(HarnessDir, "Regressions");

    /// <summary>Set to 1 to rewrite golden files from the current runtime instead of comparing with them.</summary>
    public static bool WriteGolden => System.Environment.GetEnvironmentVariable("GEI_WRITE_GOLDEN") == "1";

    /// <summary>
    /// Saves a failing case for inspection and replay: the trace and both logs, in <c>GEI_TRACE_OUT</c> (default: a
    /// folder under the system's temporary folder). Returns the folder.
    /// </summary>
    public static string SaveFailure(string name, InputTrace trace, TraceLog expected, TraceLog actual)
    {
        string root = System.Environment.GetEnvironmentVariable("GEI_TRACE_OUT");
        if (string.IsNullOrEmpty(root)) root = Path.Combine(Path.GetTempPath(), "gei-traces");
        string dir = Path.Combine(root, $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "trace.json"), trace.ToJson());
        if (expected != null) File.WriteAllText(Path.Combine(dir, "expected.json"), expected.ToJson());
        if (actual != null) File.WriteAllText(Path.Combine(dir, "actual.json"), actual.ToJson());
        return dir;
    }
}
