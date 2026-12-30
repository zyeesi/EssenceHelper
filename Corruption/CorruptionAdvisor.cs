using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EssenceHelper;

/// <summary>
/// Evaluates corrupting and exalting a monolith with the current prices and Atlas setup, and picks one with the risk settings.
/// An evaluation can take longer than a frame, so it runs in the background, and again only when a price it used changed;
/// until it is done the last result stays. With Write calculation log on, each new result's calculation is logged.
/// </summary>
internal sealed class CorruptionAdvisor(NinjaPrices prices, EssenceHelperSettings settings, LogFiles logs, Action<string> logError)
{
    private const long PriceCheckMs = 1000;

    // Most evaluations are done long before this; saying so any earlier would only flicker.
    private const long SlowMs = 500;

    // How many essences LeftOut names.
    private const int MaxNamed = 3;

    /// <summary>What CorruptionAdvice.Decide needs, with the prices it was made from.</summary>
    private sealed record Evaluation(PriceSnapshot Prices, CorruptionResult Corrupt, CorruptionResult Exalt, double? ExaltFirst)
    {
        public static Evaluation Of(IReadOnlyList<Essence> essences, CorruptionRules rules, PriceSnapshot prices, int exalts)
        {
            var corrupt = CorruptionModel.Evaluate(essences, rules, prices, prices.Costs, CorruptionStep.Corrupt);
            var exalt = exalts > 0 ? CorruptionModel.Evaluate(essences, rules, prices, prices.Costs, CorruptionStep.Exalt) : null;
            double? exaltFirst = exalt is { ExpectedProfit: > 0 }
                ? CorruptionModel.ProfitOfExaltingFirst(essences, rules, prices, prices.Costs, exalt.ExpectedProfit, exalts)
                : null;
            return new Evaluation(prices, corrupt, exalt, exaltFirst);
        }
    }

    private sealed class Entry
    {
        public PriceSnapshot Prices;
        public long PricesCheckedAt;
        public long StartedAt;
        public Task<Evaluation> Running;
        public Evaluation Done;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logged = new(StringComparer.Ordinal);

    public void Clear() => _entries.Clear();

    public void ClearLogged() => _logged.Clear();

    /// <summary>
    /// What has no price although the advice would be wrong without it: the monolith's essences, the Vaal Orb, the corrupted
    /// essences if one can come out, and all essences of a tier. Empty when all have one, or without NinjaPricer.
    /// </summary>
    /// <param name="exalts">How many Exalted Orbs can still be used.</param>
    public string[] Unpriced(IReadOnlyList<Essence> essences, AtlasSetup atlas, int exalts)
    {
        if (!prices.Available)
            return [];

        var missing = essences.Select(e => e.BaseName).Append(NinjaPrices.VaalOrb).Where(n => prices.Price(n) == null);
        if (CorruptionModel.CanMakeCorrupted(essences, atlas.Rules, exalts))
            missing = missing.Concat(prices.UnpricedCorrupted.Select(e => e.BaseName));
        missing = missing.Concat(AddedEssenceOdds.Tiers.Where(t => prices.TierPrices(t).Count == 0)
            .Select(t => $"any {Essence.TierNameOf(t)} essence"));
        return missing.Distinct().ToArray();
    }

    /// <summary>
    /// "No price, left out: Greater Ice, Perfect Ruin": the Greater and Perfect essences the advice doesn't count as possible
    /// results. One of many hardly changes an average, so there still is advice. Null when all have a price.
    /// </summary>
    public string LeftOut()
    {
        var names = AddedEssenceOdds.Tiers.SelectMany(prices.UnpricedOfTier).Select(e => e.ShortName).ToList();
        if (names.Count == 0)
            return null;
        var more = names.Count > MaxNamed ? $" and {names.Count - MaxNamed} more" : "";
        return $"No price, left out: {string.Join(", ", names.Take(MaxNamed))}{more}";
    }

    /// <summary>The advice for these essences; null without prices, and until the first evaluation is done.</summary>
    /// <param name="exalts">How many Exalted Orbs can still be used.</param>
    /// <param name="outdated">A price changed since, and the result with the new prices isn't ready.</param>
    /// <param name="slow">The result with the current prices has been missing for a while.</param>
    public CorruptionDecision? Advise(IReadOnlyList<Essence> essences, AtlasSetup atlas, int exalts, out bool outdated, out bool slow)
    {
        outdated = slow = false;
        if (!prices.Available)
            return null;

        var key = $"{string.Join("|", essences)}#{atlas.Key}#{exalts}";
        if (!_entries.TryGetValue(key, out var entry))
            _entries[key] = entry = new Entry();

        if (entry.Running is { IsCompleted: true } finished)
        {
            entry.Running = null;
            if (finished.IsCompletedSuccessfully)
                entry.Done = finished.Result;
            else
                logError($"evaluation failed: {finished.Exception?.GetBaseException().Message}");
        }

        var now = Environment.TickCount64;
        if (entry.Running == null && (entry.Prices == null || now - entry.PricesCheckedAt >= PriceCheckMs))
        {
            entry.PricesCheckedAt = now;
            var current = new PriceSnapshot(prices, essences, Costs());
            if (entry.Prices == null || !current.SameAs(entry.Prices))
            {
                entry.Prices = current;
                entry.StartedAt = now;
                var rules = atlas.Rules;
                entry.Running = Task.Run(() => Evaluation.Of(essences, rules, current, exalts));
            }
        }

        var isCurrent = ReferenceEquals(entry.Done?.Prices, entry.Prices);
        slow = !isCurrent && now - entry.StartedAt >= SlowMs;
        if (entry.Done is not { } done)
            return null;

        outdated = !isCurrent;
        var decision = Decide(done);
        if (settings.Debug.WriteLog)
            LogCalculation(key, essences, atlas, done.Prices, decision, done.Corrupt);
        return decision;
    }

    private CorruptionCosts Costs() => new(prices.Price(NinjaPrices.VaalOrb) ?? 0, prices.Price(NinjaPrices.ExaltedOrb) ?? 1);

    private CorruptionDecision Decide(Evaluation e)
    {
        var c = settings.Corruption;
        return CorruptionAdvice.Decide(e.Corrupt, e.Exalt, e.ExaltFirst, c.RiskMode, c.MinimumProfit.Value,
            c.MinimumWinChance.Value, c.MaximumAverageLoss.Value);
    }

    // Logs the advised step's full calculation, once per change of its result. The traced evaluation is the slowest of all,
    // so it runs in the background too.
    private void LogCalculation(string key, IReadOnlyList<Essence> essences, AtlasSetup atlas, PriceSnapshot used,
        CorruptionDecision decision, CorruptionResult corrupt)
    {
        var r = decision.Result;
        var signature = $"{r.CurrentValue:F2}|{r.ExpectedValue:F2}|{r.Cost:F2}|{r.Step}|{decision.Go}|{decision.ExaltFirst:F2}";
        if (_logged.TryGetValue(key, out var last) && last == signature)
            return;
        _logged[key] = signature;

        var setup = string.Join(", ", atlas.Lines.Select(l => $"{l.Label}: {l.Value}"));
        var advice = AdviceText(decision, corrupt);
        var tableRows = settings.Debug.TableRows.Value;
        Task.Run(() =>
        {
            try
            {
                var trace = new CorruptionTrace();
                CorruptionModel.Evaluate(essences, atlas.Rules, used, used.Costs, r.Step, trace);
                logs.Append("calculations", CorruptionLog.Format(essences, setup, atlas.Rules, r, trace, advice, tableRows));
            }
            catch (Exception ex)
            {
                logError($"calculation log failed: {ex.Message}");
            }
        });
    }

    private string AdviceText(CorruptionDecision decision, CorruptionResult corrupt)
    {
        var c = settings.Corruption;
        var riskText = c.RiskMode switch
        {
            CorruptionRisk.WinChance => $", minimum win chance {c.MinimumWinChance.Value}%",
            CorruptionRisk.LimitLoss => $", maximum average loss {c.MaximumAverageLoss.Value}",
            _ => "",
        };
        var step = decision.Reason != null ? $"{decision.Headline} ({decision.Reason})" : decision.Headline;
        var exaltFirst = decision.ExaltFirst is { } profit ? Format.SignedExalted(profit) : "-";
        return $"{step}  [Corrupt now: {Format.SignedExalted(corrupt.ExpectedProfit)}, exalt first: {exaltFirst}]  " +
               $"[Risk: {c.Risk.Value}, minimum profit {c.MinimumProfit.Value}{riskText}]";
    }
}
