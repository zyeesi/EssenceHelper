using System;
using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

/// <summary>What the bridge tells another plugin to do with a monolith. The names are part of the bridge's interface.</summary>
internal static class EssenceAction
{
    /// <summary>Use one Exalted Orb.</summary>
    public const string Exalt = "Exalt";

    /// <summary>Use one Vaal Orb.</summary>
    public const string Corrupt = "Corrupt";

    /// <summary>Nothing left to use on it: release the monster.</summary>
    public const string Open = "Open";

    /// <summary>Don't click yet; ask again next frame. Turns into Leave after the give-up time.</summary>
    public const string Wait = "Wait";

    /// <summary>Don't click at all: there is no safe advice, and the reason says what the player can do.</summary>
    public const string Leave = "Leave";

    /// <summary>No monolith with this id has its label on screen.</summary>
    public const string NotSeen = "NotSeen";
}

/// <param name="ExpectedProfit">In exalts, of the orb the advice is about; null when there is none, or it may be out of date.</param>
internal readonly record struct EssenceAdvice(string Action, string Reason, double? ExpectedProfit = null);

/// <summary>Everything about a monolith that an orb changes. Two equal readings mean nothing happened in between.</summary>
/// <param name="ExaltedCount">Null when it can't be read; no Exalted Orb is advised then.</param>
/// <param name="Essences">The essences from memory, in label order; null if they can't be read.</param>
/// <param name="LabelAgrees">The label shows these essences, and num_essences, if readable, counts them.</param>
internal readonly record struct MonolithReading(bool? IsCorrupted, long? ExaltedCount, string Essences, bool LabelAgrees)
{
    public bool IsComplete => IsCorrupted != null && Essences != null && LabelAgrees;
}

/// <summary>Orbs in the main inventory; null when it can't be read.</summary>
internal readonly record struct OrbCounts(int? Exalted, int? Vaal)
{
    public int? Of(string action) => action == EssenceAction.Exalt ? Exalted : Vaal;
}

/// <summary>
/// Turns the advice into something that is safe to click. An action is only given once the monolith's reading is complete
/// (see HoldMs for when it also has to hold), and after a reported orb click only once the game shows that orb's effect, or
/// shows that the click missed.
///
/// Updated by the plugin's tick and read by other plugins from their own threads.
/// </summary>
internal sealed class EssenceActions
{
    // What OrbClicked uses for the options the other plugin leaves out.

    /// <summary>
    /// A clicked orb that changed nothing after this long, or a few round trips to the server if that is longer, and is
    /// still in the inventory, wasn't used.
    /// </summary>
    public const int DefaultClickTimeoutMs = 80;

    /// <summary>Waiting longer than this becomes Leave. Also the most a click can take, and what it gets when the latency can't be read.</summary>
    public const int DefaultGiveUpMs = 5000;

    /// <summary>This many clicks without effect in a row become Leave.</summary>
    public const int DefaultMaxFailedClicks = 10;

    private const int ClickTimeoutRoundTrips = 3;

    /// <summary>
    /// A click whose orb is gone, but that changed nothing on the monolith, is forgotten this long after it became Leave: the
    /// orb went somewhere else.
    /// </summary>
    public const int ForgetClickMs = 5000;

    // Without an update for this long the plugin is off, or the label was off screen.
    private const long StaleMs = 1000;

    private sealed record Click(string Action, long? ExaltedCount, int? Orbs, long At, long TimeoutMs, long GiveUpMs);

    private sealed class Entry
    {
        public MonolithReading Reading;
        public MonolithReading? Settled;
        public long ReadingSince;
        public long WaitingSince;
        public long GiveUpMs = DefaultGiveUpMs;
        public long UpdatedAt;
        public OrbCounts Orbs;
        public Click Pending;

        // Clicks of FailedAction without effect in a row.
        public int FailedClicks;
        public string FailedAction;
        public int MaxFailedClicks = DefaultMaxFailedClicks;
        public Essence[] Essences;
        public EssenceAdvice Result;
    }

    private readonly object _lock = new();
    private readonly Dictionary<long, Entry> _entries = new();
    private long? _tickedAt;

    public void Clear()
    {
        lock (_lock)
            _entries.Clear();
    }

    /// <summary>The plugin is running, whether or not a monolith is on screen.</summary>
    public void Ticked(long now)
    {
        lock (_lock)
            _tickedAt = now;
    }

    /// <summary>The monolith's monster is out: there is nothing left to do with it.</summary>
    public void Released(long id)
    {
        lock (_lock)
            _entries.Remove(id);
    }

    /// <param name="essences">Every essence on it; null when some of them can't be read.</param>
    /// <param name="next">The next step if this reading can be trusted.</param>
    /// <returns>The reading can be trusted: it is complete, and no change is still on its way.</returns>
    public bool Update(long id, MonolithReading reading, OrbCounts orbs, Essence[] essences, EssenceAdvice next, long now)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(id, out var e))
                _entries[id] = e = new Entry { UpdatedAt = long.MinValue / 2 };

            if (now - e.UpdatedAt > StaleMs)
                e.ReadingSince = e.WaitingSince = now;
            e.UpdatedAt = now;
            if (e.Reading != reading || e.Orbs != orbs)
                e.ReadingSince = now;
            e.Reading = reading;
            e.Orbs = orbs;
            e.Essences = essences;

            var unsettled = Unsettled(e, now);
            if (unsettled == null)
            {
                // Something worked, whoever clicked it.
                if (e.Settled is { } before && HasChanged(before, reading))
                    e.FailedClicks = 0;
                e.Settled = reading;
            }

            var result = unsettled is { } reason ? new EssenceAdvice(EssenceAction.Wait, reason)
                : e.FailedClicks >= e.MaxFailedClicks && next.Action == e.FailedAction
                    ? new EssenceAdvice(EssenceAction.Leave, $"{next.Action} clicked {e.FailedClicks} times without effect")
                    : next;
            if (result.Action != EssenceAction.Wait)
            {
                e.WaitingSince = now;
                e.GiveUpMs = DefaultGiveUpMs;
            }
            else if (now - e.WaitingSince >= e.GiveUpMs)
            {
                result = new EssenceAdvice(EssenceAction.Leave, result.Reason);
            }

            e.Result = result;
            return unsettled == null;
        }
    }

    // Why the reading can't be trusted yet; null when it can.
    private static string Unsettled(Entry e, long now)
    {
        if (e.Pending is { } click)
        {
            if (HasEffect(click, e.Reading))
            {
                e.Pending = null;
                e.FailedClicks = 0;
            }
            else if (now - click.At >= click.GiveUpMs + ForgetClickMs && e.Reading.IsComplete
                     && now - e.ReadingSince >= CorruptionTracker.SteadyReadMs)
            {
                Failed(e, click);
            }
            else if (now - click.At < click.TimeoutMs || e.Orbs.Of(click.Action) is not { } left || left < click.Orbs)
            {
                // Still in time, or the orb is gone (or may be): clicking again could use a second one.
                return $"{click.Action} clicked, no change on the monolith yet";
            }
            else
            {
                Failed(e, click);
            }
        }

        if (!e.Reading.IsComplete)
            return "The label and the game's essence list don't agree yet";
        return now - e.ReadingSince < HoldMs(e.Settled, e.Reading) ? "The essences just changed" : null;
    }

    private static void Failed(Entry e, Click click)
    {
        e.Pending = null;
        e.FailedClicks = e.FailedAction == click.Action ? e.FailedClicks + 1 : 1;
        e.FailedAction = click.Action;
    }

    // An exalted_count that can't be read for a moment is not a change.
    private static bool HasChanged(MonolithReading before, MonolithReading now)
        => before.IsCorrupted != now.IsCorrupted || before.Essences != now.Essences
           || before.ExaltedCount is { } a && now.ExaltedCount is { } b && a != b;

    /// <summary>
    /// How long a complete reading has to hold. An orb changes a state (is_corrupted or exalted_count) and the essences:
    /// when both changed, the new data has arrived and there is nothing to wait for. When only one did, the other may
    /// still be on its way, or the Vaal Orb did nothing, and only time can tell which.
    /// </summary>
    private static long HoldMs(MonolithReading? settled, MonolithReading reading)
    {
        if (settled is not { } before || before == reading)
            return 0;
        var stateChanged = before.IsCorrupted != reading.IsCorrupted || before.ExaltedCount != reading.ExaltedCount;
        return stateChanged && before.Essences != reading.Essences
            ? 0
            : CorruptionTracker.SteadyReadMs;
    }

    private static bool HasEffect(Click click, MonolithReading reading) => click.Action == EssenceAction.Exalt
        ? reading.ExaltedCount > click.ExaltedCount
        : reading.IsCorrupted == true;

    /// <summary>What to do with the monolith now, and why.</summary>
    public EssenceAdvice Get(long id, long now)
    {
        lock (_lock)
        {
            if (_tickedAt is not { } ticked || now - ticked > StaleMs)
                return new EssenceAdvice(EssenceAction.Leave, "EssenceHelper isn't running");
            return Current(id, now)?.Result ?? new EssenceAdvice(EssenceAction.NotSeen, "Its label isn't on screen");
        }
    }

    /// <summary>The names of every essence on the monolith; null when it isn't on screen, or some of them can't be read.</summary>
    public IReadOnlyList<string> EssenceNames(long id, long now)
    {
        lock (_lock)
            return Current(id, now)?.Essences?.Select(e => e.BaseName).ToArray();
    }

    private Entry Current(long id, long now)
        => _entries.TryGetValue(id, out var e) && now - e.UpdatedAt <= StaleMs ? e : null;

    /// <summary>Another plugin clicked an orb on the monolith: the action is Wait from here on, until the game shows it.</summary>
    /// <param name="latencyMs">The round trip to the server; null when it can't be read.</param>
    /// <param name="clickTimeoutMs">See DefaultClickTimeoutMs; null for the default, as for the others.</param>
    /// <returns>
    /// The click is noted. This says nothing about whether the orb worked. False when that orb isn't the current advice for
    /// the monolith (any more).
    /// </returns>
    public bool OrbClicked(long id, string action, int? latencyMs, long now, int? clickTimeoutMs = null, int? giveUpMs = null,
        int? maxFailedClicks = null)
    {
        if (action is not (EssenceAction.Exalt or EssenceAction.Corrupt))
            return false;

        lock (_lock)
        {
            if (!_entries.TryGetValue(id, out var e) || e.Result.Action != action)
                return false;

            e.GiveUpMs = Math.Max(0, giveUpMs ?? DefaultGiveUpMs);
            e.MaxFailedClicks = Math.Max(1, maxFailedClicks ?? DefaultMaxFailedClicks);
            var timeout = latencyMs is > 0 and var latency
                ? Math.Min(Math.Max(clickTimeoutMs ?? DefaultClickTimeoutMs, ClickTimeoutRoundTrips * (long)latency), e.GiveUpMs)
                : e.GiveUpMs;
            e.Pending = new Click(action, e.Reading.ExaltedCount, e.Orbs.Of(action), now, timeout, e.GiveUpMs);
            e.WaitingSince = now;
            e.Result = new EssenceAdvice(EssenceAction.Wait, $"{action} clicked");
            return true;
        }
    }
}
