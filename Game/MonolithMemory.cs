using System;
using System.Collections.Generic;
using ExileCore2.PoEMemory.Models;
using ExileCore2.Shared.Interfaces;

namespace EssenceHelper;

/// <summary>Reads what HUD leaves out of the Monolith component, at the places in GameOffsets.</summary>
internal static class MonolithMemory
{
    // The uint32 before the monster id.
    private const uint SealedState = 0x101;
    private const uint ReleasedState = 0x104;

    /// <summary>The monolith's essences from memory, hidden ones included; null if the list can't be read.</summary>
    public static List<BaseItemType> ReadEssences(IMemory memory, IReadOnlyDictionary<long, BaseItemType> items, long component)
    {
        if (!IsPointer(component) || Read(memory, component + GameOffsets.MonolithEssences, 16) is not { Length: 16 } vector)
            return null;

        var begin = BitConverter.ToInt64(vector, 0);
        var end = BitConverter.ToInt64(vector, 8);
        if (begin <= 0x10000 || end < begin || end - begin > 32 * 16 || (end - begin) % 16 != 0)
            return null;

        var result = new List<BaseItemType>();
        if (end == begin)
            return result;

        var entries = Read(memory, begin, (int)(end - begin));
        if (entries == null)
            return null;

        for (var i = 0; i < entries.Length; i += 16)
        {
            var row = BitConverter.ToInt64(entries, i);
            if (row <= 0x10000 || Read(memory, row, 8) is not { } bit)
                return null;
            if (!items.TryGetValue(BitConverter.ToInt64(bit, 0), out var item))
                return null;
            result.Add(item);
        }

        return result;
    }

    public static uint ReadSealedMonsterId(IMemory memory, long component)
        => IsPointer(component) && Read(memory, component + GameOffsets.MonolithMonsterId, 8) is { } bytes ? BitConverter.ToUInt32(bytes, 0) : 0;

    /// <summary>Whether the monolith's monster was released, by the monolith itself; null when it doesn't say.</summary>
    public static bool? ReadReleased(IMemory memory, long component)
        => IsPointer(component) && Read(memory, component + GameOffsets.MonolithMonsterId - sizeof(uint), 8) is { } bytes
            ? BitConverter.ToUInt32(bytes, 0) switch { SealedState => false, ReleasedState => true, _ => null }
            : null;

    private static bool IsPointer(long value) => value > 0x10000 && value < 0x7FFF_FFFF_FFFF && (value & 7) == 0;

    internal static byte[] Read(IMemory memory, long address, int size)
    {
        try
        {
            var bytes = memory.ReadBytes(address, size);
            return bytes is { Length: >= 8 } ? bytes : null;
        }
        catch
        {
            return null;
        }
    }
}
