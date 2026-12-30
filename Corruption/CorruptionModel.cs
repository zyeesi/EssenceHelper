using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EssenceHelper;

/// <summary>One orb used on the monolith. It is read and evaluated again after each.</summary>
public enum CorruptionStep
{
    /// <summary>Use a Vaal Orb.</summary>
    Corrupt,

    /// <summary>Use an Exalted Orb.</summary>
    Exalt,
}

/// <summary>Prices of the currency a step spends.</summary>
public readonly record struct CorruptionCosts(double VaalOrb, double ExaltedOrb)
{
    public double Of(CorruptionStep step) => step == CorruptionStep.Exalt ? ExaltedOrb : VaalOrb;
}

public sealed record CorruptionResult(
    CorruptionStep Step,
    double CurrentValue,
    double ExpectedValue,
    double Cost,
    double UpgradeChance,
    double WinChance,
    double AverageWin,
    double AverageLoss,
    double ExpectedUpgrades,
    double UpgradeRollChance,
    double ExpectedUpgradeRolls)
{
    public double ExpectedProfit => ExpectedValue - CurrentValue - Cost;

    public double LossChance => 1 - WinChance;
}

/// <summary>Per-path breakdown of one evaluation, filled only when passed to Evaluate (for the debug log).</summary>
public sealed class CorruptionTrace
{
    public sealed class Group
    {
        public string Formula;
        public double Chance, ValueSum, WinChance, ProfitSum;
        public double Value => ValueSum / Chance;
        public double Profit => ProfitSum / Chance;
    }

    public static readonly double[] BucketEdges = [-50, -10, -1, 0, 1, 10, 50, 100, 500];

    public string CurrentFormula;
    public IReadOnlyList<EssencePool> Pools;
    public int Leaves, Combinations;
    public double TotalChance, WinProfitSum, LossProfitSum;
    public readonly Dictionary<string, Group> Paths = new();
    public readonly Dictionary<string, Group> FinalStates = new();
    public readonly (double Chance, double ProfitSum)[] Buckets = new (double, double)[BucketEdges.Length + 1];

    internal void Add(Dictionary<string, Group> groups, string key, Func<string> formula, double chance, double value,
        double winChance, double profitSum)
    {
        if (!groups.TryGetValue(key, out var group))
            groups[key] = group = new Group { Formula = formula?.Invoke() };
        group.Chance += chance;
        group.ValueSum += chance * value;
        group.WinChance += winChance;
        group.ProfitSum += profitSum;
    }

    internal void AddProfit(double profit, double chance)
    {
        var i = 0;
        while (i < BucketEdges.Length && profit > BucketEdges[i])
            i++;
        Buckets[i] = (Buckets[i].Chance + chance, Buckets[i].ProfitSum + chance * profit);
    }
}

/// <summary>
/// Exact expected value of one step on an essence monolith: an Exalted Orb or a Vaal Orb. Every input that
/// can change (outcome chances, number of corruptions, added essence odds, prices, costs) is passed in; see
/// CorruptionRules for what each one means.
///
/// An Exalted Orb, and the Add outcome, give one more essence of tier t with chance P(t) (AddedEssenceOdds.TierChances).
///   P(Perfect) = p, P(Greater) = 1 - p.
///   Its type is picked with weight w = 1 + increased chance of that type, among the types of its tier.
///
/// A Vaal Orb corrupts the monolith g times (rules.GuaranteedCorruptions), then with chance q once more
/// (rules.ExtraCorruptionChance). Each corruption rolls one outcome with the chances in rules.Odds, and works on what the
/// one before left. When Freed ends the sequence (rules.FreedEndsSequence), it stops the corruptions after it.
///
/// Outcomes:
///   Freed:   the essences stay as they are.
///   Add:     one more essence, as above.
///   Reroll:  every essence becomes a random type of its tier, picked with the same weights w. Corrupted and special
///            essences count as Perfect.
///   Upgrade: one random regular essence moves up a tier, and each other regular one too with chance e
///            (rules.ExtraUpgradeChance); a Perfect one becomes a random corrupted essence. With n regular essences,
///            a set S of them moves with chance |S|/n x e^(|S|-1) x (1-e)^(n-|S|).
///
/// Each step spreads the chance over the states it can leave; identical states (the same essences in any order) merge.
/// An essence of unknown type is a pick from a pool (EssencePool): the real prices of its tier's types, or of the
/// corrupted essences, each with its chance. So:
///   Expected value = sum over final states of chance x (known prices + sum of pool averages); exact.
///   Chance to profit, average win, average loss: counted over every combination of picked prices.
///   Profit = final value - current value - cost of the orb.
///
/// Exalting first (ProfitOfExaltingFirst) = expected profit of the Exalted Orb + what the monolith it leaves is worth going
/// on with: the best of stopping (0), corrupting and exalting again. That is worked out per tier of the added essence, its
/// type still a pick from the pool, and weighted with P(t).
///
/// Example: Perfect A (2 ex) + Perfect B (3 ex), g = 1, q = 0, odds Freed 0.31, Add 0.31, Reroll 0.31, Upgrade 0.07,
/// p = 0.2, e = 0.22, no type weights, Vaal Orb 4 ex, corrupt only.
///   Perfect pool [1, 2, 3, 14] (average 5), Greater pool [0.5, 1, 1.5, 3] (average 1.5),
///   corrupted pool [8, 10, 85, 277] (average 95). An added essence is worth 0.8 x 1.5 + 0.2 x 5 = 2.2.
///   Current value 2 + 3 = 5; break-even is 5 + 4 = 9.
///     Freed          0.31    5                       profit -4
///     Add            0.31    5 + added = 7.2         profit -3.5 .. -1 (Greater), -3, -2, -1, +10 (Perfect)
///     Reroll         0.31    2 random Perfect = 10   profit +1 on average; 16 pairs, the 7 holding a 14 win
///     Upgrade A      0.0273  3 + corrupted = 98      (0.07 x 1/2 x 0.78) profit +2, +4, +79, +271
///     Upgrade B      0.0273  2 + corrupted = 97      profit +1, +3, +78, +270
///     Upgrade A + B  0.0154  2 corrupted = 190       (0.07 x 2/2 x 0.22) every pair wins
///   Expected value  = 0.31 x 5 + 0.31 x 7.2 + 0.31 x 10 + 0.0273 x (98 + 97) + 0.0154 x 190 = 15.1315;
///   expected profit 15.1315 - 5 - 4 = +6.1315
///   Chance to profit = 0.31 x 0.2 x 1/4 + 0.31 x 7/16 + 0.07 = 22.11%; average win = 8.956 / 22.11% = +40.50
///   Chance to lose  = 77.89%; average loss = -2.825 / 77.89% = -3.63
///   Check: 22.11% x 40.50 + 77.89% x -3.63 = +6.1315 = expected profit.
///
/// Price totals within about 0.5% of each other share a bin (each bin keeps its exact average, so the expected value stays
/// exact), keeping the combinations to a few thousand.
///
/// Chance of an upgrade = sum of the chances of the final states an Upgrade moved an essence in; expected upgrades =
/// sum over Upgrade rolls of chance x essences moved.
/// </summary>
public static class CorruptionModel
{
    /// <summary>Regular essences below this tier are not modelled; corrupted and special ones always are.</summary>
    public const int LowestModelledTier = Essence.Greater;

    public static bool IsSupported(IReadOnlyList<Essence> essences)
        => essences.All(e => !e.IsRegular || e.Tier >= LowestModelledTier);

    /// <summary>
    /// Whether an essence can become a random corrupted one: that takes a Perfect essence and an Upgrade. Without a Perfect
    /// one, an Exalted Orb or an earlier corruption has to make it first.
    /// </summary>
    /// <param name="exalts">How many Exalted Orbs can be used.</param>
    public static bool CanMakeCorrupted(IReadOnlyList<Essence> essences, CorruptionRules rules, int exalts)
        => exalts > 0 || rules.GuaranteedCorruptions + (rules.ExtraCorruptionChance > 0 ? 1 : 0) > 1
           || essences.Any(e => e is { IsRegular: true, Tier: Essence.Perfect });

    public static CorruptionResult Evaluate(IReadOnlyList<Essence> essences, CorruptionRules rules, IEssencePrices prices,
        CorruptionCosts costs, CorruptionStep step, CorruptionTrace trace = null)
        => new Walk(rules, prices, costs, step, trace).Run(essences);

    /// <summary>
    /// Expected profit of using an Exalted Orb now and then doing what pays best on average: stop, corrupt, or exalt again.
    /// Compare it with the expected profit of corrupting now.
    /// </summary>
    /// <param name="exaltProfit">Expected profit of one Exalted Orb by itself.</param>
    /// <param name="exalts">How many Exalted Orbs can be used, this one included.</param>
    public static double ProfitOfExaltingFirst(IReadOnlyList<Essence> essences, CorruptionRules rules, IEssencePrices prices,
        CorruptionCosts costs, double exaltProfit, int exalts)
    {
        // The added essences' order doesn't matter, only how many there are of each tier.
        var known = new Dictionary<string, double>();
        return Exalt([]);

        double Exalt(int[] added)
            => exaltProfit + rules.AddedEssence.TierChances.Sum(t => t.Chance * Best([.. added.Append(t.Tier).Order()]));

        double Best(int[] added)
        {
            var key = string.Join(",", added);
            if (known.TryGetValue(key, out var best))
                return best;

            var corrupt = new Walk(rules, prices, costs, CorruptionStep.Corrupt, null, averageOnly: true).Run(essences, added);
            best = Math.Max(0, corrupt.ExpectedProfit);
            if (added.Length < exalts)
                best = Math.Max(best, Exalt(added));
            return known[key] = best;
        }
    }

    /// <summary>One essence of the monolith during a walk: a known essence, or one of unknown type from a pool.</summary>
    /// <param name="Id">The same for the same essence or pool, and for nothing else in the walk.</param>
    private readonly record struct Slot(Essence Known, EssencePool Pool, char Id)
    {
        public int Tier => Known?.Tier ?? Pool.Tier;

        public bool CanUpgrade => Known?.IsRegular ?? Pool.Source != PoolSource.Corrupted;

        public string Name => Known?.ShortName ?? Pool.Name;
    }

    /// <summary>A slot's state's value: the known prices, plus how many unknown essences come from each pool.</summary>
    private readonly record struct Value(double Known, PoolCounts Unknown);

    // Spreads the chance over the states each step can leave, merging identical states (the same essences, in any order),
    // and sums up the final ones. With a trace, states also keep apart by their path: the outcomes on the way, by kind
    // ("Add Perfect > Upgrade x2"). With averageOnly, the chance to profit and the average win and loss are left out (0).
    private sealed class Walk(CorruptionRules rules, IEssencePrices prices, CorruptionCosts costs, CorruptionStep step,
        CorruptionTrace trace, bool averageOnly = false)
    {
        /// <param name="Upgraded">An Upgrade moved an essence on the way.</param>
        /// <param name="Rolled">Upgrade was rolled on the way.</param>
        /// <param name="Path">The outcomes on the way, when tracing.</param>
        private sealed record State(Slot[] Slots, bool Upgraded, bool Rolled, string Path);

        private sealed class States(bool byPath)
        {
            private readonly Dictionary<string, (State State, double P)> _states = new(StringComparer.Ordinal);

            public IEnumerable<(State State, double P)> All => _states.Values;

            public void Add(State state, double p) => Add(state.Slots, state.Upgraded, state.Rolled, state.Path, p);

            // A walk gets here up to millions of times, mostly with a state it already has, so only a new one allocates.
            public void Add(ReadOnlySpan<Slot> slots, bool upgraded, bool rolled, string path, double p)
            {
                if (p <= 0)
                    return;

                // The ids in order, then the flags, which are below every id and so mark where the ids end, then the path.
                var length = slots.Length + 1 + (byPath ? path.Length : 0);
                var key = length <= 256 ? stackalloc char[length] : new char[length];
                for (var i = 0; i < slots.Length; i++)
                    key[i] = slots[i].Id;
                key[..slots.Length].Sort();
                key[slots.Length] = (char)((upgraded ? 1 : 0) + (rolled ? 2 : 0));
                if (byPath)
                    path.CopyTo(key[(slots.Length + 1)..]);

                ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_states.GetAlternateLookup<ReadOnlySpan<char>>(), key, out var exists);
                if (exists)
                    entry.P += p;
                else
                    entry = (new State(slots.ToArray(), upgraded, rolled, path), p);
            }
        }

        // Slot ids: above the flags of a state's key, pools first.
        private const int FirstPoolId = 4, FirstEssenceId = 32;

        private readonly EssencePools _pools = new(prices, rules.AddedEssence);
        private readonly Dictionary<PoolCounts, List<(double Sum, double P)>> _distributions = new();
        private readonly Dictionary<double, (double P, double PSum)> _bins = new();
        private readonly Dictionary<string, char> _essenceIds = new(StringComparer.Ordinal);
        private readonly Dictionary<char, Slot> _upgraded = new();
        private readonly double _cost = costs.Of(step);
        private readonly bool _tracing = trace != null;
        private double _current;
        private double _ev, _upgradeChance, _winChance, _winProfit, _lossProfit, _expectedUpgrades, _rollChance, _expectedRolls;

        private States NewStates() => new(_tracing);

        private Slot Known(Essence essence)
        {
            var name = essence.BaseName;
            if (!_essenceIds.TryGetValue(name, out var id))
                _essenceIds[name] = id = (char)(FirstEssenceId + _essenceIds.Count);
            return new Slot(essence, null, id);
        }

        private static Slot Unknown(EssencePool pool) => new(null, pool, (char)(FirstPoolId + pool.Index));

        /// <param name="added">Tiers of essences of unknown type the monolith holds too.</param>
        public CorruptionResult Run(IReadOnlyList<Essence> essences, IReadOnlyList<int> added = null)
        {
            var start = essences.Select(Known)
                .Concat((added ?? []).Select(tier => Unknown(_pools.Random(tier))))
                .ToArray();
            _current = Mean(ValueOf(start));
            if (_tracing)
                trace.CurrentFormula = Formula(start);

            var states = NewStates();
            states.Add(new State(start, false, false, _tracing ? "" : null), 1);

            States final;
            if (step == CorruptionStep.Exalt)
            {
                final = Exalt(states);
            }
            else
            {
                final = NewStates();
                for (var i = 0; i < rules.GuaranteedCorruptions; i++)
                    states = Corrupt(states, final, "", 1);

                var q = rules.ExtraCorruptionChance;
                foreach (var (state, p) in states.All)
                    final.Add(q > 0 ? state with { Path = Step(state.Path, "", "no extra") } : state, p * (1 - q));
                if (q > 0)
                {
                    foreach (var (state, p) in Corrupt(states, final, "extra ", q).All)
                        final.Add(state, p);
                }
            }

            foreach (var (state, p) in final.All)
                Leaf(state, p);

            if (_tracing)
            {
                trace.Pools = _pools.All;
                trace.WinProfitSum = _winProfit;
                trace.LossProfitSum = _lossProfit;
            }

            var lossChance = 1 - _winChance;
            return new CorruptionResult(step, _current, _ev, _cost,
                _upgradeChance, _winChance, _winChance > 1e-12 ? _winProfit / _winChance : 0,
                lossChance > 1e-12 ? _lossProfit / lossChance : 0, _expectedUpgrades, _rollChance, _expectedRolls);
        }

        // One more essence of each tier an added essence can have.
        private States Exalt(States from)
        {
            var next = NewStates();
            foreach (var (state, p) in from.All)
            foreach (var (tier, chance) in rules.AddedEssence.TierChances)
                next.Add(Added(state, tier, Step(state.Path, "", "Exalt")), p * chance);
            return next;
        }

        private State Added(State state, int tier, string label)
            => state with { Slots = [.. state.Slots, Unknown(_pools.Random(tier))], Path = label == null ? null : $"{label} {Essence.TierNameOf(tier)}" };

        // One corruption of every state (chance scaled by scale). States the outcome ends go to ended; the rest are returned.
        private States Corrupt(States from, States ended, string prefix, double scale)
        {
            var next = NewStates();
            foreach (var (state, p) in from.All)
            foreach (var (outcome, chance) in rules.Odds.Outcomes)
            {
                var po = p * scale * chance;
                var label = Step(state.Path, prefix, outcome.ToString());
                switch (outcome)
                {
                    case CorruptionOutcome.Freed:
                        (rules.FreedEndsSequence ? ended : next).Add(state with { Path = label }, po);
                        break;
                    case CorruptionOutcome.Add:
                        foreach (var (tier, tierChance) in rules.AddedEssence.TierChances)
                            next.Add(Added(state, tier, label), po * tierChance);
                        break;
                    case CorruptionOutcome.Reroll:
                        next.Add(state with { Slots = state.Slots.Select(Reroll).ToArray(), Path = label }, po);
                        break;
                    case CorruptionOutcome.Upgrade:
                        Upgrade(state, po, prefix, next);
                        break;
                }
            }

            return next;
        }

        // One random upgradable essence moves up, and each other one with chance e. A set S of the n upgradable essences
        // is the one that moves with chance |S|/n x e^(|S|-1) x (1-e)^(n-|S|) (any of its |S| members can be the first).
        private void Upgrade(State state, double p, string prefix, States next)
        {
            var s = state.Slots;
            var targets = Enumerable.Range(0, s.Length).Where(i => s[i].CanUpgrade).ToArray();
            var n = targets.Length;
            _expectedRolls += p;
            if (n == 0)
            {
                next.Add(state with { Rolled = true, Path = Step(state.Path, prefix, "Upgrade (nothing to upgrade)") }, p);
                return;
            }

            var e = rules.ExtraUpgradeChance;
            var ns = new Slot[s.Length];
            for (var mask = 1; mask < 1 << n; mask++)
            {
                var k = BitOperations.PopCount((uint)mask);
                var pk = p * k / n * Math.Pow(e, k - 1) * Math.Pow(1 - e, n - k);
                if (pk <= 0)
                    continue;

                s.CopyTo(ns, 0);
                var moved = 0;
                for (var bit = 0; bit < n; bit++)
                {
                    if ((mask & (1 << bit)) == 0)
                        continue;
                    var i = targets[bit];
                    ns[i] = Upgraded(s[i]);
                    if (ns[i].Id != s[i].Id)
                        moved++;
                }

                _expectedUpgrades += pk * moved;
                next.Add(ns, state.Upgraded || moved > 0, true,
                    _tracing ? Step(state.Path, prefix, k == 1 ? "Upgrade" : $"Upgrade x{k}") : null, pk);
            }
        }

        private Slot Reroll(Slot slot) => Unknown(_pools.Random(slot.Tier));

        // Up a tier; a Perfect one becomes a random corrupted essence. A known essence whose next tier has no price stays.
        private Slot Upgraded(Slot slot)
        {
            if (!_upgraded.TryGetValue(slot.Id, out var upgraded))
                _upgraded[slot.Id] = upgraded = Upgrade(slot);
            return upgraded;
        }

        private Slot Upgrade(Slot slot)
        {
            if (slot.Tier >= Essence.HighestTier)
                return Unknown(_pools.Corrupted);
            if (slot.Known is { } known)
                return prices.Price(known.WithTier(known.Tier + 1)) != null ? Known(known.WithTier(known.Tier + 1)) : slot;
            return Unknown(_pools.Get(slot.Pool.Source, slot.Tier + 1));
        }

        private void Leaf(State state, double p)
        {
            var s = state.Slots;
            var path = state.Path;
            var value = ValueOf(s);
            var mean = Mean(value);
            _ev += p * mean;
            if (averageOnly)
                return;

            double leafWin = 0, leafProfit = 0;
            var distribution = Distribution(value.Unknown);
            foreach (var (sum, pSum) in distribution)
            {
                var profit = value.Known + sum - _current - _cost;
                var pc = p * pSum;
                if (profit > 0)
                {
                    _winChance += pc;
                    _winProfit += pc * profit;
                    leafWin += pc;
                }
                else
                {
                    _lossProfit += pc * profit;
                }

                leafProfit += pc * profit;
                trace?.AddProfit(profit, pc);
            }

            if (state.Upgraded) _upgradeChance += p;
            if (state.Rolled) _rollChance += p;

            if (_tracing)
            {
                trace.Leaves++;
                trace.Combinations += distribution.Count;
                trace.TotalChance += p;
                trace.Add(trace.Paths, path.Length > 0 ? path : "(nothing)", null, p, mean, leafWin, leafProfit);
                var formula = Formula(s);
                trace.Add(trace.FinalStates, formula, () => formula, p, mean, leafWin, leafProfit);
            }
        }

        private Value ValueOf(Slot[] s)
        {
            double known = 0;
            var unknown = new PoolCounts(0);
            foreach (var slot in s)
            {
                if (slot.Known != null)
                    known += prices.Price(slot.Known) ?? 0;
                else
                    unknown = unknown.With(slot.Pool);
            }

            return new Value(known, unknown);
        }

        private double Mean(Value value)
        {
            var total = value.Known;
            foreach (var pool in _pools.All)
                total += value.Unknown[pool.Index] * pool.Mean;
            return total;
        }

        // Every total the unknown essences can add up to, with its chance.
        private List<(double Sum, double P)> Distribution(PoolCounts counts)
        {
            if (_distributions.TryGetValue(counts, out var cached))
                return cached;

            List<(double Sum, double P)> result;
            if (counts.IsEmpty)
            {
                result = [(0, 1)];
            }
            else
            {
                var first = counts.First();
                var pool = _pools.All[first];
                var rest = Distribution(counts.Without(first));
                _bins.Clear();
                foreach (var (sum, p) in rest)
                {
                    foreach (var (_, price, chance) in pool.Picks)
                    {
                        var total = sum + price;
                        ref var bin = ref CollectionsMarshal.GetValueRefOrAddDefault(_bins, BinKey(total), out _);
                        bin = (bin.P + p * chance, bin.PSum + p * chance * total);
                    }
                }

                result = new List<(double Sum, double P)>(_bins.Count);
                foreach (var bin in _bins.Values)
                    result.Add((bin.P > 0 ? bin.PSum / bin.P : 0, bin.P));
            }

            _distributions[counts] = result;
            return result;
        }

        // "Perfect Ruin 2.1 + 2 x random Perfect @ 5 + 1 x added Greater @ 1.9 = 14.9"
        private string Formula(Slot[] s)
        {
            static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

            var known = s.Where(x => x.Known != null)
                .Select(x => (x.Name, Price: prices.Price(x.Known) ?? 0))
                .OrderBy(x => x.Name, StringComparer.Ordinal)
                .ToList();
            var parts = known.Select(x => $"{x.Name} {N(x.Price)}").ToList();
            var total = known.Sum(x => x.Price);

            foreach (var pool in _pools.All)
            {
                var count = s.Count(x => x.Pool == pool);
                if (count == 0)
                    continue;
                parts.Add($"{count} x {pool.Name} @ {N(pool.Mean)}");
                total += count * pool.Mean;
            }

            return $"{(parts.Count > 0 ? string.Join(" + ", parts) : "nothing")} = {N(total)}";
        }

        private static string Step(string path, string prefix, string label)
            => path == null ? null : path.Length == 0 ? prefix + label : $"{path} > {prefix}{label}";

        private static double BinKey(double total)
        {
            if (total <= 0)
                return 0;
            var scale = Math.Pow(10, Math.Floor(Math.Log10(total)) - 2);
            return Math.Round(total / scale) * scale;
        }
    }
}
