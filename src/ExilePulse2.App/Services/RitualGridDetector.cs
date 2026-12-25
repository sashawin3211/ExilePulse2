using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ExilePulse2.Core.Models;

namespace ExilePulse2.App.Services;

public sealed record RitualGridDetection(
    bool IsPresent,
    double GridLeftPx,
    double GridTopPx,
    double CellSizePx,
    double SnrX,
    bool[,] Occupied,
    Rectangle GridBoundsPx,
    Rectangle RerollButtonBoundsPx)
{
    public const int Columns = 12;
    public const int Rows = 10;

    public static RitualGridDetection Empty { get; } = new(
        false,
        0,
        0,
        0,
        0,
        new bool[Rows, Columns],
        Rectangle.Empty,
        Rectangle.Empty);

    public int OccupiedCellCount
    {
        get
        {
            var count = 0;
            for (var r = 0; r < Rows; r++)
                for (var c = 0; c < Columns; c++)
                    if (Occupied[r, c])
                        count++;
            return count;
        }
    }

    public Point GetCellCenterClientPx(int col, int row) => new(
        (int)Math.Round(GridLeftPx + (col + 0.5) * CellSizePx),
        (int)Math.Round(GridTopPx + (row + 0.5) * CellSizePx));
}

public readonly record struct ItemSlotFootprint(int MinCols, int MinRows, int MaxCols, int MaxRows)
{
    public bool IsFixed => MinCols == MaxCols && MinRows == MaxRows;
}

public static class RitualGridDetector
{
    // Measured PoE 2 reference layout constants normalized to 1440px client height.
    // PoE 2 scales all interface panels purely by client height H (up to 2.4:1 aspect ratio, centered beyond 2.4:1).
    public const double ReferenceHeight = 1440.0;
    public const double ReferenceCellPx = 70.18;
    public const double ReferenceGridTopKeyboardMouse = 356.0;
    public const double ReferenceGridTopController = 411.0;
    public const double MaxActiveAspectRatio = 2.4;
    public const double MinimumGridSnrX = 2.25;

    public static RitualGridDetection Detect(Bitmap clientBitmap)
    {
        if (clientBitmap == null || clientBitmap.Width < 640 || clientBitmap.Height < 360)
            return RitualGridDetection.Empty;

        var w = clientBitmap.Width;
        var h = clientBitmap.Height;
        var scale = h / ReferenceHeight;
        var cellEst = ReferenceCellPx * scale;
        if (cellEst < 14.0)
            return RitualGridDetection.Empty;

        var rect = new Rectangle(0, 0, w, h);
        var bmpData = clientBitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var stride = Math.Abs(bmpData.Stride);
        var bytes = new byte[stride * h];
        try
        {
            Marshal.Copy(bmpData.Scan0, bytes, 0, bytes.Length);
        }
        finally
        {
            clientBitmap.UnlockBits(bmpData);
        }

        // PoE 2 centers a 2.4:1 viewport on super-ultrawide (32:9) monitors; Favours sits in the left/center-left 65% of that active frame.
        var activeW = Math.Min(w, (int)Math.Round(h * MaxActiveAspectRatio));
        var activeLeft = (w - activeW) / 2;
        var xMin = Math.Max(4, activeLeft);
        var xMax = Math.Min(w - 4, activeLeft + (int)Math.Round(activeW * 0.66));

        var yBand0 = Math.Max(4, (int)Math.Round(ReferenceGridTopKeyboardMouse * scale));
        var yBand1 = Math.Min(h - 4, (int)Math.Round((ReferenceGridTopKeyboardMouse + 10.0 * ReferenceCellPx) * scale));
        if (xMax - xMin < (int)(12.5 * cellEst) || yBand1 <= yBand0 + 40)
            return RitualGridDetection.Empty;

        // 1. Build 1D vertical edge profile across the Favours horizontal search band
        var colEdge = new double[xMax + 2];
        var yStep = h >= 1400 ? 2 : 1;
        for (var x = xMin; x <= xMax; x++)
        {
            var sum = 0.0;
            for (var y = yBand0; y < yBand1; y += yStep)
            {
                var i = y * stride + x * 4;
                var g1 = (bytes[i] + bytes[i + 1] + bytes[i + 2]) * (1.0 / 3.0);
                var g0 = (bytes[i - 4] + bytes[i - 3] + bytes[i - 2]) * (1.0 / 3.0);
                sum += Math.Abs(g1 - g0);
            }
            colEdge[x] = sum;
        }

        // 2. Comb-filter search for 13 vertical grid lines (12 columns) around cellEst ± 3.5%
        var bestXScore = -1.0;
        var bestX = xMin;
        var bestCell = cellEst;
        var cStep = Math.Max(0.05, cellEst * 0.0025);

        for (var c = cellEst * 0.965; c <= cellEst * 1.035; c += cStep)
        {
            var gridW = (int)Math.Ceiling(RitualGridDetection.Columns * c);
            var maxX0 = xMax - gridW - 2;
            for (var x0 = xMin; x0 <= maxX0; x0++)
            {
                var lineSum = 0.0;
                for (var k = 0; k <= RitualGridDetection.Columns; k++)
                {
                    var lx = (int)Math.Round(x0 + k * c);
                    var peak = colEdge[lx];
                    if (colEdge[lx - 1] > peak) peak = colEdge[lx - 1];
                    if (colEdge[lx + 1] > peak) peak = colEdge[lx + 1];
                    lineSum += peak;
                }

                if (lineSum > bestXScore)
                {
                    bestXScore = lineSum;
                    bestX = x0;
                    bestCell = c;
                }
            }
        }

        if (bestXScore <= 0)
            return RitualGridDetection.Empty;

        // Compute horizontal periodicity SNR: 13 grid border lines vs 12 mid-cell interiors
        var lineMean = bestXScore / (RitualGridDetection.Columns + 1.0);
        var midSum = 0.0;
        for (var k = 0; k < RitualGridDetection.Columns; k++)
        {
            var mx = Math.Clamp((int)Math.Round(bestX + (k + 0.5) * bestCell), xMin, xMax);
            midSum += colEdge[mx];
        }
        var midMean = Math.Max(1.0, midSum / RitualGridDetection.Columns);
        var snrX = lineMean / midMean;
        if (snrX < MinimumGridSnrX)
            return RitualGridDetection.Empty;

        // 3. Refine vertical origin around Keyboard/Mouse (356 @ 1440p) and Controller (411 @ 1440p),
        // guarding against +1 row downward shift into the orange Ritual candles at the bottom corners.
        var bestYScore = double.NegativeInfinity;
        var bestY = -1;
        var yRadius = Math.Max(4, (int)Math.Round(13.0 * scale));
        var gridWidthPx = (int)Math.Round(RitualGridDetection.Columns * bestCell);
        var gridHeightPx = (int)Math.Round(RitualGridDetection.Rows * bestCell);
        var xSampleStep = Math.Max(2, gridWidthPx / 140);

        foreach (var refTop in new[] { ReferenceGridTopKeyboardMouse, ReferenceGridTopController })
        {
            var yCenter = (int)Math.Round(refTop * scale);
            var yStart = Math.Max(4, yCenter - yRadius);
            var yEnd = Math.Min(h - gridHeightPx - 4, yCenter + yRadius);

            for (var y0 = yStart; y0 <= yEnd; y0++)
            {
                if (HasCandleFlameIntrusionInBottomRightCell(bytes, stride, w, h, bestX, y0, bestCell))
                    continue;

                var rowEdgeSum = 0.0;
                for (var r = 0; r <= RitualGridDetection.Rows; r++)
                {
                    var ly = Math.Clamp((int)Math.Round(y0 + r * bestCell), 1, h - 2);
                    var bestLine = 0.0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        var yy = Math.Clamp(ly + dy, 1, h - 2);
                        var diff = 0.0;
                        for (var x = bestX; x < bestX + gridWidthPx; x += xSampleStep)
                        {
                            var i1 = yy * stride + x * 4;
                            var i0 = (yy - 1) * stride + x * 4;
                            var lum1 = (bytes[i1] + bytes[i1 + 1] + bytes[i1 + 2]) * (1.0 / 3.0);
                            var lum0 = (bytes[i0] + bytes[i0 + 1] + bytes[i0 + 2]) * (1.0 / 3.0);
                            diff += Math.Abs(lum1 - lum0);
                        }
                        if (diff > bestLine)
                            bestLine = diff;
                    }
                    rowEdgeSum += bestLine;
                }

                if (rowEdgeSum > bestYScore)
                {
                    bestYScore = rowEdgeSum;
                    bestY = y0;
                }
            }
        }

        if (bestY < 0)
            return RitualGridDetection.Empty;

        // 4. Reject 12x12 Hideout Stash tabs: below Row 9 of a true 12x10 Favours window sits the Tribute bar + candles,
        // NOT two more rows of 12-column grid lines, AND a true Favours window has warm candle glow near its bottom corners.
        if (LooksLikeTwelveRowStashInsteadOfFavours(bytes, stride, w, h, bestX, bestY, bestCell))
            return RitualGridDetection.Empty;

        // 5. Build 10x12 cell occupancy map (immune to white mouse cursor on empty black cells)
        var occupied = new bool[RitualGridDetection.Rows, RitualGridDetection.Columns];
        var pixStep = bestCell >= 50.0 ? 2 : 1;

        for (var r = 0; r < RitualGridDetection.Rows; r++)
        {
            for (var c = 0; c < RitualGridDetection.Columns; c++)
            {
                var cx0 = Math.Clamp((int)Math.Round(bestX + c * bestCell + bestCell * 0.10), 0, w - 2);
                var cy0 = Math.Clamp((int)Math.Round(bestY + r * bestCell + bestCell * 0.10), 0, h - 2);
                var cw = Math.Max(4, (int)Math.Round(bestCell * 0.80));
                var cx1 = Math.Min(w, cx0 + cw);
                var cy1 = Math.Min(h, cy0 + cw);

                var itemGround = 0;
                var bright = 0;
                var total = 0;

                for (var yy = cy0; yy < cy1; yy += pixStep)
                {
                    var rowOff = yy * stride;
                    for (var xx = cx0; xx < cx1; xx += pixStep)
                    {
                        var idx = rowOff + xx * 4;
                        var b = bytes[idx];
                        var g = bytes[idx + 1];
                        var rv = bytes[idx + 2];
                        total++;

                        // Navy blue slot ground, red unmet-req slot ground, or emerald green hovered slot ground
                        if ((b > rv * 1.25 + 4 && b > g * 1.12 + 3) ||
                            (rv > b * 1.25 + 4 && rv > g * 1.25 + 4) ||
                            (g > rv * 1.25 + 4 && g > b * 1.25 + 4))
                        {
                            itemGround++;
                        }

                        var maxCh = b > g ? (b > rv ? b : rv) : (g > rv ? g : rv);
                        if (maxCh > 55)
                            bright++;
                    }
                }

                occupied[r, c] = total > 0 &&
                                 ((double)itemGround / total >= 0.10 ||
                                  (double)bright / total >= 0.22);
            }
        }

        var gridBounds = new Rectangle(bestX, bestY, gridWidthPx, gridHeightPx);
        var rerollBounds = new Rectangle(
            (int)Math.Round(bestX + 0.80 * bestCell),
            Math.Max(0, (int)Math.Round(bestY - 1.65 * bestCell)),
            (int)Math.Round(1.40 * bestCell),
            (int)Math.Round(1.40 * bestCell));

        return new RitualGridDetection(
            IsPresent: true,
            GridLeftPx: bestX,
            GridTopPx: bestY,
            CellSizePx: bestCell,
            SnrX: snrX,
            Occupied: occupied,
            GridBoundsPx: gridBounds,
            RerollButtonBoundsPx: rerollBounds);
    }

    private static bool HasCandleFlameIntrusionInBottomRightCell(
        byte[] bytes,
        int stride,
        int w,
        int h,
        int gridX,
        int gridY,
        double cell)
    {
        var x0 = Math.Clamp((int)Math.Round(gridX + 10.6 * cell), 0, w - 2);
        var x1 = Math.Clamp((int)Math.Round(gridX + 11.9 * cell), x0 + 1, w);
        var y0 = Math.Clamp((int)Math.Round(gridY + 9.2 * cell), 0, h - 2);
        var y1 = Math.Clamp((int)Math.Round(gridY + 9.9 * cell), y0 + 1, h);

        var warmFlame = 0;
        var total = 0;
        for (var y = y0; y < y1; y += 2)
        {
            var rowOff = y * stride;
            for (var x = x0; x < x1; x += 2)
            {
                var idx = rowOff + x * 4;
                var b = bytes[idx];
                var r = bytes[idx + 2];
                total++;
                if (r > 90 && r > b * 1.6)
                    warmFlame++;
            }
        }

        return total > 0 && (double)warmFlame / total > 0.08;
    }

    private static bool LooksLikeTwelveRowStashInsteadOfFavours(
        byte[] bytes,
        int stride,
        int w,
        int h,
        int gridX,
        int gridY,
        double cell)
    {
        var belowY0 = (int)Math.Round(gridY + 10.15 * cell);
        var belowY1 = (int)Math.Round(gridY + 11.80 * cell);
        if (belowY1 >= h - 4 || belowY0 >= belowY1)
            return false;

        // Check if 13 vertical grid lines continue strongly below row 9 AND there are NO warm Ritual candles at bottom-left/bottom-right
        var candleWarm = 0;
        var candleTotal = 0;
        foreach (var cxCenter in new[] { gridX - 0.15 * cell, gridX + 12.15 * cell })
        {
            var cx0 = Math.Clamp((int)Math.Round(cxCenter - 0.55 * cell), 0, w - 2);
            var cx1 = Math.Clamp((int)Math.Round(cxCenter + 0.55 * cell), cx0 + 1, w);
            var cy0 = Math.Clamp((int)Math.Round(gridY + 9.2 * cell), 0, h - 2);
            var cy1 = Math.Clamp((int)Math.Round(gridY + 10.7 * cell), cy0 + 1, h);

            for (var y = cy0; y < cy1; y += 2)
            {
                var rowOff = y * stride;
                for (var x = cx0; x < cx1; x += 2)
                {
                    var idx = rowOff + x * 4;
                    candleTotal++;
                    if (bytes[idx + 2] > 110 && bytes[idx + 1] > 45 && bytes[idx + 2] > bytes[idx] * 1.7)
                        candleWarm++;
                }
            }
        }

        if (candleTotal > 0 && (double)candleWarm / candleTotal >= 0.03)
            return false; // True Ritual candles present!

        // Otherwise check if 12-col vertical grid lines persist strongly in rows 10..11 (e.g. Gamble vendor / Stash)
        var lineSum = 0.0;
        var midSum = 0.0;
        for (var k = 0; k <= RitualGridDetection.Columns; k++)
        {
            var lx = Math.Clamp((int)Math.Round(gridX + k * cell), 2, w - 3);
            var best = 0.0;
            for (var dx = -1; dx <= 1; dx++)
            {
                var s = 0.0;
                for (var y = belowY0; y < belowY1; y += 2)
                {
                    var i = y * stride + (lx + dx) * 4;
                    var g1 = (bytes[i] + bytes[i + 1] + bytes[i + 2]) * (1.0 / 3.0);
                    var g0 = (bytes[i - 4] + bytes[i - 3] + bytes[i - 2]) * (1.0 / 3.0);
                    s += Math.Abs(g1 - g0);
                }
                if (s > best) best = s;
            }
            lineSum += best;
        }

        for (var k = 0; k < RitualGridDetection.Columns; k++)
        {
            var mx = Math.Clamp((int)Math.Round(gridX + (k + 0.5) * cell), 2, w - 3);
            var s = 0.0;
            for (var y = belowY0; y < belowY1; y += 2)
            {
                var i = y * stride + mx * 4;
                var g1 = (bytes[i] + bytes[i + 1] + bytes[i + 2]) * (1.0 / 3.0);
                var g0 = (bytes[i - 4] + bytes[i - 3] + bytes[i - 2]) * (1.0 / 3.0);
                s += Math.Abs(g1 - g0);
            }
            midSum += s;
        }

        var snrBelow = (lineSum / 13.0) / Math.Max(1.0, midSum / 12.0);
        return snrBelow >= 2.2;
    }

    public static ItemSlotFootprint GetItemFootprintBounds(ParsedPoe2Item item)
    {
        if (item.IsCurrencyOrExchange ||
            item.Rarity is Poe2ItemRarity.Currency or Poe2ItemRarity.Gem or Poe2ItemRarity.DivinationCard)
        {
            return new ItemSlotFootprint(1, 1, 1, 1);
        }

        var cls = (item.ItemClassRaw ?? string.Empty).Trim();
        var cat = (item.TradeCategory ?? string.Empty).Trim();

        // 1x1 accessories, jewels, charms, waystones, fragments, logbooks
        if (cat is "accessory.ring" or "accessory.amulet" or "jewel" or "map.waystone" or "map.fragment" or "map.logbook" ||
            ContainsAny(cls, "Ring", "Кольц", "Amulet", "Амулет", "Jewel", "Самоцвет", "Charm", "Оберег", "Omen", "Предзнаменован", "Waystone", "Путев", "Currency", "Валют", "Gem", "Камни", "Камень", "Logbook", "Журнал"))
        {
            return new ItemSlotFootprint(1, 1, 1, 1);
        }

        // 2x1 belts
        if (cat == "accessory.belt" || ContainsAny(cls, "Belt", "Пояс"))
            return new ItemSlotFootprint(2, 1, 2, 1);

        // 1x2 flasks & precursor tablets
        if (cat is "flask" or "map.tablet" || ContainsAny(cls, "Flask", "Флакон", "Tablet", "Плитк"))
            return new ItemSlotFootprint(1, 2, 1, 2);

        // 2x2 armour pieces, foci, bucklers
        if (cat is "armour.helmet" or "armour.gloves" or "armour.boots" or "armour.focus" or "armour.buckler" ||
            ContainsAny(cls, "Helmet", "Шлем", "Glove", "Перчатк", "Boot", "Обувь", "Сапог", "Foci", "Focus", "Фокус", "Buckler", "Баклер"))
        {
            return new ItemSlotFootprint(2, 2, 2, 2);
        }

        // 2x3 body armours
        if (cat == "armour.chest" || ContainsAny(cls, "Body Armour", "Нательн", "Доспех"))
            return new ItemSlotFootprint(2, 3, 2, 3);

        // 2x4 two-handed weapons, bows, crossbows, staves, quarterstaves, spears
        if (cat is "weapon.bow" or "weapon.crossbow" or "weapon.staff" or "weapon.warstaff" or "weapon.twomace" or "weapon.twosword" or "weapon.twoaxe" or "weapon.spear" ||
            ContainsAny(cls, "Bow", "Лук", "Crossbow", "Арбалет", "Quartersta", "Боев", "Staves", "Staff", "Посох", "Two Hand", "Двуруч", "Spear", "Копь"))
        {
            return new ItemSlotFootprint(2, 4, 2, 4);
        }

        // Wands: 1x3
        if (cat == "weapon.wand" || ContainsAny(cls, "Wand", "Жезл"))
            return new ItemSlotFootprint(1, 3, 1, 3);

        // Daggers / Claws: 1x2..1x3
        if (ContainsAny(cls, "Dagger", "Кинжал", "Claw", "Когт"))
            return new ItemSlotFootprint(1, 2, 1, 3);

        // Quivers: 1x3..2x3
        if (cat == "armour.quiver" || ContainsAny(cls, "Quiver", "Колчан"))
            return new ItemSlotFootprint(1, 3, 2, 3);

        // Shields: 2x2..2x4
        if (cat == "armour.shield" || ContainsAny(cls, "Shield", "Щит"))
            return new ItemSlotFootprint(2, 2, 2, 4);

        // Sceptres / One-Hand Maces / Swords / Axes / Flails: 1x3..2x4 (e.g. Shrine Sceptres are 1x4, Torch Sceptres 2x3!)
        if (cat.StartsWith("weapon.", StringComparison.OrdinalIgnoreCase) ||
            ContainsAny(cls, "Sceptre", "Скипетр", "Mace", "Булав", "Sword", "Меч", "Axe", "Топор", "Flail", "Цеп"))
        {
            return new ItemSlotFootprint(1, 3, 2, 4);
        }

        return new ItemSlotFootprint(1, 1, 2, 4);
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        foreach (var n in needles)
        {
            if (text.Contains(n, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
