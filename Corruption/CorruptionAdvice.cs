namespace EssenceHelper;

public enum CorruptionRisk
{
    ExpectedValue,
    WinChance,
    LimitLoss,
}

/// <param name="Result">The advised step, or with SKIP, corrupting now.</param>
/// <param name="Go">The step is worth it; false means leave the monolith alone.</param>
/// <param name="Reason">Why corrupting now isn't advised although it is the better step, or with SKIP, isn't worth it.</param>
/// <param name="ExaltFirst">Expected profit of exalting first (CorruptionModel.ProfitOfExaltingFirst); null when not an option.</param>
public readonly record struct CorruptionDecision(CorruptionResult Result, bool Go, string Reason, double? ExaltFirst)
{
    /// <summary>"EXALT", "CORRUPT" or "SKIP". The monolith is read and evaluated again after each orb.</summary>
    public string Headline => !Go ? "SKIP" : Result.Step == CorruptionStep.Exalt ? "EXALT" : "CORRUPT";
}

public static class CorruptionAdvice
{
    // Why there is no advice, or none that can be followed: shown on the monolith, and the bridge's reasons.
    public const string NotWorthAnOrb = "Lesser and normal essences aren't worth an orb";
    public const string NoNinjaPricer = "NinjaPricer isn't running";
    public const string NoPricesYet = "NinjaPricer has no essence prices yet";
    public const string AtlasNotFound = "Open Atlas and Master panels";
    public const string Calculating = "Calculating";
    public const string Recalculating = "Calculating with new prices";

    /// <summary>"EXALT - no Exalted Orb" or "CORRUPT - no Vaal Orb"; null when the player has it, or it can't be read.</summary>
    public static string MissingOrb(CorruptionStep step, int? exaltedOrbs, int? vaalOrbs) => step switch
    {
        CorruptionStep.Exalt when exaltedOrbs == 0 => "EXALT - no Exalted Orb",
        CorruptionStep.Corrupt when vaalOrbs == 0 => "CORRUPT - no Vaal Orb",
        _ => null,
    };

    /// <summary>
    /// CORRUPT when corrupting now is at least as good as exalting first and passes the risk settings. Otherwise EXALT when
    /// the Exalted Orb pays off by itself, with the reason if corrupting was better but didn't pass. Otherwise SKIP.
    /// </summary>
    /// <param name="exalt">The Exalted Orb by itself; null when none can be used.</param>
    /// <param name="exaltFirst">CorruptionModel.ProfitOfExaltingFirst; null when the Exalted Orb isn't an option.</param>
    public static CorruptionDecision Decide(CorruptionResult corrupt, CorruptionResult exalt, double? exaltFirst,
        CorruptionRisk risk, int minimumProfit, int minimumWinChance, int maximumAverageLoss)
    {
        var exaltPays = exalt is { ExpectedProfit: > 0 };
        if (exaltPays && exaltFirst > corrupt.ExpectedProfit)
            return new CorruptionDecision(exalt, true, null, exaltFirst);

        var reason = Reject(corrupt, risk, minimumProfit, minimumWinChance, maximumAverageLoss);
        if (reason == null)
            return new CorruptionDecision(corrupt, true, null, exaltFirst);
        return exaltPays
            ? new CorruptionDecision(exalt, true, $"Corrupt is better, but {reason}", exaltFirst)
            : new CorruptionDecision(corrupt, false, $"Corrupt: {reason}", exaltFirst);
    }

    // Short: the summary box grows with a line wider than its table.
    private static string Reject(CorruptionResult result, CorruptionRisk risk, int minimumProfit, int minimumWinChance,
        int maximumAverageLoss)
    {
        if (result.ExpectedProfit <= 0)
            return $"{Format.SignedExalted(result.ExpectedProfit)} is not above 0";
        if (result.ExpectedProfit < minimumProfit)
            return $"{Format.SignedExalted(result.ExpectedProfit)} is under min {minimumProfit}";

        return risk switch
        {
            CorruptionRisk.WinChance when result.WinChance * 100 < minimumWinChance =>
                $"win {Format.Percent(result.WinChance)} is under min {minimumWinChance}%",
            CorruptionRisk.LimitLoss when -result.AverageLoss > maximumAverageLoss =>
                $"loss {Format.SignedExalted(result.AverageLoss)} is over max {maximumAverageLoss}",
            _ => null,
        };
    }
}
