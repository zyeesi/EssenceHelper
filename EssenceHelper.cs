using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ExileCore2;
using RectangleF = ExileCore2.Shared.RectangleF;
using Vector2 = System.Numerics.Vector2;

namespace EssenceHelper;

/// <summary>
/// Each tick, reads every essence monolith label on screen, prices its essences and advises on corrupting or exalting it;
/// Render draws the result.
/// </summary>
public class EssenceHelper : BaseSettingsPlugin<EssenceHelperSettings>
{
    private NinjaPrices _prices;
    private LogFiles _logs;
    private AtlasPassivesMenu _atlas;
    private PlayerInventory _inventory;
    private CorruptionAdvisor _advisor;
    private CorruptionTracker _tracker;
    private ReleasedMonsters _released;
    private readonly EssenceActions _actions = new();
    private readonly OverlayBlock _priceBlock = new();
    private readonly OverlayBlock _hiddenBlock = new();
    private EssenceBridge _bridge;
    private OverlayRenderer _renderer;

    // The monoliths in this area whose monster is out. Remembered, because the monster can be gone before the label is.
    private readonly HashSet<long> _releasedMonoliths = [];

    private readonly List<MonolithView> _monoliths = [];
    private List<ReleasedMonsterView> _releasedViews = [];

    public override bool Initialise()
    {
        void Error(string message) => LogError($"{Name}: {message}");

        _prices = new NinjaPrices(GameController, Error);
        _logs = new LogFiles(Path.Combine(ConfigDirectory, "Logs"), Error);
        _atlas = new AtlasPassivesMenu(GameController, Settings.Corruption);
        _inventory = new PlayerInventory(GameController);
        _advisor = new CorruptionAdvisor(_prices, Settings, _logs, Error);
        _tracker = new CorruptionTracker(_logs, Error);
        _released = new ReleasedMonsters(GameController, message => LogMessage($"{Name}: {message}"));
        var icons = new EssenceIcons(Path.Combine(ConfigDirectory, "Icons"),
            Path.GetFullPath(Path.Combine(DirectoryFullName, "..", "..", "Temp", "NinjaPricer", "poescoutdata")), Error);
        _renderer = new OverlayRenderer(Graphics, Settings, icons, _priceBlock, _hiddenBlock);
        _bridge = new EssenceBridge(_actions, _inventory, _prices, Settings, Latency, _priceBlock, _hiddenBlock);
        _bridge.Register(GameController.PluginBridge);

        Settings.Price.PricesToggle.DrawDelegate = () => BlockableToggle.Draw("Display prices",
            "Shows the price of every essence: on the label, in the hidden essences list and for released monsters",
            Settings.Price.DisplayPrices, _priceBlock);
        Settings.Display.HiddenEssencesToggle.DrawDelegate = () => BlockableToggle.Draw("Show hidden essences",
            "The label lists 4 essences, then \"...and N other Essences\". This draws the other essences over that line",
            Settings.Display.ShowHiddenEssences, _hiddenBlock);

        Settings.Debug.OpenLogFolder.OnPressed += () =>
        {
            Directory.CreateDirectory(_logs.Directory);
            Process.Start("explorer.exe", _logs.Directory);
        };
        Settings.Debug.FindReleasedMonsters.OnPressed += () => _released.FindNearby();
        Settings.Debug.WriteLog.OnValueChanged += (_, _) => _advisor.ClearLogged();
        Settings.Debug.WriteCorruptionLog.OnValueChanged += (_, _) => _tracker.Clear();

        var risk = Settings.Corruption.Risk;
        risk.SetListValues([CorruptionSettings.RiskExpectedValue, CorruptionSettings.RiskWinChance, CorruptionSettings.RiskLimitLoss]);
        if (!risk.Values.Contains(risk.Value))
            risk.Value = CorruptionSettings.RiskExpectedValue;

        return true;
    }

    public override void AreaChange(AreaInstance area)
    {
        _atlas.RequestRead();
        _prices.Clear();
        _advisor.Clear();
        _tracker.Clear();
        _released.Clear();
        _releasedViews = [];
        _releasedMonoliths.Clear();
        _actions.Clear();
    }

    public override void Tick()
    {
        _monoliths.Clear();
        var atlas = _atlas.Update();
        _inventory.Refresh();
        _actions.Ticked(Environment.TickCount64);

        if (Settings.Debug.WriteCorruptionLog)
            _tracker.CheckReleased();
        if (_released.Update(Settings.Display.ShowReleasedEssences))
        {
            _releasedViews = _released.Released
                .Select(m => new ReleasedMonsterView(m.Name, (m.Essences ?? []).Select(e => Priced(e, default, false)).ToList()))
                .ToList();
        }

        foreach (var labelOnGround in GameController?.IngameState?.IngameUi?.ItemsOnGroundLabelsVisible ?? [])
        {
            if (!EssenceMonolith.Is(labelOnGround?.ItemOnGround) || MonolithLabel.Read(labelOnGround.Label) is not { } label)
                continue;

            var monolith = new EssenceMonolith(labelOnGround.ItemOnGround, GameController);
            if (IsReleased(monolith))
            {
                _actions.Released(monolith.Id);
                continue;
            }

            _monoliths.Add(View(monolith, label, atlas));

            if (Settings.Display.ShowReleasedEssences && monolith.SealedMonsterId is var monsterId and not 0)
                _released.Watch(monolith, monsterId);
        }
    }

    private bool IsReleased(EssenceMonolith monolith)
    {
        switch (monolith.IsReleased)
        {
            case true:
                _releasedMonoliths.Add(monolith.Id);
                break;
            case false:
                _releasedMonoliths.Remove(monolith.Id);
                break;
        }

        return _releasedMonoliths.Contains(monolith.Id);
    }

    private MonolithView View(EssenceMonolith monolith, MonolithLabel label, AtlasSetup atlas)
    {
        // Read once: the advice and what it is based on must be from the same moment.
        // Unreadable counts as corrupted: no advice is better than advice on a corrupted monolith.
        var states = monolith.ReadStates();
        var isCorrupted = states.IsCorrupted ?? true;
        var shown = label.Lines.Select(l => Priced(l.Essence, l.Rect, !isCorrupted)).ToList();

        // Memory has the full list, in label order; the label shows at most 4 of them.
        var hidden = new List<PricedEssence>();
        Essence[] essences;
        var unreadHidden = 0;
        var fromMemory = monolith.Essences;
        if (fromMemory != null)
        {
            var onLabel = label.Lines.Select(l => l.Essence).ToList();
            hidden.AddRange(fromMemory.Where(e => !onLabel.Remove(e)).Select(e => Priced(e, default, !isCorrupted)));
            essences = fromMemory;
        }
        else
        {
            essences = label.Lines.Select(l => l.Essence).ToArray();
            unreadHidden = label.HiddenCount;
        }

        CorruptionDecision? corruption = null;
        bool recalculating = false, slow = false;
        string[] unpriced = null;
        if (!isCorrupted && unreadHidden == 0 && essences.Length > 0 && CorruptionModel.IsSupported(essences))
        {
            var exalts = UsableExalts(states, atlas);
            unpriced = _advisor.Unpriced(essences, atlas, exalts);
            if (unpriced.Length == 0)
                corruption = _advisor.Advise(essences, atlas, exalts, out recalculating, out slow);
        }

        var warnings = new List<string>();
        if (corruption != null)
        {
            if (slow)
                warnings.Add(CorruptionAdvice.Recalculating);
            if (_advisor.LeftOut() is { } leftOut)
                warnings.Add(leftOut);
        }

        var notice = !isCorrupted ? NoAdvice(essences, unpriced, slow)
            : _tracker.NoticeFor(monolith.Id) is { } lines ? new Notice(lines)
            : null;
        var view = new MonolithView(monolith.Id, label, shown, hidden, unreadHidden, isCorrupted, corruption, atlas, notice, essences,
            corruption is { Go: true } d ? CorruptionAdvice.MissingOrb(d.Result.Step, _inventory.ExaltedOrbs, _inventory.VaalOrbs) : null,
            recalculating, warnings);
        var settled = _bridge.Update(monolith, view, states, fromMemory, unpriced);

        // Only a readable state counts here: a monolith whose state went away (released, unloaded) wasn't Vaaled.
        if (Settings.Debug.WriteCorruptionLog && unreadHidden == 0 && states.IsCorrupted is { } vaaled)
            _tracker.Track(monolith, essences, vaaled, states.ExaltedCount, settled, atlas);
        return view;
    }

    // Why a monolith that isn't corrupted has no advice; null when it has, or gets it in a moment.
    private Notice NoAdvice(Essence[] essences, string[] unpriced, bool slow)
    {
        var showsAdvice = Settings.Display.ShowAdvice || Settings.Display.ShowCorruptionSummary;
        if (!_prices.Available)
            return showsAdvice || Settings.Price.DisplayPrices ? new Notice([CorruptionAdvice.NoNinjaPricer]) : null;
        if (!_prices.HasEssencePrices)
            return showsAdvice || Settings.Price.DisplayPrices ? new Notice([CorruptionAdvice.NoPricesYet]) : null;
        if (!showsAdvice)
            return null;
        if (!CorruptionModel.IsSupported(essences))
            return new Notice([CorruptionAdvice.NotWorthAnOrb], IsProblem: false);
        if (unpriced is { Length: > 0 })
            return new Notice(["Can't advise, no price for:", .. unpriced]);
        return slow ? new Notice([CorruptionAdvice.Calculating], IsProblem: false) : null;
    }

    // The round trip to the server in ms.
    private int? Latency()
    {
        try
        {
            return GameController.IngameState?.ServerData?.Latency;
        }
        catch
        {
            return null;
        }
    }

    // How many Exalted Orbs the advice can use: what the monolith can still take, and unless they are always suggested, no
    // more than the player carries.
    private int UsableExalts(MonolithStates states, AtlasSetup atlas)
    {
        if (Settings.Corruption.CorruptOnly)
            return 0;
        var left = states.ExaltsLeft(atlas.ExaltLimit);
        return left == 0 || Settings.Corruption.AlwaysSuggestExalts ? left : Math.Min(left, _inventory.ExaltedOrbs ?? 0);
    }

    private PricedEssence Priced(Essence essence, RectangleF rect, bool showUpgrade)
        => PricedEssence.Create(essence, rect, _prices, Settings.Price, showUpgrade);

    public override void Render()
    {
        if (_monoliths.Count == 0 && _releasedViews.Count == 0)
            return;

        var ingameUi = GameController.Game.IngameState.IngameUi;
        if (!Settings.Display.IgnoreFullscreenPanels && ingameUi.FullscreenPanels.Any(x => x.IsVisible))
            return;
        if (!Settings.Display.IgnoreLargePanels && ingameUi.LargePanels.Any(x => x.IsVisible))
            return;

        var region = GameController.Window.GetWindowRectangle() with { Location = Vector2.Zero };
        if (!Settings.Display.DisableDrawRegionLimiting)
        {
            if (ingameUi.OpenRightPanel.IsVisible)
                region.Right = ingameUi.OpenRightPanel.GetClientRectCache.Left;
            if (ingameUi.OpenLeftPanel.IsVisible)
                region.Left = ingameUi.OpenLeftPanel.GetClientRectCache.Right;
        }

        _renderer.Draw(_monoliths, _releasedViews, region);
    }
}
