using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>One passive of the Atlas Masters panel, as the game holds it.</summary>
/// <param name="Id">Its Id in the game's data ("DoryaniKeystone2").</param>
/// <param name="Shown">Belongs to the chosen master; the other masters' passives are in the panel too, hidden.</param>
/// <param name="State">AtlasMasters.Allocated, 0 when not loaded yet, or another value when it isn't allocated.</param>
/// <param name="Stats">The Atlas stats it grants.</param>
internal sealed record AtlasMasterPassive(string Id, bool Shown, int State, IReadOnlyList<(GameStat Stat, int Value)> Stats)
{
    public bool IsActive => Shown && State == AtlasMasters.Allocated;
}

/// <summary>
/// The Atlas Masters passives (Doryani's Science and the other masters'). The game leaves them out of ServerData.AtlasStats
/// and AtlasPassiveSkillIds, so they are read from the panel's elements, which stay in memory while the Atlas is closed.
/// </summary>
internal sealed partial class AtlasMasters(GameController game)
{
    /// <summary>The state of an allocated passive.</summary>
    public const int Allocated = 4;

    // The state of every passive until the Atlas passive tree is first opened after the game starts.
    private const int NotLoaded = 0;

    // A list in a data row is a count and an address. The stats and their values are two lists of the same length.
    private const int ListBytes = 16;
    private static readonly int RowBytes = Math.Max(GameOffsets.AtlasMasterRowStats, GameOffsets.AtlasMasterRowValues) + ListBytes;
    private const int StatReferenceBytes = 16;
    private const int MaxStats = 16;

    // Larger elements hold the Atlas tree itself, not the panel.
    private const int MaxChildren = 32;

    /// <summary>
    /// Reads the chosen master's allocated passives; empty when there are none or no master is chosen, null when the panel
    /// can't be read or isn't loaded yet.
    /// </summary>
    public IReadOnlyList<AtlasMasterPassive> ReadActive()
    {
        if (FindRows() is not { } rows)
            return null;

        var all = ReadAll(rows);
        var shown = all.Where(p => p.Shown).ToList();
        if (shown.Count > 0)
            return shown.All(p => p.State != NotLoaded) ? shown.Where(p => p.IsActive).ToList() : null;

        // None shown: no master is chosen, or the panel isn't filled in yet. It is while it's on screen, and without any
        // allocated passive it makes no difference.
        return all.Count > 0 && all.All(p => p.State != NotLoaded) && (rows.IsVisible || all.All(p => p.State != Allocated)) ? [] : null;
    }

    // Every passive of every master.
    private List<AtlasMasterPassive> ReadAll(Element rows)
    {
        var passives = new List<AtlasMasterPassive>();
        for (var r = 0; r < rows.ChildCount; r++)
        {
            var row = rows.GetChildAtIndex(r);
            for (var i = 0; i < Math.Min(row?.ChildCount ?? 0, MaxChildren); i++)
            {
                if (ReadPassive(row.GetChildAtIndex(i)) is { } passive)
                    passives.Add(passive);
            }
        }

        return passives;
    }

    // The element holding the rows of passives: the one whose first passive has a master's data row. Found by that and not
    // by the panel's title, which depends on the chosen master and the game's language.
    private Element FindRows()
    {
        var tree = game.IngameState?.IngameUi?.AtlasTreePanel;
        for (var p = 0; p < (tree?.ChildCount ?? 0); p++)
        {
            var panel = tree.GetChildAtIndex(p);
            if (panel == null || panel.ChildCount > MaxChildren)
                continue;
            for (var i = 0; i < panel.ChildCount; i++)
            {
                var rows = panel.GetChildAtIndex(i);
                if (rows is { ChildCount: > 0 and <= MaxChildren } && ReadPassive(rows.GetChildAtIndex(0)?.GetChildAtIndex(0)) != null)
                    return rows;
            }
        }

        return null;
    }

    private AtlasMasterPassive ReadPassive(Element element)
    {
        if (element == null || Read(element.Address + GameOffsets.AtlasMasterRow, sizeof(long)) is not { } address ||
            Read(BitConverter.ToInt64(address, 0), RowBytes) is not { } row)
            return null;
        var id = ReadText(BitConverter.ToInt64(row, 0));
        return id != null && MasterPassiveId().IsMatch(id) && Read(element.Address + GameOffsets.AtlasMasterState, sizeof(long)) is { } state
            ? new AtlasMasterPassive(id, element.IsVisibleLocal, BitConverter.ToInt32(state, 0), ReadStats(row))
            : null;
    }

    private List<(GameStat, int)> ReadStats(byte[] row)
    {
        var stats = new List<(GameStat, int)>();
        var (count, statsAddress) = List(GameOffsets.AtlasMasterRowStats);
        var (valueCount, valuesAddress) = List(GameOffsets.AtlasMasterRowValues);
        if (count is <= 0 or > MaxStats || valueCount != count ||
            Read(statsAddress, (int)count * StatReferenceBytes) is not { } references ||
            Read(valuesAddress, (int)count * sizeof(int)) is not { } values)
            return stats;

        for (var i = 0; i < count; i++)
        {
            if (game.Files?.Stats?.GetStatByAddress(BitConverter.ToInt64(references, i * StatReferenceBytes)) is { } stat)
                stats.Add((stat.MatchingStat, BitConverter.ToInt32(values, i * sizeof(int))));
        }

        return stats;

        (long Count, long Address) List(int offset) => (BitConverter.ToInt64(row, offset), BitConverter.ToInt64(row, offset + sizeof(long)));
    }

    private string ReadText(long address)
        => Read(address, 64) is { } bytes
            ? new string(Encoding.Unicode.GetString(bytes).TakeWhile(c => c is > ' ' and <= '~').ToArray())
            : null;

    // Data rows are packed, so unlike other pointers their addresses can have any alignment.
    private byte[] Read(long address, int size)
        => address is > 0x10000 and < 0x7FFF_FFFF_FFFF && MonolithMemory.Read(game.Memory, address, size) is { } bytes && bytes.Length == size
            ? bytes
            : null;

    [GeneratedRegex(@"^[A-Za-z]+Keystone\d+$")]
    private static partial Regex MasterPassiveId();
}
