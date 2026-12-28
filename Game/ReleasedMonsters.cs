using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>
/// The released essence monsters shown at the top of the screen. Monsters come from monoliths seen on screen (Watch) and
/// from the Debug button (FindNearby). Cleared on area change, so a monster released before leaving isn't shown on return.
/// </summary>
internal sealed class ReleasedMonsters(GameController game, Action<string> logMessage)
{
    // Checking a monster reads all of its stats and mods, so not each tick.
    private const int CheckMs = 100;

    private readonly Dictionary<long, uint> _byMonolith = new();
    private readonly HashSet<uint> _found = [];
    private readonly List<EssenceMonster> _released = [];
    private bool _findRequested;
    private long _nextCheck;

    /// <summary>Every watched monster that is out of its monolith, alive and carrying essence mods.</summary>
    public IReadOnlyList<EssenceMonster> Released => _released;

    public void Clear()
    {
        _byMonolith.Clear();
        _found.Clear();
        _released.Clear();
        _nextCheck = 0;
    }

    /// <summary>Watch the monolith's sealed monster.</summary>
    public void Watch(EssenceMonolith monolith, uint monsterId) => _byMonolith[monolith.Id] = monsterId;

    /// <summary>On the next Update, watch every nearby monster with essence mods.</summary>
    public void FindNearby() => _findRequested = true;

    /// <returns>Whether Released was read again; it is every CheckMs.</returns>
    public bool Update(bool watchMonoliths)
    {
        var now = Environment.TickCount64;
        if (now < _nextCheck && !_findRequested)
            return false;
        _nextCheck = now + CheckMs;

        _released.Clear();
        if (_findRequested)
        {
            _findRequested = false;
            var monsters = game?.EntityListWrapper?.ValidEntitiesByType is { } byType &&
                           byType.TryGetValue(EntityType.Monster, out var list) ? list : [];
            foreach (var m in monsters.Where(m => m is { IsAlive: true }).Select(m => new EssenceMonster(m)).Where(m => m.HasEssences))
                _found.Add(m.Id);
            logMessage($"found {_found.Count} monsters with essences");
        }

        var ids = (watchMonoliths ? _byMonolith.Values : Enumerable.Empty<uint>()).Concat(_found).Distinct().ToList();
        foreach (var id in ids)
        {
            try
            {
                var monster = EssenceMonster.Find(id);
                if (monster == null)
                    continue;
                if (!monster.IsAlive)
                {
                    Forget(id);
                    continue;
                }

                if (monster.InsideMonolith != true && monster.HasEssences)
                    _released.Add(monster);
            }
            catch
            {
                // Entity read mid-update: try again next time.
            }
        }

        return true;
    }

    private void Forget(uint id)
    {
        _found.Remove(id);
        foreach (var key in _byMonolith.Where(p => p.Value == id).Select(p => p.Key).ToList())
            _byMonolith.Remove(key);
    }
}
