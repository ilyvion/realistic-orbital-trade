using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// That an integration loaded is only logged with RimWorld's verbose logging on. The message is
// logged once, while the game starts, and constructing an integration again would apply its patches
// twice, so this checks which log method each one calls. Needs every integrated mod active; see
// TestPlans/Integrations.xml.
[TestFixture(TestType.MainMenu)]
[LoadIfModsActive(
    "supes.autoseller.core",
    "zeracronius.dynamictradeinterface",
    "memegoddess.findandtrade",
    "krelinos.socialexpfromtrade",
    "neronix17.tweaksgalore",
    "mlie.wehadatrader"
)]
internal sealed class IntegrationLoadedLoggingTests
{
    private const int IntegrationCount = 6;

    [Test]
    public static void IntegrationsOnlyLogThatTheyLoadedAsVerbose()
    {
        var integrations = LoadedModManager
            .ModHandles.Select(mod => mod.GetType())
            .Where(type =>
                type.Assembly.GetName().Name is { } name
                && name.StartsWith("RealisticOrbitalTrade.", StringComparison.Ordinal)
            )
            .ToList();
        Expect.AreEqual(IntegrationCount, integrations.Count, "Not every integration loaded");

        foreach (var integration in integrations)
        {
            var logCalls = PatchProcessor
                .GetOriginalInstructions(AccessTools.DeclaredMethod(integration, "Construct"))
                .Select(instruction => instruction.operand)
                .OfType<MethodInfo>()
                .Where(method => method.Name.StartsWith("Log", StringComparison.Ordinal))
                .Select(method => method.Name)
                .ToList();

            Expect.AreEqual(
                nameof(IlyvionMod.LogVerboseMessage),
                string.Join(", ", logCalls),
                $"Log calls made by {integration.Name}"
            );
        }
    }
}
