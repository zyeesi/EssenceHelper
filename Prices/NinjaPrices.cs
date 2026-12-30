using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory.Models;

namespace EssenceHelper;

/// <summary>
/// Prices in Exalted Orbs from the NinjaPricer plugin (its "NinjaPrice.GetBaseItemTypeValue" bridge method). Each price
/// is kept for PriceCacheMs. NinjaPricer answers 0 for an item it has no price for; that is null here.
/// </summary>
internal sealed class NinjaPrices(GameController game, Action<string> logError) : IEssencePrices
{
    public const string VaalOrb = "Vaal Orb";
    public const string ExaltedOrb = "Exalted Orb";

    private const long PriceCacheMs = 1000;

    private Func<BaseItemType, double> _getBaseItemTypeValue;
    private long? _methodReadAt;
    private Dictionary<string, BaseItemType> _baseItemTypesByName;
    private Dictionary<int, Essence[]> _essencesByTier;
    private readonly Dictionary<string, (double? Price, long At)> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<int, PricedTypes> _tierCache = new();
    private PricedTypes _corruptedCache;

    private sealed record PricedTypes(List<(Essence, double)> Prices, Essence[] Unpriced, long At);

    /// <summary>NinjaPricer is loaded and answering.</summary>
    public bool Available
    {
        get
        {
            // Fetched again now and then: a reloaded NinjaPricer registers a new method, and the old one keeps old prices.
            var now = Environment.TickCount64;
            if (_getBaseItemTypeValue == null || _methodReadAt is not { } at || now - at >= PriceCacheMs)
            {
                _getBaseItemTypeValue = game.PluginBridge.GetMethod<Func<BaseItemType, double>>("NinjaPrice.GetBaseItemTypeValue");
                _methodReadAt = now;
            }

            if (_getBaseItemTypeValue == null)
                return false;

            _baseItemTypesByName ??= game.Files.BaseItemTypes.Contents.Values
                .Where(b => !string.IsNullOrEmpty(b.BaseName))
                .GroupBy(b => b.BaseName, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            return true;
        }
    }

    /// <summary>NinjaPricer has some prices for essences; it has none while it is still loading them.</summary>
    public bool HasEssencePrices => CorruptedPrices.Count > 0 || TierPrices(Essence.Perfect).Count > 0 || TierPrices(Essence.Greater).Count > 0;

    public void Clear()
    {
        _cache.Clear();
        _tierCache.Clear();
        _corruptedCache = null;
    }

    /// <summary>The item's price; null when it has none.</summary>
    public double? Price(string baseName)
    {
        var now = Environment.TickCount64;
        if (_cache.TryGetValue(baseName, out var cached) && now - cached.At < PriceCacheMs)
            return cached.Price;

        if (!Available || !_baseItemTypesByName.TryGetValue(baseName, out var baseItemType))
            return null;

        double? price;
        try
        {
            price = _getBaseItemTypeValue(baseItemType) is var value and > 0 ? value : null;
        }
        catch (Exception ex)
        {
            logError($"NinjaPrice.GetBaseItemTypeValue failed for '{baseName}': {ex.Message}");
            return null;
        }

        _cache[baseName] = (price, now);
        return price;
    }

    public double? Price(Essence essence) => Price(essence.BaseName);

    public IReadOnlyList<(Essence Essence, double Price)> TierPrices(int tier) => Tier(tier).Prices;

    /// <summary>The regular essences of the tier that have no price.</summary>
    public IReadOnlyList<Essence> UnpricedOfTier(int tier) => Tier(tier).Unpriced;

    public IReadOnlyList<(Essence Essence, double Price)> CorruptedPrices => Corrupted.Prices;

    /// <summary>The corrupted essences that have no price.</summary>
    public IReadOnlyList<Essence> UnpricedCorrupted => Corrupted.Unpriced;

    private PricedTypes Tier(int tier)
    {
        var now = Environment.TickCount64;
        if (!_tierCache.TryGetValue(tier, out var cached) || now - cached.At >= PriceCacheMs)
            _tierCache[tier] = cached = Priced(EssencesByTier().GetValueOrDefault(tier, []), now);
        return cached;
    }

    private PricedTypes Corrupted
    {
        get
        {
            var now = Environment.TickCount64;
            if (_corruptedCache == null || now - _corruptedCache.At >= PriceCacheMs)
                _corruptedCache = Priced(Essence.AllCorrupted, now);
            return _corruptedCache;
        }
    }

    /// <summary>Lowest and highest corrupted essence price, if any has one.</summary>
    public (double Min, double Max)? CorruptedRange
        => CorruptedPrices is { Count: > 0 } prices ? (prices.Min(p => p.Price), prices.Max(p => p.Price)) : null;

    private PricedTypes Priced(IEnumerable<Essence> essences, long now)
    {
        var all = essences.Select(e => (Essence: e, Price: Price(e))).ToList();
        return new PricedTypes(all.Where(x => x.Price != null).Select(x => (x.Essence, x.Price!.Value)).ToList(),
            all.Where(x => x.Price == null).Select(x => x.Essence).ToArray(), now);
    }

    // Every regular essence the game has, by tier: those whose name comes in two or more tiers (an essence type), so
    // one-off items named like an essence are left out.
    private Dictionary<int, Essence[]> EssencesByTier()
    {
        if (_essencesByTier != null || !Available)
            return _essencesByTier ?? new Dictionary<int, Essence[]>();

        var regular = _baseItemTypesByName.Keys
            .Select(name => Essence.TryParse(name, out var e) ? e : null)
            .Where(e => e is { IsRegular: true })
            .ToList();
        var types = regular.GroupBy(e => e.Name).Where(g => g.Count() >= 2).Select(g => g.Key).ToHashSet();
        return _essencesByTier = regular.Where(e => types.Contains(e.Name))
            .Distinct()
            .GroupBy(e => e.Tier)
            .ToDictionary(g => g.Key, g => g.ToArray());
    }
}
