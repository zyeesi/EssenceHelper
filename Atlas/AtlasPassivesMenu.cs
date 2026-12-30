using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.Shared.Enums;
using ExileCore2.Shared.Nodes;

namespace EssenceHelper;

/// <summary>
/// The current area's Atlas setup, and the 1.0 Conquerors of Wraeclast settings panel: what applies in the
/// area, and the passives to set by hand when they aren't read from the game.
/// </summary>
internal sealed class AtlasPassivesMenu
{
    // How often Current is made again from the last passives read, the settings and the area, and how often the passives are
    // read while the Atlas passive tree is open.
    private const int RefreshMs = 500;

    // While the passives were never read: tried again each refresh for this long after an area change, then this often.
    private const int QuickRetryMs = 10_000;
    private const int SlowRetryMs = 5000;

    // The ids of the endgame's maps start with this ("MapGrimhaven"); those of the campaign's areas don't ("G1_1").
    private const string MapIdPrefix = "Map";

    private readonly GameController _game;
    private readonly CorruptionSettings _settings;
    private readonly AtlasTree _tree;
    private readonly AtlasMasters _masters;

    // What the game gave Current, for the panel; the stats include the Atlas Masters ones.
    private IReadOnlyDictionary<GameStat, int> _gameStats = new Dictionary<GameStat, int>();
    private IReadOnlyList<AtlasMasterPassive> _gameMasters;
    private long _nextRefresh;
    private bool _readPending = true;
    private long _requestedAt = Environment.TickCount64;
    private long _nextRetry;
    private bool _panelOpen;

    public AtlasPassivesMenu(GameController game, CorruptionSettings settings)
    {
        _game = game;
        _settings = settings;
        _tree = new AtlasTree(game);
        _masters = new AtlasMasters(game);
        settings.AtlasPassives.Panel.DrawDelegate = DrawPanel;
    }

    /// <summary>The setup the calculations use.</summary>
    public AtlasSetup Current { get; private set; } = AtlasPassives.Read(new Dictionary<GameStat, int>(), null, 0, false);

    /// <summary>Reads the passives from the game on the next Update: call this on area change.</summary>
    public void RequestRead()
    {
        _readPending = true;
        _nextRefresh = _nextRetry = 0;
        _requestedAt = Environment.TickCount64;
    }

    /// <summary>
    /// The setup. The passives are only read after an area change (until there is something), while the Atlas passive tree is
    /// open, and once more when it closes.
    /// </summary>
    public AtlasSetup Update()
    {
        // HUD waits a moment after an area change for the game's data to be ready (its Area Refresh Delay setting).
        if (_game == null || _game.IsLoading || _game.IsWaitingForDelayedAreaChange)
            return Current;

        var panelOpen = _game.IngameState?.IngameUi?.AtlasTreePanel is { IsVisible: true };
        if (panelOpen != _panelOpen)
            RequestRead();
        _panelOpen = panelOpen;

        var now = Environment.TickCount64;
        if (now < _nextRefresh)
            return Current;
        _nextRefresh = now + RefreshMs;

        if (panelOpen || _readPending && now >= _nextRetry)
        {
            ReadPassives(panelOpen);
            _readPending = _tree.Stats == null;
            _nextRetry = now - _requestedAt < QuickRetryMs ? 0 : now + SlowRetryMs;
        }

        Refresh();
        return Current;
    }

    // What the game doesn't give stays as last read, unless this is another character.
    private void ReadPassives(bool treeOpen)
    {
        var character = _tree.Character;
        _tree.Read(treeOpen);
        if (_tree.Character != character)
            _gameMasters = null;
        _gameMasters = _masters.ReadActive() ?? _gameMasters;
    }

    /// <summary>
    /// From the game's Atlas stats and Atlas Masters passives when Read Atlas passives from game is on and they can be
    /// read, otherwise from the manual settings; Doryani's Science alone is manual while only the Atlas Masters aren't read. Area level and Desert gating apply to both.
    /// </summary>
    private void Refresh()
    {
        var passives = _settings.AtlasPassives;
        var mapStats = _game?.IngameState?.Data?.MapStatsVisible;
        var areaLevel = _game?.Area?.CurrentArea?.RealLevel ?? 0;
        var areaName = _game?.Area?.CurrentArea?.Name;
        var biomeName = BiomeName(AtlasPassives.BiomeOf(mapStats));
        if (_settings.ReadAtlasFromGame && _tree.Stats is { } stats)
        {
            _gameStats = Sum(stats, _gameMasters?.SelectMany(p => p.Stats) ?? ManualMasterStats(passives));
            Current = AtlasPassives.Read(_gameStats, mapStats, areaLevel, true, areaName, biomeName,
                _gameMasters?.Select(p => p.Id).ToList()) with
            {
                NotFound = _gameMasters == null && InMap,
            };
        }
        else
        {
            Current = AtlasPassives.Read(AtlasPassives.ManualStats(passives), mapStats, areaLevel, false, areaName, biomeName) with
            {
                NotFound = _settings.ReadAtlasFromGame && InMap,
            };
        }
    }

    // The Atlas stats plus what the Atlas Masters passives grant.
    private static IReadOnlyDictionary<GameStat, int> Sum(IReadOnlyDictionary<GameStat, int> atlasStats, IEnumerable<(GameStat Stat, int Value)> masterStats)
    {
        var sum = new Dictionary<GameStat, int>(atlasStats);
        foreach (var (stat, value) in masterStats)
            sum[stat] = sum.GetValueOrDefault(stat) + value;
        return sum;
    }

    // The backup until the Atlas Masters passives are read: the one that matters here, as set by hand.
    private static IEnumerable<(GameStat Stat, int Value)> ManualMasterStats(AtlasPassivesSettings passives)
        => passives.DoryanisScience ? [(AtlasPassives.DoryanisScience.Stat, AtlasPassives.DoryanisScience.Value)] : [];

    // Biome ids count from 1, in the order of the game's EndgameMapBiomes table.
    private string BiomeName(int? biome)
        => biome is { } id && _game?.Files?.EndgameMapBiomes?.EntriesList is { } rows && id >= 1 && id <= rows.Count
           && rows[id - 1]?.Id is { Length: > 0 } name
            ? name
            : null;

    // An endgame map, or an area whose id can't be read. Elsewhere the Atlas passives don't matter.
    private bool InMap => _game?.Area?.CurrentArea?.Area?.Id is not { Length: > 0 } id || id.StartsWith(MapIdPrefix, StringComparison.Ordinal);

    // Towns and hideouts: area level, biome and the Atlas stats there say nothing about a map.
    private bool InPeacefulArea => _game?.Area?.CurrentArea is null or { IsHideout: true } or { IsTown: true } or { IsPeaceful: true };

    // The passives, read from the game or set by hand, then what they add up to in this area.
    private void DrawPanel()
    {
        if (InPeacefulArea && _settings.ReadAtlasFromGame)
        {
            Dim("Enter a map to see the Atlas passives read from the game.");
            return;
        }

        if (Current.FromGame)
        {
            DrawFromGame();
        }
        else
        {
            if (_settings.ReadAtlasFromGame)
                Dim("The game's Atlas stats can't be read right now, so these are used:");
            DrawManual(_settings.AtlasPassives);
        }

        ImGui.SeparatorText("Total in this area");
        if (InPeacefulArea)
        {
            Dim("Shown once you are in a map: it depends on the map's level and biome.");
            return;
        }

        DrawTable("total", () =>
        {
            var rules = Current.Rules;
            TextRow("Biome", Current.BiomeText ?? "none");
            TextRow("Corruptions per Vaal Orb", rules.GuaranteedCorruptions +
                (rules.ExtraCorruptionChance > 0 ? $", {Format.Percent(rules.ExtraCorruptionChance)} chance of one more" : ""));
            TextRow("Added essence is Perfect", Format.Percent(rules.AddedEssence.PerfectChance));
        });
    }

    private const string CorruptingHeader = "Corrupting and exalting";
    private const string PerfectHeader = "Perfect Essences";
    private static readonly string TypesHeader = $"Essence types ({AtlasPassives.TypeChancePercent}% increased chance)";

    // The same rows as DrawManual, showing what the game has allocated.
    private void DrawFromGame()
    {
        int Get(GameStat stat) => _gameStats.GetValueOrDefault(stat);

        // With the amount the game gives, when it's allocated.
        void StatRow(AtlasBonus bonus)
        {
            var value = Get(bonus.Stat);
            ReadOnlyRow(value > 0 ? bonus with { Value = value } : bonus, value > 0);
        }

        string TypesOf(EssenceTypeOption[] options)
            => string.Join(", ", options.Where(o => Get(o.Stat) > 0).Select(o => o.Name)) is { Length: > 0 } names ? names : null;

        ImGui.SeparatorText(CorruptingHeader);
        DrawTable("corrupting", () =>
        {
            TextRow("Corrupted Lattices", TextOf(AtlasPassives.Lattice.FirstOrDefault(l => Get(l.Stat) > 0)), AtlasPassives.LatticeMinAreaLevel);
            DrawExtraCorruption(Get(AtlasPassives.ExtraCorruptionStat));
            TextRow("Exalted Orbs per monolith", Get(AtlasPassives.ExaltLimitStat).ToString());
        });

        ImGui.SeparatorText(PerfectHeader);
        DrawTable("perfect", () =>
        {
            StatRow(AtlasPassives.CrystallineOvergrowth);
            StatRow(AtlasPassives.DesertAdept);
            StatRow(AtlasPassives.HistoryOfTheFaridun);
        });

        ImGui.SeparatorText(TypesHeader);
        DrawTable("types", () =>
        {
            TextRow("Essence Dowsing", TypesOf(AtlasPassives.EssenceDowsing) ?? NotAllocated, AtlasPassives.EssenceDowsingMinAreaLevel);
            TextRow("Crystalline Patterns", TypesOf(AtlasPassives.CrystallinePatterns) ?? NotAllocated, AtlasPassives.CrystallinePatternsMinAreaLevel);
        });
    }

    // Several passives add into the extra corruption stat. What the two known ones don't explain gets its own row, so the
    // rows always add up to the total.
    private void DrawExtraCorruption(int total)
    {
        var energies = AtlasPassives.IntensifyingEnergies;
        var hasEnergies = _tree.PassiveIds.Contains(energies.PassiveId);
        ReadOnlyRow(energies, hasEnergies);

        var science = AtlasPassives.DoryanisScience;
        var granted = (_gameMasters?.SelectMany(p => p.Stats) ?? ManualMasterStats(_settings.AtlasPassives))
            .Where(s => s.Stat == science.Stat).Sum(s => s.Value);
        if (_gameMasters == null)
        {
            // Clickable: until it is read, this setting is what counts.
            var manual = _settings.AtlasPassives.DoryanisScience;
            manual.Value = BonusRow(science, manual.Value, "Not read, set by hand: open the Atlas and the Masters panel once");
        }
        else
            ReadOnlyRow(granted > 0 ? science with { Value = granted } : science, granted > 0);

        var other = total - granted - (hasEnergies ? energies.Value : 0);
        if (other > 0)
            ReadOnlyRow(energies with { Passive = "Other passives", Value = other }, true);
    }

    private static void DrawManual(AtlasPassivesSettings s)
    {
        ImGui.SeparatorText(CorruptingHeader);
        DrawTable("corrupting", () =>
        {
            NextRow("Corrupted Lattices", AtlasPassives.LatticeMinAreaLevel);
            s.LatticeOption = LatticeCombo(s.LatticeOption);
            Checkbox(s.IntensifyingEnergies, AtlasPassives.IntensifyingEnergies);
            Checkbox(s.DoryanisScience, AtlasPassives.DoryanisScience);
            NextRow("Exalted Orbs per monolith");
            var exalts = s.ExaltLimit.Value;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.SliderInt("##exalts", ref exalts, 0, AtlasPassivesSettings.MaxExaltLimit))
                s.ExaltLimit.Value = Math.Clamp(exalts, 0, AtlasPassivesSettings.MaxExaltLimit);
        });

        ImGui.SeparatorText(PerfectHeader);
        DrawTable("perfect", () =>
        {
            Checkbox(s.CrystallineOvergrowth, AtlasPassives.CrystallineOvergrowth);
            Checkbox(s.DesertAdept, AtlasPassives.DesertAdept);
            Checkbox(s.FaridunCountsAsDesert, AtlasPassives.HistoryOfTheFaridun);
        });

        ImGui.SeparatorText(TypesHeader);
        DrawTable("types", () =>
        {
            NextRow("Essence Dowsing", AtlasPassives.EssenceDowsingMinAreaLevel);
            s.EssenceDowsingChoice = TypeCombo("##dowsing", AtlasPassives.EssenceDowsing, s.EssenceDowsingChoice);
            NextRow("Crystalline Patterns", AtlasPassives.CrystallinePatternsMinAreaLevel);
            s.CrystallinePatternsChoice = TypeCombo("##patterns", AtlasPassives.CrystallinePatterns, s.CrystallinePatternsChoice);
        });
    }

    private const string NotAllocated = "Not allocated";

    // Two columns, the same width in every table so they line up: the passive, then its choice or effect.
    private static void DrawTable(string id, Action rows)
    {
        if (!ImGui.BeginTable(id, 2, ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("passive", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 24);
        ImGui.TableSetupColumn("effect", ImGuiTableColumnFlags.WidthStretch);
        rows();
        ImGui.EndTable();
    }

    // Starts a row with a label, and moves to its second column.
    private static void NextRow(string label, int minAreaLevel = 0)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (minAreaLevel > 0)
        {
            ImGui.SameLine();
            Dim($"level {minAreaLevel}+");
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
    }

    // A label and a text, dimmed when it says nothing is allocated.
    private static void TextRow(string label, string text, int minAreaLevel = 0)
    {
        NextRow(label, minAreaLevel);
        if (text == NotAllocated)
            Dim(text);
        else
            ImGui.TextUnformatted(text);
    }

    private static void Checkbox(ToggleNode node, AtlasBonus bonus) => node.Value = BonusRow(bonus, node.Value);

    // The same row, at full brightness but not clickable.
    private static void ReadOnlyRow(AtlasBonus bonus, bool allocated, string text = null)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1f);
        ImGui.BeginDisabled();
        BonusRow(bonus, allocated, text);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
    }

    // A passive's checkbox and what it does, dimmed while it's off. Returns whether it's ticked now.
    private static bool BonusRow(AtlasBonus bonus, bool allocated, string text = null)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.Checkbox(bonus.Passive, ref allocated);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        text ??= bonus.Description + (bonus.MinAreaLevel > 0 ? $" (level {bonus.MinAreaLevel}+)" : "");
        if (allocated)
            ImGui.TextUnformatted(text);
        else
            Dim(text);
        return allocated;
    }

    private static string TextOf(LatticeChoice choice) => choice == null ? NotAllocated : $"{choice.Letter}: {choice.Text}";

    private static CorruptedLatticeOption? LatticeCombo(CorruptedLatticeOption? current)
    {
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##lattice", TextOf(AtlasPassives.LatticeFor(current))))
            return current;
        if (ImGui.Selectable(NotAllocated, current == null))
            current = null;
        foreach (var choice in AtlasPassives.Lattice.OrderBy(l => l.Letter, StringComparer.Ordinal))
        {
            if (ImGui.Selectable(TextOf(choice), current == choice.Option))
                current = choice.Option;
        }

        ImGui.EndCombo();
        return current;
    }

    // The index of the chosen option; -1 when not allocated.
    private static int TypeCombo(string id, EssenceTypeOption[] options, int current)
    {
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo(id, current >= 0 && current < options.Length ? options[current].Name : NotAllocated))
            return current;
        if (ImGui.Selectable(NotAllocated, current < 0))
            current = -1;
        for (var i = 0; i < options.Length; i++)
        {
            if (ImGui.Selectable(options[i].Name, current == i))
                current = i;
        }

        ImGui.EndCombo();
        return current;
    }

    // TextUnformatted, because the texts hold "%".
    private static void Dim(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }
}
