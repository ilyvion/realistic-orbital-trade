[assembly: InternalsVisibleTo("RealisticOrbitalTrade.TweaksGalore")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.WeHadATrader")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.DynamicTradeInterface")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.AutoSeller")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.AutoSeller.Tests")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.SocialEXPFromTrade")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.SocialEXPFromTrade.Tests")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.FindTrade")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.FindTrade.Tests")]
[assembly: InternalsVisibleTo("RealisticOrbitalTrade.Tests")]

namespace RealisticOrbitalTrade;

internal partial class RealisticOrbitalTradeMod
{
    partial void Construct()
    {
        _ = PatchAll(Constants.Id);

        _ = GetSettings<Settings>();
    }

    public override void DoSettingsWindowContents(Rect inRect)
    {
        base.DoSettingsWindowContents(inRect);
        Settings.DoSettingsWindowContents(inRect);
    }

    protected override bool HasSettings => true;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
internal sealed class HotSwappableAttribute : Attribute { }
