using System.Reflection;
using Godot;
using Engine = twodog.Engine;

namespace GodotEnhancedInput.Tests;

/// <summary>Starts one headless Godot (through 2dog) for the whole test run.</summary>
public sealed class EngineFixture : IDisposable
{
    private readonly Engine _engine;
    private readonly GodotInstance _godot;

    public SceneTree Tree => _engine.Tree;

    /// <summary>
    /// Runs one engine frame of <paramref name="seconds"/>: input flushed, physics steps, process. Only tests that need
    /// Godot's own input path and loop order call it (latency); the rest drive players directly.
    /// </summary>
    public bool Frame(double seconds) => _engine.Update(seconds);

    public EngineFixture()
    {
        var projectDir = Assembly
            .GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GodotProjectDir")
            ?.Value ?? "..";

        _engine = new Engine(
            "GodotEnhancedInputTests",
            projectDir,
            "--headless",
            "--rendering-driver", "dummy",
            "--audio-driver", "Dummy");
        _godot = _engine.Start();
        try { LoadPluginScripts(); }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Every class of the plugin that GDScript can see is a script Godot loads by its path. Right after a build, a test
    // that makes such an object (a ContextHandle, say) before Godot can load its script crashed the run with a fatal
    // "script.is_null()" in tie_user_managed_to_unmanaged (seen once in about six runs, on the first run after a
    // rebuild). So every one is loaded before any test, over a few engine frames if need be; one that never loads fails
    // the run here, by its path, instead of crashing a test.
    private void LoadPluginScripts()
    {
        var missing = new List<string>();
        var paths = typeof(EnhancedInput).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes<ScriptPathAttribute>()).Select(a => a.Path).Distinct();
        foreach (var path in paths)
        {
            if (!Godot.FileAccess.FileExists(path))   // a class outside a file of its name: `new` on it is the same fatal
            {
                missing.Add(path + " (no such file)");
                continue;
            }
            Script script = null;
            for (int attempt = 0; attempt < 20 && script == null; attempt++)
            {
                script = ResourceLoader.Load<Script>(path);
                if (script != null) break;
                // Said each time, so a run where it happens explains itself rather than being retried away.
                Console.WriteLine($"[EngineFixture] {path} did not load (attempt {attempt + 1}; ResourceLoader.Exists: {ResourceLoader.Exists(path)}; Godot's own error is above)");
                _engine.Update(0);
            }
            if (script == null) missing.Add(path);
            else _scripts.Add(script);   // kept for the run: a cached script is what a new object of its class is tied to
        }
        if (missing.Count > 0)
            throw new InvalidOperationException($"Godot could not load these plugin scripts: {string.Join(", ", missing)}");
    }

    private readonly List<Script> _scripts = new();

    public void Dispose()
    {
        try { _godot.Dispose(); }
        finally { _engine.Dispose(); }
    }
}

[CollectionDefinition("Godot", DisableParallelization = true)]
public sealed class GodotCollection : ICollectionFixture<EngineFixture> { }
