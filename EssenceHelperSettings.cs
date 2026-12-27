using System.Drawing;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;
using Newtonsoft.Json;

namespace EssenceHelper;

[Submenu]
public class DisplaySettings
{
    [Menu("Show advice", "Shows EXALT, CORRUPT or SKIP on the monolith")]
    public ToggleNode ShowAdvice { get; set; } = new ToggleNode(true);

    [Menu("Show corruption summary")]
    public ToggleNode ShowCorruptionSummary { get; set; } = new ToggleNode(true);

    [Menu("Show released monster essences",
        "When you release a monolith's monster, shows its name and its essences with their prices at the top of the " +
        "screen, until it dies or you leave the area.")]
    public ToggleNode ShowReleasedEssences { get; set; } = new ToggleNode(true);

    /// <summary>Draws ShowHiddenEssences, which another plugin can block.</summary>
    [Menu("")]
    [JsonIgnore]
    public CustomNode HiddenEssencesToggle { get; set; } = new CustomNode();

    [IgnoreMenu]
    public ToggleNode ShowHiddenEssences { get; set; } = new ToggleNode(true);

    [Menu("Hidden essences background opacity", "0 = see-through, 255 = solid")]
    [ConditionalDisplay(nameof(ShowHiddenEssences))]
    public RangeNode<int> HiddenEssencesOpacity { get; set; } = new RangeNode<int>(245, 0, 255);

    [Menu(null, "Draw over the open left/right panels instead of stopping at their edge")]
    public ToggleNode DisableDrawRegionLimiting { get; set; } = new ToggleNode(false);

    [Menu(null, "Keep drawing while a fullscreen panel is open")]
    public ToggleNode IgnoreFullscreenPanels { get; set; } = new ToggleNode(false);

    [Menu(null, "Keep drawing while a large panel is open")]
    public ToggleNode IgnoreLargePanels { get; set; } = new ToggleNode(false);

    [Menu("Price text color")]
    public ColorNode PriceTextColor { get; set; } = Color.FromArgb(216, 216, 216);

    [Menu("Valuable price color")]
    public ColorNode ValuablePriceColor { get; set; } = Color.FromArgb(238, 130, 145);

    [Menu("Valuable price threshold", "Prices at or above this (exalted) use the valuable color")]
    public RangeNode<int> ValuableThreshold { get; set; } = new RangeNode<int>(50, 0, 10000);

    [Menu("Price background color")]
    public ColorNode PriceBackgroundColor { get; set; } = Color.Black;

    [Menu("Panel background color")]
    public ColorNode PanelBackgroundColor { get; set; } = Color.FromArgb(245, 10, 8, 6);

    [Menu("Panel label color")]
    public ColorNode PanelLabelColor { get; set; } = Color.FromArgb(150, 150, 150);

    [Menu("Profit color")]
    public ColorNode ProfitColor { get; set; } = Color.FromArgb(0, 240, 56);

    [Menu("Loss color")]
    public ColorNode LossColor { get; set; } = Color.FromArgb(255, 80, 80);
}

/// <summary>
/// 1.0 Conquerors of Wraeclast Atlas passives. Read from the game when Corruption > Read Atlas passives from game is on;
/// the values below are used only when it can't be. AtlasPassivesMenu draws the whole section as one panel, and
/// AtlasPassives holds what each passive is worth.
/// </summary>
[Submenu]
public class AtlasPassivesSettings
{
    public const int MaxExaltLimit = 5;

    [Menu("")]
    [JsonIgnore]
    public CustomNode Panel { get; set; } = new CustomNode();

    [IgnoreMenu]
    public ToggleNode CorruptedLattices { get; set; } = new ToggleNode(false);

    [IgnoreMenu]
    public CorruptedLatticeOption CorruptedLatticesChoice { get; set; } = CorruptedLatticeOption.AlwaysChangeEssences;

    [IgnoreMenu]
    public ToggleNode IntensifyingEnergies { get; set; } = new ToggleNode(false);

    [IgnoreMenu]
    public ToggleNode DoryanisScience { get; set; } = new ToggleNode(false);

    [IgnoreMenu]
    public ToggleNode CrystallineOvergrowth { get; set; } = new ToggleNode(false);

    [IgnoreMenu]
    public ToggleNode DesertAdept { get; set; } = new ToggleNode(false);

    /// <summary>History of the Faridun, with Desert chosen.</summary>
    [IgnoreMenu]
    public ToggleNode FaridunCountsAsDesert { get; set; } = new ToggleNode(false);

    /// <summary>Index into AtlasPassives.EssenceDowsing; -1 = not allocated.</summary>
    [IgnoreMenu]
    public int EssenceDowsingChoice { get; set; } = -1;

    /// <summary>Index into AtlasPassives.CrystallinePatterns; -1 = not allocated.</summary>
    [IgnoreMenu]
    public int CrystallinePatternsChoice { get; set; } = -1;

    /// <summary>Exalted Orbs per monolith.</summary>
    [IgnoreMenu]
    public RangeNode<int> ExaltLimit { get; set; } = new RangeNode<int>(0, 0, MaxExaltLimit);

    /// <summary>The Corrupted Lattices choice, or null when it isn't allocated.</summary>
    [JsonIgnore]
    [IgnoreMenu]
    public CorruptedLatticeOption? LatticeOption
    {
        get => CorruptedLattices.Value ? CorruptedLatticesChoice : null;
        set
        {
            CorruptedLattices.Value = value != null;
            if (value is { } option)
                CorruptedLatticesChoice = option;
        }
    }
}

[Submenu]
public class CorruptionSettings
{
    public const string RiskExpectedValue = "Expected value";
    public const string RiskWinChance = "Win chance";
    public const string RiskLimitLoss = "Limit loss";

    [Menu("Corrupt only",
        "Ignore Exalted Orbs: only advise CORRUPT or SKIP. When off, EXALT is advised when it pays off by itself " +
        "and corrupting right away isn't better, or doesn't pass Risk. Recalculated after each orb")]
    public ToggleNode CorruptOnly { get; set; } = new ToggleNode(false);

    [JsonIgnore]
    [IgnoreMenu]
    public bool SuggestsExalts => !CorruptOnly.Value;

    [Menu("Suggest Exalted Orbs without having any",
        "Off: EXALT is only advised with an Exalted Orb in your inventory, and counts no more than you carry.\n" +
        "On: Exalted Orbs are considered even when you carry none")]
    [ConditionalDisplay(nameof(SuggestsExalts))]
    public ToggleNode AlwaysSuggestExalts { get; set; } = new ToggleNode(false);

    [Menu("Risk", "Expected value: corrupt when the expected profit reaches Minimum profit.\n" +
                  "Win chance: the same, and the chance to profit must reach Minimum win chance.\n" +
                  "Limit loss: the same, and the average loss must stay under Maximum average loss.")]
    public ListNode Risk { get; set; } = new ListNode { Value = RiskExpectedValue };

    [Menu("Minimum profit", "Exalted, after the Vaal Orb")]
    public RangeNode<int> MinimumProfit { get; set; } = new RangeNode<int>(15, 0, 1000);

    [JsonIgnore]
    [IgnoreMenu]
    public bool ShowMinimumWinChance => Risk.Value == RiskWinChance;

    [Menu("Minimum win chance %")]
    [ConditionalDisplay(nameof(ShowMinimumWinChance))]
    public RangeNode<int> MinimumWinChance { get; set; } = new RangeNode<int>(30, 0, 100);

    [JsonIgnore]
    [IgnoreMenu]
    public bool ShowMaximumAverageLoss => Risk.Value == RiskLimitLoss;

    [Menu("Maximum average loss", "Exalted, Vaal Orb included")]
    [ConditionalDisplay(nameof(ShowMaximumAverageLoss))]
    public RangeNode<int> MaximumAverageLoss { get; set; } = new RangeNode<int>(10, 0, 1000);

    [JsonIgnore]
    [IgnoreMenu]
    public CorruptionRisk RiskMode => Risk.Value switch
    {
        RiskWinChance => CorruptionRisk.WinChance,
        RiskLimitLoss => CorruptionRisk.LimitLoss,
        _ => CorruptionRisk.ExpectedValue,
    };

    [Menu("Read Atlas passives from game",
        "Read your Atlas passives from the game. Turn off to set them by hand in the section below.\n" +
        "Experimental: If 'not read' is displayed, open atlas and master panel once per game")]
    public ToggleNode ReadAtlasFromGame { get; set; } = new ToggleNode(true);

    [Menu("Warn when Atlas passives aren't found",
        "Shows \"Open Atlas and Master panels\" on the monolith in place of CORRUPT / EXALT / SKIP.\n" +
        "To fix it, open the Atlas and the Masters panel once per game")]
    [ConditionalDisplay(nameof(ReadAtlasFromGame))]
    public ToggleNode WarnAtlasNotRead { get; set; } = new ToggleNode(true);

    [Menu("1.0 Conquerors of Wraeclast")]
    public AtlasPassivesSettings AtlasPassives { get; set; } = new AtlasPassivesSettings();
}

[Submenu]
public class PriceSettings
{
    /// <summary>Draws DisplayPrices, which another plugin can block. For menu display only</summary>
    [Menu("")]
    [JsonIgnore]
    public CustomNode PricesToggle { get; set; } = new CustomNode();

    [IgnoreMenu]
    public ToggleNode DisplayPrices { get; set; } = new ToggleNode(true);

    [Menu("Display upgrade price", "Greater essences: Greater price -> Perfect price")]
    public ToggleNode DisplayUpgradePrice { get; set; } = new ToggleNode(true);

    [Menu("Display upgrade for Perfect Essence", "Price range of the corrupted essences, e.g. 5 -> (8-200)")]
    [ConditionalDisplay(nameof(DisplayUpgradePrice))]
    public ToggleNode DisplayPerfectUpgrade { get; set; } = new ToggleNode(false);
}

[Submenu]
public class DebugSettings
{
    [Menu("Write calculation log", "Writes the full calculation of each new monolith result to the log folder")]
    public ToggleNode WriteLog { get; set; } = new ToggleNode(false);

    [Menu("Rows per table", "How many paths and final results the log lists, most likely first")]
    [ConditionalDisplay(nameof(WriteLog))]
    public RangeNode<int> TableRows { get; set; } = new RangeNode<int>(20, 5, 200);

    [Menu("Write before / after log",
        "When you corrupt a monolith, adds a row to corruptions.csv: essences before and after and the guessed outcomes. " +
        "If the Vaal frees the monster, the essences it carries are the \"after\"")]
    public ToggleNode WriteCorruptionLog { get; set; } = new ToggleNode(false);

    [Menu("Scan offsets")]
    [JsonIgnore]
    public ButtonNode ScanOffsets { get; set; } = new ButtonNode();

    [Menu("Show essences of released monsters",
        "Searches every nearby monster for essences and shows the ones found in the released monster window at the top " +
        "of the screen, until they die or you leave the area")]
    [JsonIgnore]
    public ButtonNode FindReleasedMonsters { get; set; } = new ButtonNode();

    [Menu("Open log folder")]
    [JsonIgnore]
    public ButtonNode OpenLogFolder { get; set; } = new ButtonNode();
}

public class EssenceHelperSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(false);

    public DisplaySettings Display { get; set; } = new DisplaySettings();
    public CorruptionSettings Corruption { get; set; } = new CorruptionSettings();
    public PriceSettings Price { get; set; } = new PriceSettings();
    public DebugSettings Debug { get; set; } = new DebugSettings();
}
