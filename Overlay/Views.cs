using System.Collections.Generic;
using System.Drawing;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace EssenceHelper;

/// <summary>An essence with its price, and what an Upgrade would make it worth.</summary>
/// <param name="Rect">Its line on the label; empty for essences the label doesn't show.</param>
/// <param name="UpgradePrice">Greater: the Perfect essence's price.</param>
/// <param name="UpgradeRange">Perfect: the lowest and highest corrupted essence price.</param>
internal sealed record PricedEssence(Essence Essence, RectangleF Rect, double? Price, double? UpgradePrice,
    (double Min, double Max)? UpgradeRange)
{
    public string Name => Essence.BaseName;

    public static PricedEssence Create(Essence essence, RectangleF rect, NinjaPrices prices, PriceSettings settings, bool showUpgrade)
    {
        double? upgradePrice = null;
        (double Min, double Max)? upgradeRange = null;
        if (showUpgrade && settings.DisplayUpgradePrice && essence.IsRegular)
        {
            if (essence.Tier == Essence.Perfect)
            {
                if (settings.DisplayPerfectUpgrade)
                    upgradeRange = prices.CorruptedRange;
            }
            else if (essence.Tier == Essence.Greater)
            {
                upgradePrice = prices.Price(essence.WithTier(Essence.Perfect));
            }
        }

        return new PricedEssence(essence, rect, prices.Price(essence), upgradePrice, upgradeRange);
    }
}

/// <param name="IsProblem">The first line gets the loss colour.</param>
internal sealed record Notice(string[] Lines, bool IsProblem = true);

/// <summary>What the overlay draws for one monolith this frame.</summary>
/// <param name="Hidden">Essences read from memory that the label folds into "...and N other Essences".</param>
/// <param name="UnreadHidden">Essences hidden by the label that memory couldn't supply; no advice then.</param>
/// <param name="Notice">What to show above the monolith instead of advice, if anything.</param>
/// <param name="AllEssences">Every essence the monolith holds, as the advice used them.</param>
/// <param name="MissingOrb">The advice with the orb the player lacks for it, or null when nothing is missing.</param>
/// <param name="Recalculating">Corruption is from before a price change, and the new result isn't ready yet.</param>
/// <param name="Warnings">What to know about the advice's numbers, one line each.</param>
internal sealed record MonolithView(
    long Id,
    MonolithLabel Label,
    List<PricedEssence> Essences,
    List<PricedEssence> Hidden,
    int UnreadHidden,
    bool IsCorrupted,
    CorruptionDecision? Corruption,
    AtlasSetup Atlas,
    Notice Notice,
    Essence[] AllEssences,
    string MissingOrb,
    bool Recalculating,
    IReadOnlyList<string> Warnings)
{
    public RectangleF TitleRect => Label.TitleRect;

    public Color? NameColor => Label.NameColor;
}

/// <summary>A released essence monster and the essences it carries.</summary>
internal sealed record ReleasedMonsterView(string Name, List<PricedEssence> Essences);
