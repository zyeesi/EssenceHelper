using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;

namespace EssenceHelper;

/// <summary>
/// The PluginBridge methods other plugins use to act on the advice. See "For plugin developers" in the README.
/// </summary>
internal sealed class EssenceBridge(EssenceActions actions, PlayerInventory inventory, NinjaPrices prices, EssenceHelperSettings settings,
    Func<int?> latency, OverlayBlock priceBlock, OverlayBlock hiddenBlock)
{
    /// <summary>Goes up when a method or the meaning of an action changes.</summary>
    public const int InterfaceVersion = 2;

    public void Register(PluginBridge bridge)
    {
        bridge.SaveMethod("EssenceHelper.InterfaceVersion", () => InterfaceVersion);
        bridge.SaveMethod("EssenceHelper.GetAction", (long id) =>
        {
            var advice = actions.Get(id, Environment.TickCount64);
            return (advice.Action, advice.Reason, advice.ExpectedProfit);
        });
        bridge.SaveMethod("EssenceHelper.GetExpectedProfit", (long id) => actions.Get(id, Environment.TickCount64).ExpectedProfit);
        bridge.SaveMethod("EssenceHelper.GetEssences", (long id) => actions.EssenceNames(id, Environment.TickCount64));
        bridge.SaveMethod("EssenceHelper.OrbClicked", (long id, string action, int? clickTimeoutMs, int? giveUpMs, int? maxFailedClicks) =>
            actions.OrbClicked(id, action, latency(), Environment.TickCount64, clickTimeoutMs, giveUpMs, maxFailedClicks));
        bridge.SaveMethod("EssenceHelper.BlockPrices", (string plugin, int? holdMs) =>
            priceBlock.Request(plugin, holdMs, Environment.TickCount64));
        bridge.SaveMethod("EssenceHelper.BlockHiddenEssences", (string plugin, int? holdMs) =>
            hiddenBlock.Request(plugin, holdMs, Environment.TickCount64));
    }

    /// <param name="states">The states the view was made from.</param>
    /// <param name="fromMemory">The monolith's essences from memory; null if they can't be read.</param>
    /// <param name="unpriced">What the advice has no price for; null when it wasn't asked for.</param>
    /// <returns>This reading of the monolith can be trusted; see EssenceActions.Update.</returns>
    public bool Update(EssenceMonolith monolith, MonolithView view, MonolithStates states, Essence[] fromMemory,
        IReadOnlyCollection<string> unpriced)
    {
        var reading = new MonolithReading(states.IsCorrupted, states.ExaltedCount,
            fromMemory == null ? null : string.Join("|", fromMemory.AsEnumerable()), LabelAgrees(states, view.Label, fromMemory));
        var orbs = new OrbCounts(inventory.ExaltedOrbs, inventory.VaalOrbs);
        return actions.Update(monolith.Id, reading, orbs, view.UnreadHidden == 0 ? view.AllEssences : null,
            NextStep(view, unpriced, orbs), Environment.TickCount64);
    }

    /// <summary>The label shows the essences from memory, and num_essences, if readable, counts them.</summary>
    private static bool LabelAgrees(MonolithStates states, MonolithLabel label, Essence[] fromMemory)
    {
        // The label shows its first essences and counts the rest; num_essences counts them all.
        var rest = fromMemory?.ToList();
        return rest != null
               && label.Lines.All(l => rest.Remove(l.Essence))
               && rest.Count == label.HiddenCount
               && (states.NumEssences is not { } count || count == fromMemory.Length);
    }

    // The overlay's advice as an action. What it can't advise on, or lacks an orb for, is left to the player, not opened:
    // that would throw away what an orb could have made of it. The expected profit is the one the overlay shows: with SKIP,
    // that of the Vaal Orb it advises against.
    private EssenceAdvice NextStep(MonolithView view, IReadOnlyCollection<string> unpriced, OrbCounts orbs)
    {
        if (view.IsCorrupted)
            return new(EssenceAction.Open, "Corrupted");
        if (!CorruptionModel.IsSupported(view.AllEssences))
            return new(EssenceAction.Open, CorruptionAdvice.NotWorthAnOrb);
        if (settings.Corruption.WarnAtlasNotRead && view.Atlas.NotFound)
            return new(EssenceAction.Leave, CorruptionAdvice.AtlasNotFound);
        if (!prices.Available)
            return new(EssenceAction.Leave, CorruptionAdvice.NoNinjaPricer);
        if (!prices.HasEssencePrices)
            return new(EssenceAction.Leave, CorruptionAdvice.NoPricesYet);
        if (unpriced is { Count: > 0 })
            return new(EssenceAction.Leave, $"No price for {string.Join(", ", unpriced)}");
        if (orbs.Exalted == null || orbs.Vaal == null)
            return new(EssenceAction.Wait, "Can't read the inventory");
        if (view.Corruption is not { } decision)
            return new(EssenceAction.Wait, CorruptionAdvice.Calculating);
        if (view.Recalculating)
            return new(EssenceAction.Wait, CorruptionAdvice.Recalculating);

        var profit = decision.Result.ExpectedProfit;
        if (!decision.Go)
            return new(EssenceAction.Open, decision.Reason, profit);
        if (view.MissingOrb != null)
            return new(EssenceAction.Leave, view.MissingOrb, profit);
        return new(decision.Result.Step == CorruptionStep.Exalt ? EssenceAction.Exalt : EssenceAction.Corrupt, decision.Headline, profit);
    }
}
