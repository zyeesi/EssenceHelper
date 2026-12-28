using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>What the Atlas passives change about corrupting and exalting essence monoliths in the current area.</summary>
/// <param name="ExtraCorruptionChance">Chance (0 to 1) of one more corruption after the guaranteed ones.</param>
/// <param name="PerfectChanceIncrease">"Increased chance to find Perfect Essences", as a fraction (0.3 = 30%).</param>
/// <param name="TypeChanceIncrease">"Increased chance to find certain Essence types", by essence name ("Ice": 1.5).</param>
/// <param name="ExaltLimit">How many Exalted Orbs one monolith can take.</param>
/// <param name="FromGame">Read from the game's Atlas stats; false when taken from the manual settings.</param>
/// <param name="Biome">The area's biome id (AtlasPassives.BiomeStat).</param>
/// <param name="BiomeName">Its Id in the game's EndgameMapBiomes table ("Desert"), for display and logs only.</param>
/// <param name="MasterPassives">Ids of the allocated Atlas Masters passives, for display; null when they couldn't be read.</param>
public sealed record AtlasSetup(
    LatticeChoice Lattice,
    double ExtraCorruptionChance,
    double PerfectChanceIncrease,
    IReadOnlyDictionary<string, double> TypeChanceIncrease,
    int ExaltLimit,
    bool FromGame,
    int AreaLevel = 0,
    string AreaName = null,
    int? Biome = null,
    string BiomeName = null,
    IReadOnlyList<string> MasterPassives = null)
{
    /// <summary>The base game's rules, changed by these passives.</summary>
    public CorruptionRules Rules { get; } = CorruptionRules.Base with
    {
        Odds = Lattice?.Odds ?? CorruptionRules.BaseOdds,
        GuaranteedCorruptions = Lattice?.GuaranteedCorruptions ?? CorruptionRules.BaseGuaranteedCorruptions,
        ExtraCorruptionChance = ExtraCorruptionChance,
        AddedEssence = AddedEssenceOdds.For(PerfectChanceIncrease, TypeChanceIncrease),
    };

    /// <summary>The Atlas passives should come from the game, but they (or the Atlas Masters ones) couldn't be read.</summary>
    public bool NotFound { get; init; }

    /// <summary>"Desert (6)"; null in an area without a biome.</summary>
    public string BiomeText => Biome is { } biome ? $"{BiomeName ?? "?"} ({biome})" : null;

    /// <summary>"Off", or the choice's summary.</summary>
    public string LatticeText => Lattice?.Summary ?? "Off";

    /// <summary>"Off", "A", "B", "C", "D".</summary>
    public string LatticeLetter => Lattice?.Letter ?? "Off";

    /// <summary>What was read, one (label, value) per line, for the calculation log.</summary>
    public IEnumerable<(string Label, string Value)> Lines
    {
        get
        {
            yield return ("Biome", BiomeText ?? "none");
            yield return ("Corrupted Lattices", LatticeText);
            if (FromGame)
                yield return ("Atlas Masters", MasterPassives == null ? "not read"
                    : MasterPassives.Count == 0 ? "none" : string.Join(", ", MasterPassives));
            yield return ("Extra corruption", Format.Percent(ExtraCorruptionChance));
            yield return ("Added essence Perfect", Format.Percent(Rules.AddedEssence.PerfectChance));
            yield return ("Essence type chance", TypeChanceIncrease.Count == 0 ? "none"
                : string.Join(", ", TypeChanceIncrease.OrderBy(t => t.Key).Select(t => $"{t.Key} +{t.Value * 100:0}%")));
            yield return ("Exalted Orbs per monolith", ExaltLimit.ToString());
        }
    }

    /// <summary>Changes whenever anything that affects a calculation changes.</summary>
    public string Key => $"{Lattice?.Option}|{ExtraCorruptionChance}|{PerfectChanceIncrease}|{ExaltLimit}|" +
                         string.Join(",", TypeChanceIncrease.OrderBy(t => t.Key).Select(t => $"{t.Key}={t.Value}"));
}

/// <summary>One choice of the Corrupted Lattices notable, and how it changes corrupting essences.</summary>
/// <param name="Letter">Short id for logs: A, B, C, D.</param>
/// <param name="Summary">What it does to the advice, for the overlay.</param>
/// <param name="Stat">The Atlas stat the choice grants, and Value its amount (for the manual settings).</param>
/// <param name="Text">The passive's text.</param>
/// <param name="Odds">Its outcome chances, or null for the base game's.</param>
/// <param name="GuaranteedCorruptions">How many times a Vaal Orb corrupts with this choice.</param>
public sealed record LatticeChoice(
    CorruptedLatticeOption Option,
    string Letter,
    string Summary,
    GameStat Stat,
    int Value,
    string Text,
    CorruptionOdds Odds = null,
    int GuaranteedCorruptions = CorruptionRules.BaseGuaranteedCorruptions);

/// <summary>A passive that adds a fixed amount to one Atlas stat.</summary>
/// <param name="Text">What it does, for the settings; {0} is Value.</param>
/// <param name="MinAreaLevel">Only applies in areas of this level or higher.</param>
/// <param name="DesertOnly">Only applies in areas that count as Desert (AtlasPassives.CountsAsDesert).</param>
/// <param name="PassiveId">Its id in ServerData.AtlasPassiveSkillIds, for a passive that isn't the only one granting its stat.</param>
public sealed record AtlasBonus(string Passive, GameStat Stat, int Value, string Text, int MinAreaLevel = 0, bool DesertOnly = false,
    int PassiveId = 0)
{
    public string Description => string.Format(Text, Value);
}

/// <summary>One option of a "choose a type" notable (Essence Dowsing, Crystalline Patterns).</summary>
/// <param name="Types">The essence names it makes more likely ("Ice", "Thawing").</param>
public sealed record EssenceTypeOption(string Name, GameStat Stat, string[] Types);

/// <summary>
/// The 1.0 Conquerors of Wraeclast Atlas passive tree, as far as essences go.
///
/// The game sums every allocated passive into Atlas stats (IngameState.ServerData.AtlasStats), except the Atlas Masters
/// ones, whose stats AtlasMasters reads and AtlasPassivesMenu adds. So the plugin works with stats and never needs to know
/// which nodes grant them. The manual settings are turned into the same stats
/// (ManualStats), so both go through Read. When a patch or a new Atlas tree changes these passives, the tables in this
/// file are the only thing to update: a Corrupted Lattices choice carries its own outcome chances and corruption count.
/// </summary>
public static class AtlasPassives
{
    // --- Corrupted Lattices: Deepened Corruption (level 75+ areas). Each choice grants its own stat. ---

    public const int LatticeMinAreaLevel = 75;

    public static readonly LatticeChoice[] Lattice =
    [
        new(CorruptedLatticeOption.AlwaysChangeEssences, "A", "A: always changes",
            GameStat.MapEssenceCorruptionCannotReleaseMonsters, 1,
            "Corrupting Essences cannot immediately release the Monster and will always change their Essences",
            Odds: CorruptionRules.BaseOdds.Without(CorruptionOutcome.Freed, CorruptionOutcome.Add, CorruptionOutcome.Reroll)),
        new(CorruptedLatticeOption.DuplicateReleasedMonsters, "C", "C: no essence effect",
            GameStat.MapEssenceDuplicateMonsterIfCorruptedChancePct, 25,
            "Monsters Released from Corrupted Essences have 25% chance to be Duplicated"),
        new(CorruptedLatticeOption.CorruptAdditionalTime, "B", "B: corrupts again",
            GameStat.MapEssenceAdditionalDoubleCorrupt, 1,
            "Corrupting Essences Corrupts them an additional time",
            GuaranteedCorruptions: 2),
        new(CorruptedLatticeOption.KillReleasedRares, "D", "D: no essence effect",
            GameStat.MapEssenceImmediateKillCorruptedRare, 1,
            "When Corrupting Essences would release Rare Monsters they are instead immediately killed"),
    ];

    public static LatticeChoice LatticeFor(CorruptedLatticeOption? option)
        => option is { } o ? Lattice.First(l => l.Option == o) : null;

    // --- "% chance when Corrupting Essences to Corrupt them an additional time": one stat, every source adds into it. ---

    public const GameStat ExtraCorruptionStat = GameStat.MapEssencePctChanceDoubleCorrupted;

    public static readonly AtlasBonus IntensifyingEnergies =
        new("Intensifying Energies", ExtraCorruptionStat, 37, "{0}% chance of an extra corruption", PassiveId: 17073);
    public static readonly AtlasBonus DoryanisScience =
        new("Doryani's Science: Archaic Corruption", ExtraCorruptionStat, 13, "{0}% chance of an extra corruption");

    // --- "Increased chance to find Perfect Essences" (the game's stats call Perfect "Greater"). ---

    public static readonly AtlasBonus CrystallineOvergrowth =
        new("Crystalline Overgrowth", GameStat.MapEssenceGreaterEssencePct, 30, "{0}% increased chance of Perfect Essences", MinAreaLevel: 70);

    public static readonly AtlasBonus DesertAdept =
        new("Desert Adept", GameStat.MapDesertEssenceGreaterEssencePct, 30, "{0}% increased chance of Perfect Essences in Desert areas", DesertOnly: true);

    public static readonly AtlasBonus[] PerfectChance = [CrystallineOvergrowth, DesertAdept];

    /// <summary>The map stat holding the area's biome id (IngameState.Data.MapStatsVisible).</summary>
    public const GameStat BiomeStat = GameStat.MapHasBiome;

    /// <summary>The biome ids (values of BiomeStat) the passives depend on.</summary>
    public const int DesertBiome = 6, FaridunCityBiome = 8;

    /// <summary>With its Desert choice; the other choices don't affect essences.</summary>
    public static readonly AtlasBonus HistoryOfTheFaridun =
        new("History of the Faridun: Desert", GameStat.MapCityFaridunAlsoCountAsDesert, 1, "Faridun Cities also count as Desert areas");

    // --- "150% increased chance to find certain Essence types". ---

    public const int TypeChancePercent = 150;

    public static readonly EssenceTypeOption[] EssenceDowsing =
    [
        new("Body", GameStat.MapEssenceLifeChancePct, ["the Body"]),
        new("Mind", GameStat.MapEssenceManaChancePct, ["the Mind"]),
        new("Enhancement", GameStat.MapEssenceArmourEvasionEnergyShieldChancePct, ["Enhancement"]),
        new("Abrasion", GameStat.MapEssencePhysicalChancePct, ["Abrasion"]),
        new("Flames, Insulation", GameStat.MapEssenceFireChancePct, ["Flames", "Insulation"]),
        new("Ice, Thawing", GameStat.MapEssenceColdChancePct, ["Ice", "Thawing"]),
        new("Electricity, Grounding", GameStat.MapEssenceLightningChancePct, ["Electricity", "Grounding"]),
        new("Ruin", GameStat.MapEssenceChaosChancePct, ["Ruin"]),
    ];

    public const int EssenceDowsingMinAreaLevel = 0;

    public static readonly EssenceTypeOption[] CrystallinePatterns =
    [
        new("Battle", GameStat.MapEssenceAttackChancePct, ["Battle"]),
        new("Sorcery", GameStat.MapEssenceCasterChancePct, ["Sorcery"]),
        new("Haste, Alacrity", GameStat.MapEssenceSpeedChancePct, ["Haste", "Alacrity"]),
        new("Infinite", GameStat.MapEssenceAttributeChancePct, ["the Infinite"]),
        new("Seeking", GameStat.MapEssenceCriticalChancePct, ["Seeking"]),
        new("Opulence", GameStat.MapEssenceRarityChancePct, ["Opulence"]),
        new("Command", GameStat.MapEssenceAllyChancePct, ["Command"]),
    ];

    public const int CrystallinePatternsMinAreaLevel = 70;

    // --- Exalted Orbs on essence monoliths. ---

    public const GameStat ExaltLimitStat = GameStat.MapExaltsCanBeAppliedToEssencesLimit;

    public static AtlasSetup Read(IReadOnlyDictionary<GameStat, int> atlasStats, IReadOnlyDictionary<GameStat, int> mapStats,
        int areaLevel, bool fromGame, string areaName = null, string biomeName = null, IReadOnlyList<string> masterPassives = null)
    {
        int Get(GameStat stat) => atlasStats.TryGetValue(stat, out var value) ? value : 0;

        var lattice = areaLevel >= LatticeMinAreaLevel ? Lattice.FirstOrDefault(l => Get(l.Stat) > 0) : null;

        var biome = BiomeOf(mapStats);
        var desert = CountsAsDesert(biome, Get(HistoryOfTheFaridun.Stat) > 0);
        var perfect = PerfectChance
            .Where(p => areaLevel >= p.MinAreaLevel && (!p.DesertOnly || desert))
            .Sum(p => Get(p.Stat));

        var types = new Dictionary<string, double>();
        void AddTypes(EssenceTypeOption[] options, int minAreaLevel)
        {
            if (areaLevel < minAreaLevel)
                return;
            foreach (var option in options)
            {
                if (Get(option.Stat) is var percent and > 0)
                    foreach (var type in option.Types)
                        types[type] = types.GetValueOrDefault(type) + percent / 100.0;
            }
        }

        AddTypes(EssenceDowsing, EssenceDowsingMinAreaLevel);
        AddTypes(CrystallinePatterns, CrystallinePatternsMinAreaLevel);

        return new AtlasSetup(lattice, Math.Clamp(Get(ExtraCorruptionStat) / 100.0, 0, 1), perfect / 100.0, types,
            Math.Max(0, Get(ExaltLimitStat)), fromGame, areaLevel, areaName, biome, biomeName, masterPassives);
    }

    /// <summary>A Desert area, or a Faridun City when the passive makes those count as Desert.</summary>
    public static bool CountsAsDesert(int? biome, bool faridunCountsAsDesert)
        => biome == DesertBiome || biome == FaridunCityBiome && faridunCountsAsDesert;

    public static int? BiomeOf(IReadOnlyDictionary<GameStat, int> mapStats)
        => mapStats != null && mapStats.TryGetValue(BiomeStat, out var biome) ? biome : null;

    /// <summary>The Atlas stats the manual settings stand for.</summary>
    public static Dictionary<GameStat, int> ManualStats(AtlasPassivesSettings s)
    {
        var stats = new Dictionary<GameStat, int>();
        void Add(GameStat stat, int value) => stats[stat] = stats.GetValueOrDefault(stat) + value;
        void AddIf(bool allocated, AtlasBonus bonus)
        {
            if (allocated)
                Add(bonus.Stat, bonus.Value);
        }

        if (LatticeFor(s.LatticeOption) is { } lattice)
            Add(lattice.Stat, lattice.Value);

        AddIf(s.IntensifyingEnergies, IntensifyingEnergies);
        AddIf(s.DoryanisScience, DoryanisScience);
        AddIf(s.CrystallineOvergrowth, CrystallineOvergrowth);
        AddIf(s.DesertAdept, DesertAdept);
        AddIf(s.FaridunCountsAsDesert, HistoryOfTheFaridun);
        if (s.EssenceDowsingChoice >= 0 && s.EssenceDowsingChoice < EssenceDowsing.Length)
            Add(EssenceDowsing[s.EssenceDowsingChoice].Stat, TypeChancePercent);
        if (s.CrystallinePatternsChoice >= 0 && s.CrystallinePatternsChoice < CrystallinePatterns.Length)
            Add(CrystallinePatterns[s.CrystallinePatternsChoice].Stat, TypeChancePercent);
        if (s.ExaltLimit.Value > 0) Add(ExaltLimitStat, s.ExaltLimit.Value);
        return stats;
    }
}
