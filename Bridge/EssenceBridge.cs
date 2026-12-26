using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;

namespace EssenceHelper;

/// <summary>
/// The PluginBridge methods other plugins use to act on the advice. See "For plugin developers" in the README.
/// </summary>
internal sealed class EssenceBridge(EssenceActions actions, PlayerInventory inventory, NinjaPrices prices, EssenceHelperSettings settings,
    Func<int?> latency)
{
    /// <summary>Goes up when a method or the meaning of an action changes.</summary>
    public const int InterfaceVersion = 1;

    public void Register(PluginBridge bridge)
    {
        bridge.SaveMethod("EssenceHelper.InterfaceVersion", () => InterfaceVersion);
        bridge.SaveMethod("EssenceHelper.GetAction", (long id) => actions.Get(id, Environment.TickCount64));
        bridge.SaveMethod("EssenceHelper.OrbClicked", (long id, string action) => actions.OrbClicked(id, action, latency(), Environment.TickCount64));
    }

    /// <param name="fromMemory">The monolith's essences from memory; null if they can't be read.</param>
    /// <param name="labelAgrees">See LabelAgrees.</param>
    /// <param name="unpriced">What the advice has no price for; null when it wasn't asked for.</param>
    /// <param name="logged">The before / after log has what it needs from this reading.</param>
    public void Update(EssenceMonolith monolith, MonolithView view, Essence[] fromMemory, bool labelAgrees,
        IReadOnlyCollection<string> unpriced, bool logged)
    {
        var reading = new MonolithReading(monolith.IsCorrupted, monolith.ExaltedCount,
            fromMemory == null ? null : string.Join("|", fromMemory.AsEnumerable()), labelAgrees);
        var orbs = new OrbCounts(inventory.ExaltedOrbs, inventory.VaalOrbs);
        actions.Update(monolith.Id, reading, orbs, NextStep(view, unpriced, orbs), logged, Environment.TickCount64);
    }

    /// <summary>The label shows the essences from memory, and num_essences, if readable, counts them.</summary>
    public static bool LabelAgrees(EssenceMonolith monolith, MonolithLabel label, Essence[] fromMemory)
    {
        // The label shows its first essences and counts the rest; num_essences counts them all.
        var rest = fromMemory?.ToList();
        return rest != null
               && label.Lines.All(l => rest.Remove(l.Essence))
               && rest.Count == label.HiddenCount
               && (monolith.NumEssences is not { } count || count == fromMemory.Length);
    }

    // The overlay's advice as an action. What it can't advise on, or lacks an orb for, is left to the player, not opened:
    // that would throw away what an orb could have made of it.
    private (string Action, string Reason) NextStep(MonolithView view, IReadOnlyCollection<string> unpriced, OrbCounts orbs)
    {
        if (view.IsCorrupted)
            return (EssenceAction.Open, "Corrupted");
        if (!CorruptionModel.IsSupported(view.AllEssences))
            return (EssenceAction.Open, "Lesser and normal essences aren't worth an orb");
        if (settings.Corruption.WarnAtlasNotRead && view.Atlas.NotFound)
            return (EssenceAction.Leave, "Open Atlas and Master panels");
        if (!prices.Available)
            return (EssenceAction.Leave, "NinjaPricer isn't running");
        if (unpriced is { Count: > 0 })
            return (EssenceAction.Leave, $"No price for {string.Join(", ", unpriced)}");
        if (orbs.Exalted == null || orbs.Vaal == null)
            return (EssenceAction.Wait, "Can't read the inventory");
        if (view.Corruption is not { } decision)
            return (EssenceAction.Wait, "Calculating");
        if (!decision.Go)
            return (EssenceAction.Open, decision.Reason);

        // The whole plan's orbs, not just the next one: Exalted Orbs that only pay off with a Vaal Orb need that too.
        if (view.MissingOrb != null)
            return (EssenceAction.Leave, view.MissingOrb);
        var plan = decision.Result.Plan;
        return (plan.Exalts > 0 ? EssenceAction.Exalt : EssenceAction.Corrupt, plan.Text);
    }
}
