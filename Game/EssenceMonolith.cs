using System;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using Entity = ExileCore2.PoEMemory.MemoryObjects.Entity;

namespace EssenceHelper;

/// <summary>The monolith's StateMachine states, all from one read; null for one that can't be read.</summary>
internal readonly record struct MonolithStates(bool? IsCorrupted, long? ExaltedCount, long? NumEssences)
{
    /// <summary>Exalted Orbs it can still take, given the Atlas limit. An unreadable count leaves none.</summary>
    public int ExaltsLeft(int limit) => Math.Max(0, limit - (int)(ExaltedCount ?? limit));
}

/// <summary>
/// An essence monolith in the world: its StateMachine states, its essence list and its sealed monster, read from the game.
/// Every read returns null (or 0 for the monster id) when the game can't be read right now.
/// </summary>
internal sealed class EssenceMonolith(Entity entity, GameController game)
{
    public const string Path = "Metadata/MiscellaneousObjects/Monolith";

    // StateMachine state names.
    public const string IsCorruptedState = "is_corrupted";
    public const string ExaltedCountState = "exalted_count";
    public const string NumEssencesState = "num_essences";

    public Entity Entity { get; } = entity;

    public long Id => Entity.Id;

    public static bool Is(Entity entity) => entity?.Path?.StartsWith(Path, StringComparison.Ordinal) == true;

    /// <summary>Reads the states from the game, each time it is called.</summary>
    public MonolithStates ReadStates()
    {
        long? corrupted = null, exalted = null, essences = null;
        try
        {
            foreach (var state in Entity.GetComponent<StateMachine>()?.States ?? [])
            {
                switch (state?.Name)
                {
                    case IsCorruptedState:
                        corrupted ??= state.Value;
                        break;
                    case ExaltedCountState:
                        exalted ??= state.Value;
                        break;
                    case NumEssencesState:
                        essences ??= state.Value;
                        break;
                }
            }
        }
        catch
        {
            // What was read before it failed still counts.
        }

        return new MonolithStates(corrupted is { } v ? v != 0 : null, exalted, essences);
    }

    public Monolith Component
    {
        get
        {
            try
            {
                return Entity.GetComponent<Monolith>();
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>The essences' base names from memory, in label order, hidden ones included.</summary>
    public string[] EssenceNames
    {
        get
        {
            try
            {
                var items = game.Files.BaseItemTypes?.ContentsAddr;
                if (Component is not { } monolith || items == null)
                    return null;

                var list = MonolithMemory.ReadEssences(game.Memory, items, monolith.Address);
                return list is { Count: > 0 } && list.All(i => !string.IsNullOrEmpty(i.BaseName))
                    ? list.Select(i => i.BaseName).ToArray()
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>The essences from memory; null if they can't be read or one isn't an essence.</summary>
    public Essence[] Essences => EssenceNames is { } names ? Essence.ParseAll(names) : null;

    /// <summary>Entity id of the sealed monster; it stays the same once the monster is released.</summary>
    public uint SealedMonsterId => Component is { } c ? MonolithMemory.ReadSealedMonsterId(game.Memory, c.Address) : 0;

    public EssenceMonster SealedMonster => EssenceMonster.Find(SealedMonsterId);

    /// <summary>
    /// The monster is out: the monolith has nothing left to price or advise on. Once the monster isn't loaded any more, the
    /// monolith itself has to tell; null when it doesn't either.
    /// </summary>
    public bool? IsReleased => SealedMonster?.InsideMonolith is { } inside ? !inside
        : Component is { } c ? MonolithMemory.ReadReleased(game.Memory, c.Address) : null;
}
