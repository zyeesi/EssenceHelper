using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Graphics = ExileCore2.Graphics;
using RectangleF = ExileCore2.Shared.RectangleF;
using Vector2 = System.Numerics.Vector2;

namespace EssenceHelper;

/// <summary>Draws the monolith prices, the corruption advice and the released monster window.</summary>
internal sealed class OverlayRenderer(Graphics graphics, EssenceHelperSettings settings, EssenceIcons icons, OverlayBlock priceBlock,
    OverlayBlock hiddenBlock)
{
    // Text stays at scale 1 except the headline: MeasureText is off for scaled text, so anything laid out next to other
    // text (names, icons, prices) must use scale 1.
    private const float TextScale = 1f;
    private const float HeadlineTextScale = 1.5f;
    private const float PanelPadding = 6;
    private const float LabelValueGap = 10;
    private const float ColumnGap = 28;
    private const float LineGap = 4;
    private const float ReleasedTopMargin = 10;

    // Icon size: at most this share of the row, and at most this many times the text height. Gap: between name, icon
    // and price.
    private const float IconRowFraction = 0.8f;
    private const float IconTextFraction = 1.6f;
    private const float IconGap = 6;

    // The label's essence text colour, if it can't be read from the label.
    private static readonly Color DefaultNameColor = Color.FromArgb(255, 136, 136, 255);

    // Read once per frame, so that one frame doesn't mix both.
    private bool _showPrices;

    private DisplaySettings Display => settings.Display;

    public void Draw(IReadOnlyList<MonolithView> monoliths, IReadOnlyList<ReleasedMonsterView> released, RectangleF region)
    {
        _showPrices = priceBlock.Shows(settings.Price.DisplayPrices);
        var showHidden = hiddenBlock.Shows(Display.ShowHiddenEssences);
        foreach (var monolith in monoliths)
        {
            foreach (var essence in monolith.Essences)
                DrawPrice(essence, region);
            if (showHidden)
                DrawHidden(monolith, region);

            if (monolith.Corruption is { } decision)
            {
                DrawAdvice(monolith, decision, region);
                if (Display.ShowCorruptionSummary)
                    DrawBreakdown(monolith, decision, region);
                else if (Display.ShowAdvice && monolith.Warnings.Count > 0)
                    DrawNotice(monolith.TitleRect, new Notice([.. monolith.Warnings]), region);
            }
            else if (monolith.UnreadHidden > 0 && !monolith.IsCorrupted)
                DrawNotice(monolith.TitleRect, new Notice([$"Can't advise: {monolith.UnreadHidden} essences hidden"]), region);
            else if (monolith.Notice != null)
                DrawNotice(monolith.TitleRect, monolith.Notice, region);
        }

        if (released.Count > 0)
            DrawReleased(released, region);
    }

    // One box per released monster, side by side at the top centre of the screen: the monster's name, then one row per
    // essence with its name, icon and, unless prices are off, its price.
    private void DrawReleased(IReadOnlyList<ReleasedMonsterView> released, RectangleF region)
    {
        using (graphics.SetTextScale(TextScale))
        {
            var layouts = released.Select(monster =>
            {
                var title = graphics.MeasureText(monster.Name);
                var rows = monster.Essences
                    .Select(e => (Essence: e, Name: graphics.MeasureText(e.Name), PriceText: Format.Price(e.Price),
                        Price: _showPrices ? graphics.MeasureText(Format.Price(e.Price)) : Vector2.Zero))
                    .ToList();
                var textHeight = rows.Count > 0 ? rows.Max(r => r.Name.Y) : title.Y;
                var rowHeight = textHeight * 1.4f;
                var iconSize = rowHeight * IconRowFraction;
                var nameWidth = rows.Count > 0 ? rows.Max(r => r.Name.X) : 0;
                var priceWidth = rows.Count > 0 ? rows.Max(r => r.Price.X) : 0;
                var width = Math.Max(title.X, nameWidth + IconGap + iconSize + (_showPrices ? IconGap + priceWidth : 0)) + PanelPadding * 2;
                var height = PanelPadding * 2 + title.Y + LineGap + rowHeight * rows.Count;
                return (Monster: monster, Title: title, Rows: rows, RowHeight: rowHeight, IconSize: iconSize, NameWidth: nameWidth,
                    Size: new Vector2(width, height));
            }).ToList();

            var total = layouts.Sum(l => l.Size.X) + ColumnGap * (layouts.Count - 1);
            var x = region.Center.X - total / 2;
            var top = region.Top + ReleasedTopMargin;
            foreach (var l in layouts)
            {
                var box = new RectangleF(x, top, l.Size.X, l.Size.Y);
                x += l.Size.X + ColumnGap;
                if (!IsInside(region, box))
                    continue;

                FillBox(box);
                graphics.DrawText(l.Monster.Name, new Vector2(box.Center.X - l.Title.X / 2, box.Top + PanelPadding), Display.PriceTextColor);

                var y = box.Top + PanelPadding + l.Title.Y + LineGap;
                foreach (var row in l.Rows)
                {
                    var centerY = y + l.RowHeight / 2;
                    var left = box.Left + PanelPadding;
                    graphics.DrawText(row.Essence.Name, new Vector2(left, centerY - row.Name.Y / 2), DefaultNameColor);

                    var iconLeft = left + l.NameWidth + IconGap;
                    if (icons.Texture(graphics, row.Essence.Name) is { } texture)
                        graphics.DrawImage(texture, new RectangleF(iconLeft, centerY - l.IconSize / 2, l.IconSize, l.IconSize));

                    if (_showPrices)
                        graphics.DrawText(row.PriceText, new Vector2(iconLeft + l.IconSize + IconGap, centerY - row.Price.Y / 2),
                            PriceColor(row.Essence.Price));
                    y += l.RowHeight;
                }
            }
        }
    }

    // Lines in a box just above the name bar; the first in the loss colour when it's a problem.
    private void DrawNotice(RectangleF titleRect, Notice notice, RectangleF region)
    {
        var lines = notice.Lines;
        using (graphics.SetTextScale(TextScale))
        {
            var sizes = lines.Select(l => graphics.MeasureText(l)).ToArray();
            var block = new Vector2(sizes.Max(s => s.X), sizes.Sum(s => s.Y));
            var height = block.Y + PanelPadding * 2;
            var box = GrowToFit(new RectangleF(titleRect.Left, titleRect.Top - height, titleRect.Width, height), block);
            if (!IsInside(region, box))
                return;

            FillBox(box);
            var y = box.Center.Y - block.Y / 2;
            for (var i = 0; i < lines.Length; i++)
            {
                graphics.DrawText(lines[i], new Vector2(box.Left + PanelPadding, y),
                    i == 0 && notice.IsProblem ? Display.LossColor : Display.PriceTextColor);
                y += sizes[i].Y;
            }
        }
    }

    // "price -> upgrade price" just right of the essence's line, unless prices are off.
    private void DrawPrice(PricedEssence essence, RectangleF region)
    {
        if (!_showPrices)
            return;

        var priceText = Format.Price(essence.Price);
        var upgradeText = essence.UpgradePrice is { } up ? $" -> {Format.Number(up, 2)}"
            : essence.UpgradeRange is { } range ? $" -> ({Format.Number(range.Min, 2)}-{Format.Number(range.Max, 2)})"
            : null;
        var upgradeColor = PriceColor(essence.UpgradePrice ?? essence.UpgradeRange?.Max);

        using (graphics.SetTextScale(TextScale))
        {
            var priceSize = graphics.MeasureText(priceText);
            var upgradeSize = upgradeText != null ? graphics.MeasureText(upgradeText) : Vector2.Zero;
            var height = Math.Max(priceSize.Y, upgradeSize.Y);
            var textPos = new Vector2(essence.Rect.Right + 4, essence.Rect.Center.Y - height / 2);
            var textRect = new RectangleF(textPos.X, textPos.Y, priceSize.X + upgradeSize.X, height);
            if (!IsInside(region, textRect))
                return;

            graphics.DrawBox(textPos, textPos + new Vector2(priceSize.X + upgradeSize.X, height), Display.PriceBackgroundColor);
            graphics.DrawText(priceText, textPos, PriceColor(essence.Price));
            if (upgradeText != null)
                graphics.DrawText(upgradeText, textPos + new Vector2(priceSize.X, 0), upgradeColor);
        }
    }

    // Covers "...and N other Essences" with a box listing the hidden essences, one per row starting on that line (or
    // under the last essence), laid out like the label's own lines: name in the label's colour, icon, then the price.
    private void DrawHidden(MonolithView monolith, RectangleF region)
    {
        if (monolith.Hidden.Count == 0)
            return;

        RectangleF anchor;
        if (monolith.Label.HiddenLine is { } line)
            anchor = line;
        else if (monolith.Essences.Count > 0)
            anchor = monolith.Essences[^1].Rect with { Y = monolith.Essences[^1].Rect.Bottom };
        else
            return;

        // Rows as tall as the label's own lines. The names stay at the normal text scale: scaled text measures wider or
        // narrower than it draws, which put the icon on top of the name.
        var lineHeight = monolith.Essences.Count > 0 ? monolith.Essences[0].Rect.Height : anchor.Height;
        var rows = new List<(PricedEssence Essence, RectangleF Line)>();
        using (graphics.SetTextScale(TextScale))
        {
            var sizes = monolith.Hidden.Select(e => graphics.MeasureText(e.Name)).ToArray();
            var textHeight = sizes.Max(s => s.Y);
            var rowHeight = Math.Max(Math.Max(anchor.Height, lineHeight), textHeight);
            var iconSize = Math.Min(rowHeight * IconRowFraction, textHeight * IconTextFraction);
            var lineWidths = sizes.Select(s => s.X + IconGap + iconSize).ToArray();
            var width = Math.Max(anchor.Width, lineWidths.Max() + PanelPadding * 2);
            var box = new RectangleF(anchor.Center.X - width / 2, anchor.Top, width, rowHeight * monolith.Hidden.Count);
            if (!IsInside(region, box))
                return;

            graphics.DrawBox(new Vector2(box.Left, box.Top), new Vector2(box.Right, box.Bottom),
                Color.FromArgb(Math.Clamp(Display.HiddenEssencesOpacity.Value, 0, 255), Display.PanelBackgroundColor.Value));
            for (var i = 0; i < monolith.Hidden.Count; i++)
            {
                var essence = monolith.Hidden[i];
                var rowCenterY = box.Top + rowHeight * (i + 0.5f);
                var left = box.Center.X - lineWidths[i] / 2;
                graphics.DrawText(essence.Name, new Vector2(left, rowCenterY - sizes[i].Y / 2), monolith.NameColor ?? DefaultNameColor);

                var icon = new RectangleF(left + sizes[i].X + IconGap, rowCenterY - iconSize / 2, iconSize, iconSize);
                if (icons.Texture(graphics, essence.Name) is { } texture)
                    graphics.DrawImage(texture, icon);

                rows.Add((essence, new RectangleF(left, rowCenterY - rowHeight / 2, lineWidths[i], rowHeight)));
            }
        }

        foreach (var (essence, rowLine) in rows)
            DrawPrice(essence with { Rect = rowLine }, region);
    }

    // The advised step (or SKIP) over the monolith's name bar, unless advice is off; instead of it, the warning when the
    // Atlas passives weren't all read.
    private void DrawAdvice(MonolithView monolith, CorruptionDecision decision, RectangleF region)
    {
        var warning = settings.Corruption.WarnAtlasNotRead && monolith.Atlas.NotFound ? CorruptionAdvice.AtlasNotFound : null;
        var headline = warning ?? (Display.ShowAdvice ? monolith.MissingOrb ?? decision.Headline : null);
        if (headline == null)
            return;

        using (graphics.SetTextScale(warning != null ? TextScale : HeadlineTextScale))
        {
            var size = graphics.MeasureText(headline);
            var box = GrowToFit(monolith.TitleRect, size);
            if (!IsInside(region, box))
                return;

            FillBox(box);
            graphics.DrawText(headline, box.Center - size / 2, warning == null && decision.Go ? Display.ProfitColor : Display.LossColor);
        }
    }

    // The numbers behind the advice, in a two-column table above the name bar, under the reason and the warnings.
    private void DrawBreakdown(MonolithView monolith, CorruptionDecision decision, RectangleF region)
    {
        var r = decision.Result;
        Color text = Display.PriceTextColor, profit = Display.ProfitColor, loss = Display.LossColor, label = Display.PanelLabelColor;
        var cost = ("Cost", Format.Exalted(r.Cost), text);
        var rows = new (string Label, string Value, Color Color)[][]
        {
            [
                ("Current value", Format.Exalted(r.CurrentValue), text),
                ("Expected value", Format.Exalted(r.ExpectedValue), text),
            ],
            [
                cost,
                ("Expected profit", Format.SignedExalted(r.ExpectedProfit), r.ExpectedProfit > 0 ? profit : loss),
            ],
            [
                ("Chance to profit", Format.Percent(r.WinChance), profit),
                ("Chance to lose", Format.Percent(r.LossChance), loss),
            ],
            [
                ("Average win", r.WinChance > 1e-9 ? Format.SignedExalted(r.AverageWin) : "-", profit),
                ("Average loss", r.LossChance > 1e-9 ? Format.SignedExalted(r.AverageLoss) : "-", loss),
            ],
            [
                ("Chance to upgrade", Format.Percent(r.UpgradeChance), text),
                ("Corrupted Lattices", monolith.Atlas.LatticeText, text),
            ],
            [
                ("Extra corruption", Format.Percent(monolith.Atlas.ExtraCorruptionChance), text),
                ("Added Perfect", Format.Percent(monolith.Atlas.Rules.AddedEssence.PerfectChance), text),
            ],
        };

        using (graphics.SetTextScale(TextScale))
        {
            var widths = new float[4];
            var rowHeight = 0f;
            foreach (var row in rows)
            {
                for (var i = 0; i < row.Length; i++)
                {
                    var labelSize = graphics.MeasureText(row[i].Label);
                    var valueSize = graphics.MeasureText(row[i].Value);
                    widths[i * 2] = Math.Max(widths[i * 2], labelSize.X);
                    widths[i * 2 + 1] = Math.Max(widths[i * 2 + 1], valueSize.X);
                    rowHeight = Math.Max(rowHeight, Math.Max(labelSize.Y, valueSize.Y));
                }
            }

            var tableWidth = widths.Sum() + LabelValueGap * 2 + ColumnGap;
            var lines = monolith.Warnings.Select(w => (Text: w, Color: loss)).ToList();
            if (decision.Reason != null)
                lines.Insert(0, (decision.Reason, label));
            var lineSizes = lines.Select(l => graphics.MeasureText(l.Text)).ToList();
            var blockSize = new Vector2(Math.Max(tableWidth, lineSizes.Select(s => s.X).DefaultIfEmpty().Max()),
                lineSizes.Sum(s => s.Y + LineGap) + rows.Length * rowHeight);

            var height = blockSize.Y + PanelPadding * 2;
            var area = new RectangleF(monolith.TitleRect.Left, monolith.TitleRect.Top - height, monolith.TitleRect.Width, height);
            var box = GrowToFit(area, blockSize);
            if (!IsInside(region, box))
                return;

            FillBox(box);
            var y = box.Center.Y - blockSize.Y / 2;
            for (var i = 0; i < lines.Count; i++)
            {
                graphics.DrawText(lines[i].Text, new Vector2(box.Center.X - lineSizes[i].X / 2, y), lines[i].Color);
                y += lineSizes[i].Y + LineGap;
            }

            var tableLeft = box.Center.X - tableWidth / 2;
            foreach (var row in rows)
            {
                var x = tableLeft;
                for (var i = 0; i < row.Length; i++)
                {
                    graphics.DrawText(row[i].Label, new Vector2(x, y), label);
                    x += widths[i * 2] + LabelValueGap;
                    graphics.DrawText(row[i].Value, new Vector2(x, y), row[i].Color);
                    x += widths[i * 2 + 1] + ColumnGap;
                }

                y += rowHeight;
            }
        }
    }

    private static RectangleF GrowToFit(RectangleF area, Vector2 content)
    {
        var width = Math.Max(area.Width, content.X + PanelPadding * 2);
        var height = Math.Max(area.Height, content.Y + PanelPadding * 2);
        var center = area.Center;
        return new RectangleF(center.X - width / 2, center.Y - height / 2, width, height);
    }

    private void FillBox(RectangleF box)
        => graphics.DrawBox(new Vector2(box.Left, box.Top), new Vector2(box.Right, box.Bottom), Display.PanelBackgroundColor);

    private Color PriceColor(double? price)
        => price >= Display.ValuableThreshold.Value ? Display.ValuablePriceColor : Display.PriceTextColor;

    private static bool IsInside(RectangleF region, RectangleF rect)
        => rect.Left >= region.Left && rect.Right <= region.Right && rect.Top >= region.Top && rect.Bottom <= region.Bottom;
}
