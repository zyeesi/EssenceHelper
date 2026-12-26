using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace EssenceHelper;

/// <summary>A monolith's essences before a Vaal Orb, with what could affect the outcome.</summary>
/// <param name="ExaltedCount">exalted_count of the monolith, when readable.</param>
public sealed record CorruptionSnapshot(Essence[] Essences, AtlasSetup Atlas, long? ExaltedCount);

public static class CorruptionLog
{
    private static readonly (string Name, Func<CsvInput, string> Value)[] Columns =
    [
        ("Before", r => string.Join(" | ", r.Before.Essences)),
        ("After", r => string.Join(" | ", r.After)),
        ("Guess", r => !r.Freed ? r.Guess.Summary : r.Guess.Outcomes == 0 ? "Freed" : r.Guess.Summary + " | Freed"),
        ("Freed", r => r.Freed ? "1" : "0"),
        ("Outcomes", r => r.Guess.Outcomes.ToString(CultureInfo.InvariantCulture)),
        ("Explanations", r => r.Guess.Explanations.Count.ToString(CultureInfo.InvariantCulture)),
        ("Ordered", r => r.Guess.IsNone ? "" : r.Guess.Ordered ? "1" : "0"),
        ("Steps", r => r.Guess.AllSteps),
        ("Before Count", r => r.Before.Essences.Length.ToString(CultureInfo.InvariantCulture)),
        ("After Count", r => r.After.Count.ToString(CultureInfo.InvariantCulture)),
        ("Exalted Count", r => r.Before.ExaltedCount?.ToString(CultureInfo.InvariantCulture) ?? ""),
        ("Lattice", r => r.Before.Atlas.LatticeLetter),
        ("Extra Corruption Chance", r => Number(r.Before.Atlas.ExtraCorruptionChance)),
        ("Perfect Chance Increase", r => Number(r.Before.Atlas.PerfectChanceIncrease)),
        ("Type Chance Increase", r => string.Join(" | ", r.Before.Atlas.TypeChanceIncrease.OrderBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => $"{t.Key} {Number(t.Value)}"))),
        ("Atlas From Game", r => r.Before.Atlas.FromGame ? "1" : "0"),
        ("Area Level", r => r.Before.Atlas.AreaLevel.ToString(CultureInfo.InvariantCulture)),
        ("Area", r => r.Before.Atlas.AreaName ?? ""),
        ("Biome", r => r.Before.Atlas.BiomeText ?? ""),
        ("Timestamp", r => r.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
    ];

    private sealed record CsvInput(CorruptionSnapshot Before, IReadOnlyList<Essence> After, CorruptionGuess.Guess Guess, DateTime At,
        bool Freed);

    public static string CsvHeader { get; } = string.Join(",", Columns.Select(c => c.Name));

    /// <param name="after">The essences after the Vaal; when freed, the ones on the released monster.</param>
    /// <param name="freed">The Vaal freed the monster: "Freed", after any visible change ("Add | Freed").</param>
    public static string CsvRow(CorruptionSnapshot before, IReadOnlyList<Essence> after, CorruptionGuess.Guess guess, DateTime at,
        bool freed = false)
    {
        var input = new CsvInput(before, after, guess, at, freed);
        return string.Join(",", Columns.Select(c => Csv(c.Value(input))));
    }

    private static string Csv(string field)
        => field.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{field.Replace("\"", "\"\"")}\"" : field;

    public static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    public static string Format(IReadOnlyList<Essence> essences, string setupText, CorruptionRules rules, CorruptionResult r,
        CorruptionTrace t, string decisionText, int tableRows)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {string.Join(" | ", essences)} ===");
        sb.AppendLine($"Atlas: {setupText}");
        sb.AppendLine($"Rules: {rules.Text}");
        sb.AppendLine($"Step: {r.Step}   Cost: {N(r.Cost)}");
        sb.AppendLine();

        sb.AppendLine("Random essence prices (average = sum of price x chance; an empty pool is worth 0)");
        foreach (var pool in t.Pools)
        {
            var uniform = pool.EachEquallyLikely;
            sb.AppendLine($"  {pool.Name,-16} {pool.Picks.Count,3} prices  average {N(pool.Mean)}" +
                          $"   min {N(pool.Picks.Min(x => x.Price))}  max {N(pool.Picks.Max(x => x.Price))}" +
                          (uniform ? "  (each equally likely)" : ""));
            sb.AppendLine($"      {string.Join(", ", pool.Picks.OrderBy(x => x.Price).Select(x => uniform ? N(x.Price) : $"{N(x.Price)} ({P(x.Chance)})"))}");
        }

        sb.AppendLine();
        sb.AppendLine($"Current value: {t.CurrentFormula}");
        sb.AppendLine($"Break-even: {N(r.CurrentValue)} + cost {N(r.Cost)} = {N(r.CurrentValue + r.Cost)}");
        sb.AppendLine();

        AppendGroups(sb, "Paths", t.Paths, tableRows, (key, g) => key);
        AppendGroups(sb, "Final essences", t.FinalStates, tableRows, (key, g) => g.Formula);

        sb.AppendLine($"Profit distribution ({t.Combinations:N0} price combinations over {t.Leaves:N0} paths)");
        sb.AppendLine($"  {"profit",-16} {"chance",8} {"avg profit",12}");
        var edges = CorruptionTrace.BucketEdges;
        for (var i = 0; i < t.Buckets.Length; i++)
        {
            var (chance, profitSum) = t.Buckets[i];
            if (chance <= 0)
                continue;
            var range = i == 0 ? $"<= {N(edges[0])}"
                : i == edges.Length ? $"> {N(edges[^1])}"
                : $"{N(edges[i - 1])} to {N(edges[i])}";
            sb.AppendLine($"  {range,-16} {P(chance),8} {S(profitSum / chance),12}");
        }

        sb.AppendLine();
        sb.AppendLine("Totals");
        sb.AppendLine($"  Total chance     {t.TotalChance * 100:0.0000}%");
        sb.AppendLine($"  Expected value   sum of chance x value = {N(r.ExpectedValue)}");
        sb.AppendLine($"  Expected profit  {N(r.ExpectedValue)} - {N(r.CurrentValue)} - {N(r.Cost)} = {S(r.ExpectedProfit)}");
        sb.AppendLine($"  Chance to profit {P(r.WinChance)}   average win  = {S(t.WinProfitSum)} / {P(r.WinChance)} = {S(r.AverageWin)}");
        sb.AppendLine($"  Chance to lose   {P(r.LossChance)}   average loss = {S(t.LossProfitSum)} / {P(r.LossChance)} = {S(r.AverageLoss)}");
        sb.AppendLine($"  Check            {P(r.WinChance)} x {S(r.AverageWin)} + {P(r.LossChance)} x {S(r.AverageLoss)} = " +
                      $"{S(r.WinChance * r.AverageWin + r.LossChance * r.AverageLoss)}");
        sb.AppendLine($"  Chance to upgrade {P(r.UpgradeChance)} (Upgrade rolled {P(r.UpgradeRollChance)}), " +
                      $"expected upgrades {r.ExpectedUpgrades:0.000} (rolls {r.ExpectedUpgradeRolls:0.000})");
        sb.AppendLine($"Advice: {decisionText}");
        sb.AppendLine();
        return sb.ToString();
    }

    private static void AppendGroups(StringBuilder sb, string title, Dictionary<string, CorruptionTrace.Group> groups, int rows,
        Func<string, CorruptionTrace.Group, string> describe)
    {
        var ordered = groups.OrderByDescending(x => x.Value.Chance).ToList();
        sb.AppendLine($"{title} (top {Math.Min(rows, ordered.Count)} of {ordered.Count}, most likely first)");
        sb.AppendLine($"  {"chance",8} {"exp value",10} {"win chance",10} {"avg profit",11}");
        foreach (var (key, g) in ordered.Take(rows))
            sb.AppendLine($"  {P(g.Chance),8} {N(g.Value),10} {P(g.WinChance / g.Chance),10} {S(g.Profit),11}  {describe(key, g)}");

        if (ordered.Count > rows)
        {
            var rest = ordered.Skip(rows).Select(x => x.Value).ToList();
            var chance = rest.Sum(g => g.Chance);
            sb.AppendLine($"  {P(chance),8} {N(rest.Sum(g => g.ValueSum) / chance),10} {P(rest.Sum(g => g.WinChance) / chance),10} " +
                          $"{S(rest.Sum(g => g.ProfitSum) / chance),11}  ({ordered.Count - rows} more)");
        }

        sb.AppendLine();
    }

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string S(double v) => (v > 0 ? "+" : "") + N(v);

    private static string P(double chance) => (chance * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
