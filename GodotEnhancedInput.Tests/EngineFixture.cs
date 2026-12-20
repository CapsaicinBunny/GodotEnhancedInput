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

    // Every class of the plugin that GDScript can see is a script Godot loads by its path, and this loads and holds
    // every one for the whole run (over a few engine frames if need be; one that never loads fails the run here, by its
    // path, instead of crashing a test).
    //
    // Holding them hides an engine defect, godotengine/godot#109711. It has nothing to do with a fresh build. When the
    // .NET finalizer releases the last instance of a RefCounted class, that class's script is destroyed on the finalizer
    // thread, and a `new` of the class on the main thread at that moment aborts the process: a fatal "script.is_null()"
    // in tie_user_managed_to_unmanaged. With every script held, the count never reaches zero, so the defect cannot fire
    // in this suite. A green run is therefore no evidence that a game is protected. Games run without this hold. They
    // have only the add-on's narrower workaround (ScriptRetention: its own classes, from its first object on), and that
    // workaround is tested without this hold by tools/script-lifetime/run.sh in the official Godot binary.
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

    // Tests drop Godot objects (users' handles, mostly) without disposing them, leaving them to the .NET finalizer.
    // Whatever it has not run on by the time Godot shuts down, Godot reports at exit: "Leaked unsafe reference to
    // object: user 0.1@…" for each handle and "N ObjectDB instances were leaked". How many were still waiting
    // depended on when the collector last ran, so the count changed from run to run. They are finalized here, while
    // Godot still runs, with a frame after each pass for what the releases queue.
    private void ReleaseUndisposedObjects()
    {
        for (int pass = 0; pass < 3; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            _engine.Update(0);
        }
    }

    public void Dispose()
    {
        try { ReleaseUndisposedObjects(); }
        catch (Exception e) { Console.WriteLine($"[EngineFixture] releasing undisposed objects failed: {e}"); }
        try { _godot.Dispose(); }
        finally { _engine.Dispose(); }
    }
}

[CollectionDefinition("Godot", DisableParallelization = true)]
public sealed class GodotCollection : ICollectionFixture<EngineFixture> { }
