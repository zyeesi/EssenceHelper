using System;
using System.Collections.Generic;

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

    /// <summary>Don't click yet; ask again next frame. Never lasts longer than EssenceActions.GiveUpMs.</summary>
    public const string Wait = "Wait";

    /// <summary>Don't click at all: there is no safe advice, and the reason says what the player can do.</summary>
    public const string Leave = "Leave";

    /// <summary>No monolith with this id has its label on screen.</summary>
    public const string NotSeen = "NotSeen";
}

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
/// shows that the click missed. The before / after log gets its readings too.
///
/// Updated by the plugin's tick and read by other plugins from their own threads.
/// </summary>
internal sealed class EssenceActions
{
    /// <summary>
    /// A clicked orb that changed nothing after this long, and is still in the inventory, wasn't used: a fixed part, plus
    /// a few round trips to the server. The longest is also used when the latency can't be read.
    /// </summary>
    public const long ClickTimeoutMs = 500;
    public const long LongestClickTimeoutMs = 3000;
    private const int ClickTimeoutRoundTrips = 3;

    /// <summary>Waiting longer than this becomes Leave.</summary>
    public const long GiveUpMs = 8000;

    public const int MaxFailedClicks = 5;

    // Without an update for this long the plugin is off, or the label was off screen.
    private const long StaleMs = 1000;

    private sealed record Click(string Action, long? ExaltedCount, int? Orbs, long At, long TimeoutMs);

    private sealed class Entry
    {
        public MonolithReading Reading;
        public MonolithReading? Settled;
        public long ReadingSince;
        public long WaitingSince;
        public long UpdatedAt;
        public OrbCounts Orbs;
        public Click Pending;
        public int FailedClicks;
        public (string Action, string Reason) Result;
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

    /// <param name="next">The next step if this reading can be trusted.</param>
    /// <param name="logged">The before / after log has what it needs from this reading.</param>
    public void Update(long id, MonolithReading reading, OrbCounts orbs, (string Action, string Reason) next, bool logged, long now)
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

            var result = Resolve(e, next, logged, now);
            if (result.Action != EssenceAction.Wait)
                e.WaitingSince = now;
            else if (now - e.WaitingSince >= GiveUpMs)
                result = (EssenceAction.Leave, result.Reason);
            e.Result = result;
        }
    }

    private static (string Action, string Reason) Resolve(Entry e, (string Action, string Reason) next, bool logged, long now)
    {
        if (e.Pending is { } click)
        {
            if (HasEffect(click, e.Reading))
            {
                e.Pending = null;
                e.FailedClicks = 0;
            }
            else if (now - click.At < click.TimeoutMs || e.Orbs.Of(click.Action) is not { } left || left < click.Orbs)
            {
                // Still in time, or the orb is gone (or may be): clicking again could use a second one.
                return (EssenceAction.Wait, $"{click.Action} clicked, no change on the monolith yet");
            }
            else
            {
                e.Pending = null;
                e.FailedClicks++;
            }
        }

        if (!e.Reading.IsComplete)
            return (EssenceAction.Wait, "The label and the game's essence list don't agree yet");
        if (now - e.ReadingSince < HoldMs(e.Settled, e.Reading) || !logged)
            return (EssenceAction.Wait, "The essences just changed");
        e.Settled = e.Reading;
        if (e.FailedClicks >= MaxFailedClicks && next.Action is EssenceAction.Exalt or EssenceAction.Corrupt)
            return (EssenceAction.Leave, $"{next.Action} clicked {e.FailedClicks} times without effect");
        return next;
    }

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
    public (string Action, string Reason) Get(long id, long now)
    {
        lock (_lock)
        {
            if (_tickedAt is not { } ticked || now - ticked > StaleMs)
                return (EssenceAction.Leave, "EssenceHelper isn't running");
            return _entries.TryGetValue(id, out var e) && now - e.UpdatedAt <= StaleMs
                ? e.Result
                : (EssenceAction.NotSeen, "Its label isn't on screen");
        }
    }

    /// <summary>Another plugin clicked an orb on the monolith: the action is Wait from here on, until the game shows it.</summary>
    /// <param name="latencyMs">The round trip to the server; null when it can't be read.</param>
    public void OrbClicked(long id, string action, int? latencyMs, long now)
    {
        if (action is not (EssenceAction.Exalt or EssenceAction.Corrupt))
            return;

        lock (_lock)
        {
            // Orbs are only advised on a steady reading, so an action that is gone means the orb already took effect.
            if (!_entries.TryGetValue(id, out var e) || e.Result.Action != action)
                return;

            var timeout = latencyMs is > 0 and var latency
                ? Math.Min(ClickTimeoutMs + ClickTimeoutRoundTrips * (long)latency, LongestClickTimeoutMs)
                : LongestClickTimeoutMs;
            e.Pending = new Click(action, e.Reading.ExaltedCount, e.Orbs.Of(action), now, timeout);
            e.WaitingSince = now;
            e.Result = (EssenceAction.Wait, $"{action} clicked");
        }
    }
}
