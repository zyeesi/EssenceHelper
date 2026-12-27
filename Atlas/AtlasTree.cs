using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>
/// The player's Atlas passive tree from the server data. The lists can read as empty for a moment, or for a whole area,
/// although passives are allocated; the character's last non-empty reading is kept through that.
/// </summary>
internal sealed class AtlasTree(GameController game)
{
    private string _character;

    /// <summary>The Atlas stats all allocated passives add up to; null until they are first read.</summary>
    public IReadOnlyDictionary<GameStat, int> Stats { get; private set; }

    /// <summary>The ids of the allocated passives; empty until they are first read.</summary>
    public IReadOnlySet<int> PassiveIds { get; private set; } = new HashSet<int>();

    public void Update()
    {
        // Another character has another tree.
        if (game?.Player?.GetComponent<Player>()?.PlayerName is { Length: > 0 } character && character != _character)
        {
            _character = character;
            Stats = null;
            PassiveIds = new HashSet<int>();
        }

        var server = game?.IngameState?.ServerData;
        if (server?.AtlasStats is { Count: > 0 } stats)
            Stats = stats;
        if (server?.AtlasPassiveSkillIds is { Count: > 0 } ids)
            PassiveIds = ids.Select(id => (int)id).ToHashSet();
    }
}
