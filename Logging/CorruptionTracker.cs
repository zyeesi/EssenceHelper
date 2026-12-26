using System;
using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

/// <summary>
/// Watches monoliths for a Vaal Orb and writes one corruptions.csv row per corrupted monolith: the essences before and
/// after, and the outcomes that best explain the change.
///
/// "Before" is the last uncorrupted reading that held for SteadyReadMs, or at once when num_essences changes on an
/// uncorrupted monolith (an Exalted Orb); "after" the first corrupted reading that held for SteadyReadMs, or at once
/// when it differs from "before" and the label shows it too. If the Vaal freed the monster instead, the monolith loses it: the released monster is the same entity, and the
/// essences it carries are the "after". A plain open, or a monolith released with one next to it, isn't logged.
/// </summary>
internal sealed class CorruptionTracker(LogFiles logs, Action<string> logError)
{
    // The label can take a few frames to rebuild after a Vaal Orb; a reading counts only once it has held this long.
    public const long SteadyReadMs = 1000;

    // The essence mods may show up on a released monster a moment after it leaves the monolith.
    private const long EssenceModWaitMs = 3000;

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

    public void Clear() => _tracked.Clear();

    /// <summary>Lines to show over the monolith, when its corruption couldn't be explained.</summary>
    public string[] NoticeFor(long id) => _tracked.TryGetValue(id, out var t) ? t.Notice : null;

    /// <summary>The monolith's "before" is taken, or once it is corrupted, its "after": using an orb or opening it loses nothing.</summary>
    public bool HasReading(long id, bool isCorrupted)
        => _tracked.TryGetValue(id, out var t) && (t.Done || (t.Before != null) != isCorrupted);

    /// <summary>Every tracked monolith with its last reading, for the debug scan.</summary>
    public IEnumerable<(EssenceMonolith Monolith, Essence[] Reading)> Monoliths
        => _tracked.Values.Where(t => t.Monolith != null).Select(t => (t.Monolith, t.Reading ?? []));

    public void Track(EssenceMonolith monolith, Essence[] essences, bool isCorrupted, bool labelAgrees, AtlasSetup atlas)
    {
        if (!_tracked.TryGetValue(monolith.Id, out var t))
            _tracked[monolith.Id] = t = new Tracked();
        t.Monolith = monolith;
        if (t.Done)
            return;

        var now = Environment.TickCount64;

        // An Exalted Orb changes num_essences without corrupting: take the new list as "before" at once, so a Vaal Orb
        // right after it compares against the exalted essences.
        if (!isCorrupted && monolith.NumEssences is { } count && count > 0 && count == essences.Length
            && (t.Before == null || t.Before.Essences.Length != count))
        {
            t.Before = new CorruptionSnapshot(essences, atlas, monolith.ExaltedCount);
            t.Reading = essences;
            t.ReadingCorrupted = false;
            t.ReadingSince = now;
            return;
        }

        if (t.Reading == null || t.ReadingCorrupted != isCorrupted || !t.Reading.SequenceEqual(essences))
        {
            t.Reading = essences;
            t.ReadingCorrupted = isCorrupted;
            t.ReadingSince = now;
        }

        var confirmed = isCorrupted && labelAgrees && t.Before != null && !t.Before.Essences.SequenceEqual(essences);
        if (now - t.ReadingSince < (confirmed ? 0 : SteadyReadMs) || essences.Length == 0)
            return;

        if (!isCorrupted)
        {
            t.Before = new CorruptionSnapshot(essences, atlas, monolith.ExaltedCount);
            return;
        }

        t.Done = true;
        if (t.Before == null)
            return;

        var guess = CorruptionGuess.Find(t.Before.Essences, essences);
        if (guess.Outcomes < 0)
        {
            t.Notice =
            [
                "Corruption guess: none",
                $"Before: {string.Join(", ", t.Before.Essences.AsEnumerable())}",
                $"After: {string.Join(", ", essences.AsEnumerable())}",
            ];
        }

        logs.AppendCsvRow(CorruptionLog.CsvRow(t.Before, essences, guess, DateTime.Now));
    }

    /// <summary>Logs a Freed row for each tracked monolith whose monster a Vaal Orb released.</summary>
    public void CheckReleased()
    {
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
        var before = t.Before.Essences;
        if (essences is { Length: > 0 } && t.Monolith.IsCorrupted == true)
            logs.AppendCsvRow(CorruptionLog.CsvRow(t.Before, essences, CorruptionGuess.Find(before, essences), DateTime.Now, freed: true));
    }

    /// <summary>The same essences, in any order.</summary>
    public static bool SameEssences(IEnumerable<Essence> a, IEnumerable<Essence> b)
        => a.Select(e => e.BaseName).Order(StringComparer.Ordinal).SequenceEqual(b.Select(e => e.BaseName).Order(StringComparer.Ordinal));
}
