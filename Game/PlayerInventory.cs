using System;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.Shared.Enums;

namespace EssenceHelper;

/// <summary>
/// The player's main inventory, read from the server data, so it doesn't need the inventory panel to be open. Counts are
/// read at most once per tick.
/// </summary>
internal sealed class PlayerInventory(GameController game)
{
    public const string ExaltedOrbPath = "Metadata/Items/Currency/CurrencyAddModToRare";
    public const string VaalOrbPath = "Metadata/Items/Currency/CurrencyCorrupt";

    private int? _exaltedOrbs;
    private int? _vaalOrbs;
    private bool _read;

    /// <summary>A new tick: read the counts again when they are next asked for.</summary>
    public void Refresh() => _read = false;

    /// <summary>Exalted Orbs in the main inventory, over all stacks; null when it can't be read.</summary>
    public int? ExaltedOrbs
    {
        get
        {
            Read();
            return _exaltedOrbs;
        }
    }

    /// <summary>Vaal Orbs in the main inventory, over all stacks; null when it can't be read.</summary>
    public int? VaalOrbs
    {
        get
        {
            Read();
            return _vaalOrbs;
        }
    }

    private void Read()
    {
        if (_read)
            return;

        _read = true;
        _exaltedOrbs = _vaalOrbs = null;
        try
        {
            if (game.IngameState?.ServerData?.PlayerInventories?
                    .FirstOrDefault(i => i?.TypeId == InventoryNameE.MainInventory1)?.Inventory?.Items is not { } items)
                return;

            int exalted = 0, vaal = 0;
            foreach (var item in items)
            {
                // The whole path: the Greater and Perfect Exalted Orbs' paths can start with the same text.
                switch (item?.Path)
                {
                    case ExaltedOrbPath:
                        exalted += item.GetComponent<Stack>()?.Size ?? 1;
                        break;
                    case VaalOrbPath:
                        vaal += item.GetComponent<Stack>()?.Size ?? 1;
                        break;
                }
            }

            (_exaltedOrbs, _vaalOrbs) = (exalted, vaal);
        }
        catch
        {
            // Not readable right now: both stay null.
        }
    }
}
