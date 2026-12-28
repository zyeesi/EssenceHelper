using System.Collections.Generic;
using System.Text.RegularExpressions;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.Shared.Enums;
using Entity = ExileCore2.PoEMemory.MemoryObjects.Entity;

namespace EssenceHelper;

/// <summary>
/// The monster sealed in an essence monolith, before and after it is released. It is the same entity both times: while
/// sealed MonsterInsideMonolith is 1 and it has no essence mods; once out the stat is 0 and it carries one essence mod
/// per essence.
/// </summary>
internal sealed class EssenceMonster(Entity entity)
{
    // A released monster's essences are explicit mods in this group, whose display name is the essence without its tier:
    // MonsterGreaterEssenceModDefences1 "Essence of Enhancement", MonsterCorruptedEssenceHorror "Essence of Horror". The
    // tier, if any, comes from the mod's RawName.
    private const string EssenceModGroup = "EssenceDaemon";
    private static readonly Regex EssenceModTier = new(@"^Monster(Lesser|Greater|Perfect)Essence", RegexOptions.Compiled);

    public Entity Entity { get; } = entity;

    public uint Id => Entity.Id;

    public string Name => string.IsNullOrEmpty(Entity.RenderName) ? "Essence monster" : Entity.RenderName;

    public bool IsAlive => Entity.IsAlive;

    /// <summary>The loaded monster with this entity id, or null.</summary>
    public static EssenceMonster Find(uint id)
        => id != 0 && EntityListWrapper.GetEntityById(id) is { } e ? new EssenceMonster(e) : null;

    public static EssenceMonster From(Entity entity) => entity?.Type == EntityType.Monster ? new EssenceMonster(entity) : null;

    /// <summary>The MonsterInsideMonolith stat: true while sealed, false once released, null without the stat.</summary>
    public bool? InsideMonolith
    {
        get
        {
            try
            {
                return Entity.Stats is { } stats && stats.TryGetValue(GameStat.MonsterInsideMonolith, out var value)
                    ? value != 0
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>The essences' base names from its essence mods; null if the mods can't be read.</summary>
    public string[] EssenceNames
    {
        get
        {
            try
            {
                var mods = Entity.GetComponent<ObjectMagicProperties>()?.ExplicitModData;
                if (mods == null)
                    return null;

                var result = new List<string>();
                foreach (var mod in mods)
                {
                    if (mod?.Group != EssenceModGroup)
                        continue;
                    if (string.IsNullOrEmpty(mod.DisplayName))
                        return null;

                    var tier = EssenceModTier.Match(mod.RawName ?? "");
                    result.Add(tier.Success ? $"{tier.Groups[1].Value} {mod.DisplayName}" : mod.DisplayName);
                }

                return result.ToArray();
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>The essences it carries; null if they can't be read or one isn't an essence.</summary>
    public Essence[] Essences => EssenceNames is { } names ? Essence.ParseAll(names) : null;

    public bool HasEssences => EssenceNames is { Length: > 0 };
}
