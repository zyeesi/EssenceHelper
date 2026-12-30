using System;
using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

/// <summary>What one corruption of an essence monolith does.</summary>
public enum CorruptionOutcome
{
    /// <summary>The monster is released, with the essences as they are.</summary>
    Freed,

    /// <summary>One more essence (see AddedEssenceOdds).</summary>
    Add,

    /// <summary>Every essence becomes a random type of its tier, picked with the type weights.</summary>
    Reroll,

    /// <summary>One or more regular essences move up a tier; a Perfect one becomes a random corrupted essence.</summary>
    Upgrade,
}

/// <summary>The chance of each outcome when a monolith is corrupted once. The chances add up to 1.</summary>
public sealed record CorruptionOdds(IReadOnlyList<(CorruptionOutcome Outcome, double Chance)> Outcomes)
{
    public double ChanceOf(CorruptionOutcome outcome) => Outcomes.Where(o => o.Outcome == outcome).Sum(o => o.Chance);

    /// <summary>These odds without one outcome, its chance split evenly over the given others.</summary>
    public CorruptionOdds Without(CorruptionOutcome removed, params CorruptionOutcome[] splitOver)
    {
        var share = ChanceOf(removed) / splitOver.Length;
        return new CorruptionOdds(Outcomes
            .Where(o => o.Outcome != removed)
            .Select(o => splitOver.Contains(o.Outcome) ? (o.Outcome, o.Chance + share) : o)
            .ToList());
    }

    /// <summary>"Freed 31%, Add 31%, Reroll 31%, Upgrade 7%".</summary>
    public string Text => string.Join(", ", Outcomes.Select(o => $"{o.Outcome} {o.Chance * 100:0.#}%"));
}

/// <summary>The essence an Add outcome or an Exalted Orb gives, and the type a Reroll picks.</summary>
/// <param name="PerfectChance">Chance an added essence is Perfect; otherwise it is Greater.</param>
/// <param name="TypeChanceIncrease">Increased chance of a type, by essence name, as a fraction ("Ice": 1.5 = 150%). It
/// weights the type of added and rerolled essences alike.</param>
public sealed record AddedEssenceOdds(double PerfectChance, IReadOnlyDictionary<string, double> TypeChanceIncrease)
{
    /// <summary>
    /// Chance an added essence is Perfect before any "increased chance to find Perfect Essences", which multiplies it.
    /// A placeholder estimate.
    /// </summary>
    public const double BasePerfectChance = 0.2;

    /// <summary>The tiers an added essence can have: Perfect with PerfectChance, otherwise Greater.</summary>
    public static readonly int[] Tiers = [Essence.Greater, Essence.Perfect];

    public static readonly AddedEssenceOdds Base = new(BasePerfectChance, new Dictionary<string, double>());

    public static AddedEssenceOdds For(double perfectChanceIncrease, IReadOnlyDictionary<string, double> typeChanceIncrease)
        => new(Math.Clamp(BasePerfectChance * (1 + perfectChanceIncrease), 0, 1), typeChanceIncrease);

    /// <summary>The tiers an added essence can have, with their chances.</summary>
    public IEnumerable<(int Tier, double Chance)> TierChances
    {
        get
        {
            if (PerfectChance < 1)
                yield return (Essence.Greater, 1 - PerfectChance);
            if (PerfectChance > 0)
                yield return (Essence.Perfect, PerfectChance);
        }
    }

    /// <summary>Relative weight of a type, for added and rerolled essences: 1 + its increase.</summary>
    public double TypeWeight(Essence essence) => 1 + TypeChanceIncrease.GetValueOrDefault(essence.Name);
}

/// <summary>
/// Everything about the game that decides what a Vaal Orb and an Exalted Orb do to an essence monolith. The base game's
/// rules are Base; Atlas passives change them (AtlasPassives builds the rules for the current area).
/// </summary>
/// <param name="Odds">The outcome chances of one corruption.</param>
/// <param name="GuaranteedCorruptions">How many times one Vaal Orb always corrupts.</param>
/// <param name="ExtraCorruptionChance">Chance (0 to 1) of one more corruption after the guaranteed ones.</param>
/// <param name="AddedEssence">The essence an Add outcome or an Exalted Orb gives.</param>
/// <param name="ExtraUpgradeChance">An Upgrade moves one random regular essence, and each other one too with this chance.</param>
/// <param name="FreedEndsSequence">Freed stops the corruptions still to come.</param>
public sealed record CorruptionRules(
    CorruptionOdds Odds,
    int GuaranteedCorruptions,
    double ExtraCorruptionChance,
    AddedEssenceOdds AddedEssence,
    double ExtraUpgradeChance,
    bool FreedEndsSequence)
{
    // Estimates, fitted to 214 logged corruptions: Freed, Add and Reroll can't be told apart yet.
    // Upgrade has the same chance with every Corrupted Lattices choice.
    public static readonly CorruptionOdds BaseOdds = new(
    [
        (CorruptionOutcome.Freed, 0.31),
        (CorruptionOutcome.Add, 0.31),
        (CorruptionOutcome.Reroll, 0.31),
        (CorruptionOutcome.Upgrade, 0.07),
    ]);

    public const int BaseGuaranteedCorruptions = 1;

    /// <summary>
    /// When a corruption rolls Upgrade, one random upgradable essence always goes up a tier. This is the chance that each
    /// other upgradable essence goes up in that same roll, every one rolled on its own; at 0, Upgrade always hits exactly
    /// one. It doesn't change how often Upgrade is rolled (Odds) or how many corruptions happen (ExtraCorruptionChance).
    /// An estimate from the same corruptions, somewhere from 0.14 to 0.32.
    /// </summary>
    public const double BaseExtraUpgradeChance = 0.22;

    public static readonly CorruptionRules Base = new(BaseOdds, BaseGuaranteedCorruptions, 0, AddedEssenceOdds.Base,
        BaseExtraUpgradeChance, FreedEndsSequence: true);

    /// <summary>"Freed 31%, ..., 1 corruption(s), 37% chance of one more".</summary>
    public string Text => $"{Odds.Text}, {GuaranteedCorruptions} corruption(s)" +
                          (ExtraCorruptionChance > 0 ? $", {ExtraCorruptionChance * 100:0.#}% chance of one more" : "");
}
