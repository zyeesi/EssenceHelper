using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

public enum CorruptionRisk
{
    ExpectedValue,
    WinChance,
    LimitLoss,
}

/// <param name="Result">The chosen plan, or when nothing passes, the plan with the best expected profit.</param>
/// <param name="Go">The plan passes; false means leave the monolith alone.</param>
/// <param name="Reason">Why nothing passes, or the whole plan when its first step is all the headline shows.</param>
public readonly record struct CorruptionDecision(CorruptionResult Result, bool Go, string Reason)
{
    /// <summary>
    /// The next step only: "EXALT", "CORRUPT" or "SKIP". The monolith is read again after each Exalted Orb, so the rest of
    /// the plan is decided then.
    /// </summary>
    public string Headline => Go ? CorruptionAdvice.PlanHeadline(Result.Plan) : "SKIP";
}

public static class CorruptionAdvice
{
    /// <summary>
    /// "EXALT - no Exalted Orb" or "CORRUPT - no Vaal Orb" when the inventory can't cover the whole plan; null when it can,
    /// or can't be read.
    /// </summary>
    public static string MissingOrb(CorruptionPlan plan, int? exaltedOrbs, int? vaalOrbs)
    {
        if (plan.Exalts > 0 && exaltedOrbs == 0)
            return "EXALT - no Exalted Orb";
        if (plan.Exalts > exaltedOrbs)
            return $"EXALT x{plan.Exalts} - only {exaltedOrbs} Exalted Orb{(exaltedOrbs > 1 ? "s" : "")}";
        return plan.Corrupt && vaalOrbs == 0 ? $"{plan.Text} - no Vaal Orb" : null;
    }

    /// <summary>The plan's first step: "EXALT" or "CORRUPT".</summary>
    public static string PlanHeadline(CorruptionPlan plan) => plan.Exalts > 0 ? "EXALT" : "CORRUPT";

    /// <summary>
    /// The plan with the best expected profit among those that pass. A plan that uses a Vaal Orb must pass the risk
    /// settings; one that only applies Exalted Orbs must have an expected profit above 0.
    /// </summary>
    public static CorruptionDecision Decide(IReadOnlyList<CorruptionResult> plans, CorruptionRisk risk, int minimumProfit,
        int minimumWinChance, int maximumAverageLoss)
    {
        string RejectPlan(CorruptionResult plan) => plan.Plan.Corrupt
            ? Reject(plan, risk, minimumProfit, minimumWinChance, maximumAverageLoss)
            : plan.ExpectedProfit <= 0 ? "Expected profit is not above 0" : null;

        var ordered = plans.OrderByDescending(p => p.ExpectedProfit).ToList();
        foreach (var plan in ordered)
        {
            if (RejectPlan(plan) == null)
                return new CorruptionDecision(plan, true, plan.Plan.Text != PlanHeadline(plan.Plan) ? $"Plan: {plan.Plan.Text}" : null);
        }

        var best = ordered[0];
        var reason = RejectPlan(best);
        return new CorruptionDecision(best, false, best.Plan.Exalts > 0 ? $"Best plan {best.Plan.Text}: {reason}" : reason);
    }

    private static string Reject(CorruptionResult result, CorruptionRisk risk, int minimumProfit, int minimumWinChance,
        int maximumAverageLoss)
    {
        if (result.ExpectedProfit <= 0)
            return "Expected profit is not above 0";
        if (result.ExpectedProfit < minimumProfit)
            return $"Expected profit is under your minimum of {minimumProfit}";

        return risk switch
        {
            CorruptionRisk.WinChance when result.WinChance * 100 < minimumWinChance =>
                $"Chance to profit is under your minimum of {minimumWinChance}%",
            CorruptionRisk.LimitLoss when -result.AverageLoss > maximumAverageLoss =>
                $"Average loss is over your maximum of {maximumAverageLoss}",
            _ => null,
        };
    }
}
