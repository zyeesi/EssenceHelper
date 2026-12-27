using System;
using System.Collections.Generic;
using System.Linq;

namespace EssenceHelper;

/// <summary>
/// Other plugins' requests to hide a part of the overlay. A request runs out by itself unless it is repeated, so that part
/// comes back when the plugin that hid it is turned off, removed or crashes. The saved settings never change.
/// </summary>
internal sealed class OverlayBlock
{
    /// <summary>How long a request lasts when the other plugin doesn't say.</summary>
    public const int DefaultHoldMs = 2000;

    private readonly object _lock = new();
    private readonly Dictionary<string, long> _until = new(StringComparer.Ordinal);

    /// <param name="plugin">The name to show in the settings.</param>
    /// <param name="holdMs">Null for the default; 0 ends the plugin's request now.</param>
    public void Request(string plugin, int? holdMs, long now)
    {
        if (string.IsNullOrWhiteSpace(plugin))
            return;

        lock (_lock)
        {
            if ((holdMs ?? DefaultHoldMs) is > 0 and var hold)
                _until[plugin] = now + hold;
            else
                _until.Remove(plugin);
        }
    }

    /// <summary>The plugins hiding it now; null when there are none.</summary>
    public string By(long now)
    {
        lock (_lock)
        {
            if (_until.Count == 0)
                return null;
            var names = _until.Where(p => now < p.Value).Select(p => p.Key).Order(StringComparer.Ordinal).ToArray();
            return names.Length > 0 ? string.Join(", ", names) : null;
        }
    }

    /// <summary>Whether to draw it: turned on in the settings, and not hidden by another plugin.</summary>
    public bool Shows(bool setting) => setting && By(Environment.TickCount64) == null;
}
