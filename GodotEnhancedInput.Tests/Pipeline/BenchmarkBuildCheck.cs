using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Refuses to benchmark an unoptimized build (#117). Benchmarks run with <c>GEI_BENCH_OUT</c> set (the workflows and the
/// local recipe); the plugin and these tests must then be built with <c>-p:Optimize=true</c>. An incremental optimized
/// rebuild after a plain Debug build can keep the unoptimized plugin assembly in <c>.godot/mono/temp</c>, which once made
/// a local run read 2 to 2.7 times slower than it was. The process stops before any test runs, so no number from such a
/// build is written. Kept out of the measurement fixtures so it does not change their hash.
/// </summary>
internal static class BenchmarkBuildCheck
{
    [ModuleInitializer]
    internal static void RefuseUnoptimizedBenchmarks()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GEI_BENCH_OUT"))) return;
        // The assemblies this process actually loaded, not what the build was asked for.
        var loaded = new[] { typeof(EnhancedInput).Assembly, typeof(BenchmarkBuildCheck).Assembly };
        bool Unoptimized(Assembly a) => a.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;
        Console.Error.WriteLine("Benchmark build check: " + string.Join(", ",
            loaded.Select(a => $"{a.GetName().Name} {(Unoptimized(a) ? "UNOPTIMIZED" : "optimized")} ({a.Location})")));
        var unoptimized = loaded.Where(Unoptimized).Select(a => $"{a.GetName().Name} ({a.Location})").ToArray();
        if (unoptimized.Length == 0) return;
        Console.Error.WriteLine(
            $"Benchmark refused: built without optimization: {string.Join(", ", unoptimized)}. Build with " +
            "-p:Optimize=true from a clean state (delete .godot/mono/temp and the test project's bin and obj), then run again.");
        Environment.Exit(3);
    }
}
