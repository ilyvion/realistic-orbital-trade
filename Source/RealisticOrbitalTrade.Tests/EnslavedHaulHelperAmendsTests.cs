using DevTools.Testing;

namespace RealisticOrbitalTrade.Tests;

// Enslaving an arrested haul helper keeps it from the guild, so making amends charges for it.
[TestFixture(TestType.Playing)]
[LoadIfModsActive("ludeon.rimworld.ideology")]
internal sealed class EnslavedHaulHelperAmendsTests
{
    [Test]
    public static void EnslavingAnArrestedHaulHelperChargesForIt()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var pawn = LostHaulHelperAmendsTests.SpawnArrestedHaulHelper(scene);

        GenGuest.EnslavePrisoner(scene.Negotiator, pawn);

        LostHaulHelperAmendsTests.ExpectLost(pawn, "enslaved");
        LostHaulHelperAmendsTests.ExpectLostLetter(pawn, LostHaulHelperAmendsTests.KeptLetter);
    }
}
