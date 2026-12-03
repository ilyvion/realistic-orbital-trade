using DevTools.Testing;
using RealisticOrbitalTrade.SocialEXPFromTrade.Patch;

namespace RealisticOrbitalTrade.SocialEXPFromTrade.Tests;

// Social Experience from Trade's patch class has a different name in different builds, and the
// integration has to load with every one of them.
[TestFixture(TestType.MainMenu)]
internal sealed class SocialExpPatchTargetTests
{
    [Test]
    public static void EitherPatchClassNameIsFound()
    {
        foreach (
            var existingName in new[]
            {
                "SocialEXPFromTrade.AddSocialExperiencePoints",
                "SocialEXPFromTrade.Patch1",
            }
        )
        {
            var found = SocialEXPFromTrade_TryExecute_Postfix.FindTheirPatchClass(name =>
                name == existingName ? typeof(SocialExpPatchTargetTests) : null
            );

            Expect.AreEqual(typeof(SocialExpPatchTargetTests), found, existingName);
        }
    }

    [Test]
    public static void NoKnownPatchClassThrows() =>
        _ = Expect.Throws<TypeLoadException>(() =>
            _ = SocialEXPFromTrade_TryExecute_Postfix.FindTheirPatchClass(_ => null)
        );

    [Test]
    public static void InstalledPostfixIsPatched()
    {
        var patches = Harmony.GetPatchInfo(SocialEXPFromTrade_TryExecute_Postfix.TargetMethod());

        Expect.IsTrue(
            patches != null && patches.Prefixes.Any(patch => patch.owner == Constants.Id),
            "Social Experience from Trade's postfix isn't patched"
        );
    }
}
