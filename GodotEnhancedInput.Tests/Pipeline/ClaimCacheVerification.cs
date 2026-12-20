using System.Runtime.CompilerServices;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Every player the tests make works each kept consumption claim out afresh as well and throws where the two differ
/// (<c>InputPlayer.VerifyClaimCache</c>), so the whole suite checks the claim cache against the uncached claims at every
/// ask. Off for benchmark runs (<c>GEI_BENCH_OUT</c> set, the workflows and the local recipe), which measure the cache
/// as a game runs it, and with <c>GEI_CLAIM_VERIFY=0</c>. Kept out of the measurement fixtures so it does not change
/// their hash.
/// </summary>
internal static class ClaimCacheVerification
{
    [ModuleInitializer]
    internal static void VerifyEveryClaim()
    {
        bool benchmarking = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GEI_BENCH_OUT"));
        InputPlayer.VerifyClaimCacheByDefault = !benchmarking && Environment.GetEnvironmentVariable("GEI_CLAIM_VERIFY") != "0";
    }
}
