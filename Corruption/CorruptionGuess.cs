using System;
using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

/// <summary>
/// Best guess at which outcomes a corruption rolled, from the essences before and after, in list order.
///
/// Searches the shortest sequences of visible outcomes that turn the before list into the after list. Freed leaves the
/// essences as they are, so it never appears in a guess; a guess is the fewest outcomes that explain the change,
/// a lower bound on what really rolled.
///
/// What each outcome does to the list:
///   Add:     appends one Greater or Perfect essence, any type, at the end.
///   Reroll:  every essence, in place, becomes any essence of its tier (possibly itself). Corrupted and special
///            essences count as Perfect.
///   Upgrade: one or more regular essences, in place, move up a tier: Greater X -> Perfect X, Perfect X -> any
///            corrupted essence.
///
/// Kinds reported: "Add" (added as Greater), "Special add" (an added essence that is Perfect: added as Perfect, or
/// added as Greater and upgraded later; the shortest explanation can't always tell), "Reroll", "Upgrade" (one essence)
/// or "Upgrade x2", "Upgrade x3" (one Upgrade that moved several).
///
/// Examples:
///   Greater Flames, Greater Ice -> Greater Flames, Greater Ice, Greater Ruin                   Add
///   Greater Flames, Greater Ice -> Greater Flames, Greater Ice, Perfect Ruin                   Special add
///   Greater Flames, Greater Ice -> Greater Flames, Greater Ice, Delirium                       Special add | Upgrade
///   Perfect Thawing, Greater Thawing, Greater Abrasion -> Hysteria, Greater Thawing, Perfect Abrasion   Upgrade x2
///
/// Of the shortest explanations, those with the fewest Rerolls are kept, since a Reroll fits almost anything when
/// essences happen to keep their type. A list that matches in no order up to MaxOutcomes is searched again ignoring
/// order (Ordered false), with single-essence Upgrades only.
/// </summary>
public static class CorruptionGuess
{
    public const int MaxOutcomes = 4;

    public const string Add = "Add";
    public const string SpecialAdd = "Special add";
    public const string Reroll = "Reroll";
    public const string Upgrade = "Upgrade";

    /// <param name="Kind">"Add", "Special add", "Reroll", "Upgrade", "Upgrade x2", ...</param>
    /// <param name="Text">What it did: "Add Perfect", "Upgrade Perfect Thawing + Greater Abrasion".</param>
    public sealed record Step(string Kind, string Text);

    public sealed record Explanation(IReadOnlyList<Step> Steps)
    {
        public IReadOnlyList<string> Kinds => Steps.Select(s => s.Kind).ToList();

        public string Text => string.Join(" > ", Steps.Select(s => s.Text));
    }

    /// <param name="Outcomes">Visible outcomes in the shortest explanations; -1 when none up to MaxOutcomes fits.</param>
    /// <param name="Ordered">Found with the list order kept; false when only an unordered match fits.</param>
    public sealed record Guess(int Outcomes, IReadOnlyList<Explanation> Explanations, bool Ordered = true)
    {
        public bool IsNone => Outcomes < 0;

        /// <summary>The different outcome mixes that fit (e.g. "Add + Upgrade"); more than one means ambiguous.</summary>
        public IReadOnlyList<IReadOnlyList<string>> KindSets => Explanations
            .Select(e => (IReadOnlyList<string>)e.Kinds.OrderBy(k => k, StringComparer.Ordinal).ToList())
            .DistinctBy(k => string.Join("|", k))
            .ToList();

        /// <summary>
        /// "Add | Upgrade": in the order they happened when every explanation agrees on it, otherwise in alphabetical
        /// order. Mixes that both fit are joined with " OR ". "None" when nothing fits, "No visible change" for the same essences.
        /// </summary>
        public string Summary
        {
            get
            {
                if (IsNone)
                    return "None";
                if (Outcomes == 0)
                    return "No visible change";

                var orders = Explanations.Select(e => string.Join(" | ", e.Kinds)).Distinct().ToList();
                return orders.Count == 1 ? orders[0] : string.Join(" OR ", KindSets.Select(k => string.Join(" | ", k)));
            }
        }

        /// <summary>The first explanation's steps, e.g. "Add Perfect > Upgrade (the added Perfect)".</summary>
        public string Steps => IsNone ? "" : (Ordered ? "" : "(unordered) ") + Explanations[0].Text;

        /// <summary>Every explanation's steps, joined with " OR ".</summary>
        public string AllSteps => string.Join(" OR ", Explanations.Select(e => e.Text));
    }

    public static Guess Find(IReadOnlyList<Essence> before, IReadOnlyList<Essence> after)
        => Search(before, after, ordered: true) ?? Search(before, after, ordered: false) ?? new Guess(-1, []);

    private static Guess Search(IReadOnlyList<Essence> before, IReadOnlyList<Essence> after, bool ordered)
    {
        var search = new Searcher(after, ordered);
        var start = before.Select(Slot.Of).ToArray();
        for (var depth = 0; depth <= MaxOutcomes; depth++)
        {
            var found = search.Run(start, depth);
            if (found.Count == 0)
                continue;

            var fewest = found.Min(e => e.Kinds.Count(k => k == Reroll));
            return new Guess(depth, found.Where(e => e.Kinds.Count(k => k == Reroll) == fewest).ToList(), ordered);
        }

        return null;
    }

    private enum Kind { Exact, AnyOfTier, AnyCorrupted }

    // Exact: this essence. AnyOfTier: any regular essence of Tier. AnyCorrupted: any corrupted essence.
    private readonly record struct Slot(Kind Kind, Essence Essence, int Tier, bool Added)
    {
        private const int CorruptedRank = Essence.HighestTier + 1;

        public static Slot Of(Essence essence) => new(Kind.Exact, essence, essence.Tier, false);

        public bool CanUpgrade => Kind == Kind.AnyOfTier || Kind == Kind.Exact && Essence.IsRegular;

        /// <summary>Tier, with corrupted essences one above Perfect. Only an Upgrade raises it; a Reroll lowers it only
        /// from corrupted to Perfect.</summary>
        public int Rank => Kind == Kind.AnyCorrupted || Kind == Kind.Exact && Essence.Kind == EssenceKind.Corrupted ? CorruptedRank : Tier;

        public static int RankOf(Essence e) => e.Kind == EssenceKind.Corrupted ? CorruptedRank : e.Tier;

        // Any essence of its tier; corrupted and special essences count as Perfect.
        public Slot Rerolled() => this with { Kind = Kind.AnyOfTier, Essence = null };

        public Slot Upgraded()
        {
            if (Tier >= Essence.HighestTier)
                return this with { Kind = Kind.AnyCorrupted, Essence = null };
            if (Kind == Kind.AnyOfTier)
                return this with { Tier = Tier + 1 };
            return Of(Essence.WithTier(Tier + 1)) with { Added = Added };
        }

        public string Name => Kind switch
        {
            _ when Added => $"(the added {(Kind == Kind.AnyOfTier ? Essence.TierNameOf(Tier) : "essence")})",
            Kind.Exact => Essence.ShortName,
            Kind.AnyCorrupted => "(a corrupted)",
            _ => $"(a rerolled {Essence.TierNameOf(Tier)})",
        };

        public bool Fits(Essence essence) => Kind switch
        {
            Kind.Exact => Essence == essence,
            Kind.AnyCorrupted => essence.Kind == EssenceKind.Corrupted,
            _ => essence.IsRegular && essence.Tier == Tier,
        };
    }

    private sealed class Searcher(IReadOnlyList<Essence> after, bool ordered)
    {
        private readonly int[] _targetRanks = after.Select(Slot.RankOf).ToArray();

        // States that can't become the after list with that many outcomes left.
        private readonly HashSet<string> _dead = new(StringComparer.Ordinal);
        private List<Explanation> _found;
        private HashSet<string> _seen;

        public List<Explanation> Run(Slot[] start, int depth)
        {
            _found = [];
            _seen = [];
            Visit(start, depth, []);
            return _found;
        }

        // Returns whether any explanation goes through this state.
        private bool Visit(Slot[] state, int left, List<Step> steps)
        {
            if (state.Length > after.Count || after.Count - state.Length > left || ordered && FewestOutcomes(state) > left)
                return false;

            if (left == 0)
            {
                if (!Matches(state))
                    return false;
                var explanation = new Explanation(steps.ToList());
                if (_seen.Add(explanation.Text))
                    _found.Add(explanation);
                return true;
            }

            var key = Key(state, left);
            if (_dead.Contains(key))
                return false;

            var any = false;
            if (state.Length < after.Count)
            {
                foreach (var tier in AddedEssenceOdds.Tiers)
                {
                    var kind = tier == Essence.Greater ? Add : SpecialAdd;
                    any |= Try([.. state, new Slot(Kind.AnyOfTier, null, tier, true)], left, steps, new Step(kind, $"Add {Essence.TierNameOf(tier)}"));
                }
            }

            if (state.Any(s => s.Kind != Kind.AnyOfTier))
                any |= Try(state.Select(s => s.Rerolled()).ToArray(), left, steps, new Step(Reroll, Reroll));

            foreach (var targets in UpgradeTargets(state))
            {
                var next = (Slot[])state.Clone();
                foreach (var i in targets)
                    next[i] = state[i].Upgraded();
                var kind = targets.Count == 1 ? Upgrade : $"{Upgrade} x{targets.Count}";
                any |= Try(next, left, steps, new Step(kind, $"{Upgrade} {string.Join(" + ", targets.Select(i => state[i].Name))}"));
            }

            if (!any)
                _dead.Add(key);
            return any;
        }

        private bool Try(Slot[] next, int left, List<Step> steps, Step step)
        {
            steps.Add(step);
            var found = Visit(next, left - 1, steps);
            steps.RemoveAt(steps.Count - 1);
            return found;
        }

        // Without order, the same essences in another order are the same state.
        private string Key(Slot[] state, int left)
        {
            var slots = state.Select(s => s.Kind == Kind.Exact ? s.Essence.BaseName : $"{s.Kind}{s.Tier}");
            return $"{left}|{string.Join("|", ordered ? slots : slots.Order(StringComparer.Ordinal))}";
        }

        // Ordered: every non-empty set of upgradable essences whose upgrade can still match. Unordered: one at a time.
        private IEnumerable<List<int>> UpgradeTargets(Slot[] state)
        {
            var candidates = Enumerable.Range(0, state.Length)
                .Where(i => state[i].CanUpgrade && (!ordered || CanReach(state[i].Upgraded(), i)))
                .ToList();
            if (!ordered)
                return candidates.Select(i => new List<int> { i });

            return Enumerable.Range(1, (1 << candidates.Count) - 1)
                .Select(mask => candidates.Where((_, bit) => (mask & (1 << bit)) != 0).ToList());
        }

        // A slot can still become the essence: ranks only go up, except corrupted back to Perfect by a Reroll. No outcome
        // gives a special essence.
        private bool CanReach(Slot slot, int index)
        {
            var target = after[index];
            if (target.Kind == EssenceKind.Special)
                return slot.Fits(target);
            return slot.Rank <= _targetRanks[index] || slot.Rank == Essence.HighestTier + 1 && _targetRanks[index] == Essence.HighestTier;
        }

        // At least this many more outcomes are needed to get the after list, in order; int.MaxValue when it's impossible.
        // Each missing essence is an Add of its own, one Upgrade moves an essence one rank, and one Reroll is enough for all.
        private int FewestOutcomes(Slot[] state)
        {
            var upgrades = 0;
            var reroll = 0;
            for (var i = 0; i < after.Count; i++)
            {
                var target = after[i];
                if (i >= state.Length)
                {
                    if (target.Kind == EssenceKind.Special || _targetRanks[i] < Essence.Greater)
                        return int.MaxValue;
                    if (target.Kind == EssenceKind.Corrupted)
                        upgrades = Math.Max(upgrades, 1);
                    continue;
                }

                var slot = state[i];
                if (slot.Fits(target))
                    continue;
                if (!CanReach(slot, i))
                    return int.MaxValue;

                // Known, and not just a lower tier of the target or on its way to a corrupted essence; or already corrupted.
                var rank = Math.Min(slot.Rank, Essence.HighestTier);
                if (!slot.CanUpgrade || slot.Kind == Kind.Exact && target.IsRegular && slot.Essence.Name != target.Name)
                    reroll = 1;
                upgrades = Math.Max(upgrades, _targetRanks[i] - rank);
            }

            return after.Count - state.Length + upgrades + reroll;
        }

        private bool Matches(Slot[] state)
        {
            if (state.Length != after.Count)
                return false;
            if (ordered)
                return state.Select((s, i) => s.Fits(after[i])).All(x => x);

            var used = new bool[after.Count];

            bool Assign(int i)
            {
                if (i == state.Length)
                    return true;
                for (var j = 0; j < after.Count; j++)
                {
                    if (used[j] || !state[i].Fits(after[j]))
                        continue;
                    used[j] = true;
                    if (Assign(i + 1))
                        return true;
                    used[j] = false;
                }

                return false;
            }

            return Assign(0);
        }
    }
}
