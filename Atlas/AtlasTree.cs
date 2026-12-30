using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>
/// The player's Atlas passive tree from the server data. The lists can read as empty for a moment, or for a whole area,
/// although passives are allocated; the character's last non-empty reading is kept through that. Empty only counts as no
/// passives when nothing was read before, and it stays empty while the Atlas passive tree is open.
/// </summary>
internal sealed class AtlasTree(GameController game)
{
    // Reads in a row with the Atlas passive tree open that have to be empty.
    private const int EmptyReads = 3;

    private int _emptyReads;

    /// <summary>The name of the character the tree belongs to.</summary>
    public string Character { get; private set; }

    /// <summary>The Atlas stats all allocated passives add up to; null until they are first read.</summary>
    public IReadOnlyDictionary<GameStat, int> Stats { get; private set; }

    /// <summary>The ids of the allocated passives; empty until they are first read.</summary>
    public IReadOnlySet<int> PassiveIds { get; private set; } = new HashSet<int>();

    /// <summary>Reads the tree from the game. What the game doesn't give stays as last read.</summary>
    /// <param name="treeOpen">The Atlas passive tree is on screen.</param>
    public void Read(bool treeOpen)
    {
        // Another character has another tree.
        if (game?.Player?.GetComponent<Player>()?.PlayerName is { Length: > 0 } character && character != Character)
        {
            Character = character;
            Stats = null;
            PassiveIds = new HashSet<int>();
            _emptyReads = 0;
        }

        var server = game?.IngameState?.ServerData;
        if (server?.AtlasStats is { Count: > 0 } stats)
            Stats = stats;
        _emptyReads = treeOpen && server?.AtlasStats is { Count: 0 } ? _emptyReads + 1 : 0;
        if (_emptyReads >= EmptyReads)
            Stats ??= new Dictionary<GameStat, int>();
        if (server?.AtlasPassiveSkillIds is { Count: > 0 } ids)
            PassiveIds = ids.Select(id => (int)id).ToHashSet();
    }
}
