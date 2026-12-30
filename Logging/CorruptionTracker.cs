using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EssenceHelper;

/// <summary>
/// Watches monoliths for a Vaal Orb and writes one corruptions.csv row per corrupted monolith: the essences before and
/// after, and the outcomes that best explain the change.
///
/// It only watches: the advice never waits for it. "Before" is the last uncorrupted reading and "after" the first
/// corrupted one that the advice trusted too (EssenceActions.Update), so neither is taken while a change is still on its
/// way. A reading the advice never trusts, as when the label can't be matched, counts once it held for SteadyReadMs.
/// If the Vaal freed the monster instead, the monolith loses it: the released monster is the same entity, and the
/// essences it carries are the "after". A plain open, or a monolith released with one next to it, isn't logged.
/// </summary>
internal sealed class CorruptionTracker(LogFiles logs, Action<string> logError)
{
    // The label can take a few frames to rebuild after a Vaal Orb; a reading counts only once it has held this long.
    public const long SteadyReadMs = 1000;

    // The essence mods may show up on a released monster a moment after it leaves the monolith.
    private const long EssenceModWaitMs = 3000;

    // Looking for released monsters reads all stats of each one, so not each tick.
    private const long ReleaseCheckMs = 50;

    private sealed class Tracked
    {
        public EssenceMonolith Monolith;
        public uint MonsterId;
        public long ReleasedAt;
        public Essence[] Reading;
        public bool ReadingCorrupted;
        public long ReadingSince;
        public CorruptionSnapshot Before;
        public bool Done;
        public string[] Notice;
    }

    private readonly Dictionary<long, Tracked> _tracked = new();
    private long _nextReleaseCheck;

    public void Clear() => _tracked.Clear();

    /// <summary>Lines to show over the monolith, when its corruption couldn't be explained.</summary>
    public string[] NoticeFor(long id) => _tracked.TryGetValue(id, out var t) ? t.Notice : null;

    /// <param name="settled">The advice trusts this reading.</param>
    public void Track(EssenceMonolith monolith, Essence[] essences, bool isCorrupted, long? exaltedCount, bool settled, AtlasSetup atlas)
    {
        if (!_tracked.TryGetValue(monolith.Id, out var t))
            _tracked[monolith.Id] = t = new Tracked();
        t.Monolith = monolith;
        if (t.Done)
            return;

        var now = Environment.TickCount64;
        if (t.Reading == null || t.ReadingCorrupted != isCorrupted || !t.Reading.SequenceEqual(essences))
        {
            t.Reading = essences;
            t.ReadingCorrupted = isCorrupted;
            t.ReadingSince = now;
        }

        if ((!settled && now - t.ReadingSince < SteadyReadMs) || essences.Length == 0)
            return;

        if (!isCorrupted)
        {
            t.Before = new CorruptionSnapshot(essences, atlas, exaltedCount);
            return;
        }

        t.Done = true;
        if (t.Before == null)
            return;

        Log(t, essences, freed: false);
    }

    // Guessing can take a while with many essences, so it runs in the background.
    private void Log(Tracked t, Essence[] after, bool freed)
    {
        var before = t.Before;
        var at = DateTime.Now;
        Task.Run(() =>
        {
            try
            {
                var guess = CorruptionGuess.Find(before.Essences, after);
                if (guess.IsNone && !freed)
                {
                    t.Notice =
                    [
                        "Corruption guess: none",
                        $"Before: {string.Join(", ", before.Essences.AsEnumerable())}",
                        $"After: {string.Join(", ", after.AsEnumerable())}",
                    ];
                }

                logs.AppendCsvRow(CorruptionLog.CsvRow(before, after, guess, at, freed));
            }
            catch (Exception ex)
            {
                logError($"before / after log failed: {ex.Message}");
            }
        });
    }

    /// <summary>Logs a Freed row for each tracked monolith whose monster a Vaal Orb released. Looks every ReleaseCheckMs.</summary>
    public void CheckReleased()
    {
        var now = Environment.TickCount64;
        if (now < _nextReleaseCheck)
            return;
        _nextReleaseCheck = now + ReleaseCheckMs;

        foreach (var t in _tracked.Values.Where(t => !t.Done && t.Before != null && t.Monolith != null))
        {
            try
            {
                CheckRelease(t);
            }
            catch (Exception ex)
            {
                logError($"release check failed: {ex.Message}");
            }
        }
    }

    private void CheckRelease(Tracked t)
    {
        if (t.MonsterId == 0 && (t.MonsterId = t.Monolith.SealedMonsterId) == 0)
            return;

        var monster = EssenceMonster.Find(t.MonsterId);
        if (monster?.InsideMonolith != false)
            return;

        var now = Environment.TickCount64;
        if (t.ReleasedAt == 0)
            t.ReleasedAt = now;
        var essences = monster.Essences;
        if (essences is not { Length: > 0 } && now - t.ReleasedAt < EssenceModWaitMs)
            return;

        // Only a monolith that is corrupted was Vaaled: a monolith next to it can release the same way without one.
        t.Done = true;
        if (essences is { Length: > 0 } && t.Monolith.ReadStates().IsCorrupted == true)
            Log(t, essences, freed: true);
    }
}
