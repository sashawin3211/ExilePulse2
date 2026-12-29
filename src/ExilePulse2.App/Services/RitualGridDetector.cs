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
    public const double ReferenceWidth = 2560.0;
    public const double ReferenceCellPx = 70.18;
    public const double ReferenceGridTopKeyboardMouse = 356.0;
    public const double ReferenceGridTopController = 411.0;
    public const double MaxActiveAspectRatio = 2.4;
    public const double MinimumGridSnrX = 1.75;

    public static RitualGridDetection Detect(Bitmap clientBitmap)
    {
        if (clientBitmap == null || clientBitmap.Width < 640 || clientBitmap.Height < 360)
            return RitualGridDetection.Empty;

        var w = clientBitmap.Width;
        var h = clientBitmap.Height;
        var scaleH = h / ReferenceHeight;
        var scaleW = w / ReferenceWidth;

        // PoE 2 scales UI by client height on >= 16:9 displays, and clamps UI scale by width on narrower (< 16:9 / 16:10 / windowed) viewports.
        var minUiScale = Math.Min(scaleH, scaleW);
        var maxUiScale = (double)w / h <= 1.92
            ? Math.Max(scaleH, Math.Min(scaleW, scaleH * 1.10))
            : scaleH;

        var cMin = Math.Max(14.0, ReferenceCellPx * minUiScale * 0.91);
        var cMax = ReferenceCellPx * maxUiScale * 1.065;
        var cellMid = 0.5 * (cMin + cMax);
        if (cMax < 14.0 || cMin > cMax)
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

        // PoE 2 centers a 2.4:1 viewport on super-ultrawide (32:9) monitors; Favours is right-anchored near the centerline of that active frame
        // (unlike flush-left panels such as Expedition "Runeshape Combinations" at x ~ 1..2% W!).
        var activeW = Math.Min(w, (int)Math.Round(h * MaxActiveAspectRatio));
        var activeLeft = (w - activeW) / 2;
        var minLeftRatio = (double)w / h < 1.55 ? 0.04 : 0.10;
        var xMin = Math.Max(6, activeLeft + (int)Math.Round(activeW * minLeftRatio));
        var maxRightRatio = (double)w / h < 1.70 ? 0.56 : 0.506;
        var xMax = Math.Min(w - 8, activeLeft + (int)Math.Round(activeW * maxRightRatio));

        // Middle vertical band [26%..73% H] stays purely inside the 12x10 grid across 16:9, 16:10, 21:9, windowed, and controller layouts.
        var yBand0 = Math.Max(4, (int)Math.Round(h * 0.26));
        var yBand1 = Math.Min(h - 4, (int)Math.Round(h * 0.73));
        if (xMax - xMin < (int)(12.1 * cMin) || yBand1 <= yBand0 + 40)
            return RitualGridDetection.Empty;

        // 1. Build 1D vertical edge profile + Defer-border-immune inner-slot baselines.
        // Deferred Ritual items draw an ornate gold border + stack digit 4..9px inside the cell border,
        // so we take the minimum gradient across [6%..23% cell] to step past any Defer frame into the dark slot interior,
        // and clamp per-line prominence >= 0 so a column full of Deferred items in Col 0 can NEVER penalize Col 0!
        var colEdge = new double[w];
        var yStep = h >= 1350 ? 2 : 1;
        var marginDMin = Math.Clamp((int)Math.Round(cellMid * 0.06), 3, 8);
        var marginDMax = Math.Clamp((int)Math.Round(cellMid * 0.23), 7, 24);
        var profileMinX = Math.Max(2, xMin - marginDMax - 2);
        var profileMaxX = Math.Min(w - 3, xMax + marginDMax + 2);

        for (var x = profileMinX; x <= profileMaxX; x++)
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

        var colPeak = new double[w];
        var colLeftBase = new double[w];
        var colRightBase = new double[w];
        for (var x = xMin; x <= xMax; x++)
        {
            var pk = colEdge[x];
            if (colEdge[x - 1] > pk) pk = colEdge[x - 1];
            if (colEdge[x + 1] > pk) pk = colEdge[x + 1];
            colPeak[x] = pk;

            var minL = double.MaxValue;
            var minR = double.MaxValue;
            for (var d = marginDMin; d <= marginDMax; d += 2)
            {
                var vl = colEdge[Math.Max(profileMinX, x - d)];
                if (vl < minL) minL = vl;
                var vr = colEdge[Math.Min(profileMaxX, x + d)];
                if (vr < minR) minR = vr;
            }
            colLeftBase[x] = minL;
            colRightBase[x] = minR;
        }

        // 2. Local-prominence comb-filter search for 13 vertical grid lines (12 columns) across [cMin..cMax]
        var bestXProm = double.NegativeInfinity;
        var bestX = xMin;
        var bestCell = cellMid;
        var cStep = Math.Max(0.05, cellMid * 0.0025);

        for (var c = cMin; c <= cMax; c += cStep)
        {
            var gridW = (int)Math.Ceiling(RitualGridDetection.Columns * c);
            var maxX0 = xMax - gridW - 2;
            if (maxX0 < xMin)
                continue;

            for (var x0 = xMin; x0 <= maxX0; x0++)
            {
                var lx0 = x0;
                var lx12 = (int)Math.Round(x0 + RitualGridDetection.Columns * c);
                var promSum = Math.Max(0.0, colPeak[lx0] - colRightBase[lx0]) +
                              Math.Max(0.0, colPeak[lx12] - colLeftBase[lx12]);

                for (var k = 1; k < RitualGridDetection.Columns; k++)
                {
                    var lx = (int)Math.Round(x0 + k * c);
                    var innerBase = 0.5 * (colLeftBase[lx] + colRightBase[lx]);
                    promSum += Math.Max(0.0, colPeak[lx] - innerBase);
                }

                if (promSum > bestXProm)
                {
                    bestXProm = promSum;
                    bestX = x0;
                    bestCell = c;
                }
            }
        }

        if (bestXProm <= 0)
            return RitualGridDetection.Empty;

        // Compute local periodic SNR: 13 grid border peaks vs their immediate 4..8px inner-slot padding baselines
        double rawPeakSum = 0.0, rawMarginSum = 0.0;
        for (var k = 0; k <= RitualGridDetection.Columns; k++)
        {
            var lx = Math.Clamp((int)Math.Round(bestX + k * bestCell), xMin, xMax);
            rawPeakSum += colPeak[lx];
            rawMarginSum += k == 0
                ? colRightBase[lx]
                : (k == RitualGridDetection.Columns ? colLeftBase[lx] : 0.5 * (colLeftBase[lx] + colRightBase[lx]));
        }

        var lineMean = rawPeakSum / (RitualGridDetection.Columns + 1.0);
        var marginMean = Math.Max(1.0, rawMarginSum / (RitualGridDetection.Columns + 1.0));
        var snrX = lineMean / marginMean;
        if (snrX < MinimumGridSnrX)
            return RitualGridDetection.Empty;

        // 3. Find exact vertical origin bestY across [14%..46% H] using:
        //    (a) 11 horizontal grid-line local prominence, AND
        //    (b) 13-column vertical grid prominence inside Row 0 & Row 9 vs guard bands above Row 0 (Tribute header) & below Row 9 (Offer Tribute bar).
        var gridWidthPx = (int)Math.Round(RitualGridDetection.Columns * bestCell);
        var gridHeightPx = (int)Math.Round(RitualGridDetection.Rows * bestCell);
        if (bestX + gridWidthPx >= w - 2 || gridHeightPx >= h - 16)
            return RitualGridDetection.Empty;

        var xSampleStep = Math.Max(2, gridWidthPx / 160);
        var xSamplesCount = Math.Max(1, gridWidthPx / xSampleStep);
        var rowHorizEdge = new double[h];
        var vertPromPrefix = new double[h + 1];

        var gridLineXs = new int[RitualGridDetection.Columns + 1];
        for (var k = 0; k <= RitualGridDetection.Columns; k++)
            gridLineXs[k] = Math.Clamp((int)Math.Round(bestX + k * bestCell), 3, w - 4);

        var vOff = Math.Clamp((int)Math.Round(bestCell * 0.08), 3, 10);

        for (var y = 2; y < h - 2; y++)
        {
            var hDiff = 0.0;
            for (var x = bestX; x < bestX + gridWidthPx; x += xSampleStep)
            {
                var i1 = y * stride + x * 4;
                var i0 = (y - 1) * stride + x * 4;
                var lum1 = (bytes[i1] + bytes[i1 + 1] + bytes[i1 + 2]) * (1.0 / 3.0);
                var lum0 = (bytes[i0] + bytes[i0 + 1] + bytes[i0 + 2]) * (1.0 / 3.0);
                hDiff += Math.Abs(lum1 - lum0);
            }
            rowHorizEdge[y] = hDiff / xSamplesCount;

            var vPromRow = 0.0;
            var yRowOff = y * stride;
            for (var k = 0; k <= RitualGridDetection.Columns; k++)
            {
                var lx = gridLineXs[k];
                var bestPk = 0.0;
                for (var dx = -1; dx <= 1; dx++)
                {
                    var idx = yRowOff + (lx + dx) * 4;
                    var d = Math.Abs((bytes[idx] + bytes[idx + 1] + bytes[idx + 2]) - (bytes[idx - 4] + bytes[idx - 3] + bytes[idx - 2])) * (1.0 / 3.0);
                    if (d > bestPk) bestPk = d;
                }

                double baseVal;
                if (k == 0)
                {
                    var ir = yRowOff + Math.Min(w - 2, lx + vOff) * 4;
                    baseVal = Math.Abs((bytes[ir] + bytes[ir + 1] + bytes[ir + 2]) - (bytes[ir - 4] + bytes[ir - 3] + bytes[ir - 2])) * (1.0 / 3.0);
                }
                else if (k == RitualGridDetection.Columns)
                {
                    var il = yRowOff + Math.Max(2, lx - vOff) * 4;
                    baseVal = Math.Abs((bytes[il] + bytes[il + 1] + bytes[il + 2]) - (bytes[il - 4] + bytes[il - 3] + bytes[il - 2])) * (1.0 / 3.0);
                }
                else
                {
                    var il = yRowOff + Math.Max(2, lx - vOff) * 4;
                    var ir = yRowOff + Math.Min(w - 2, lx + vOff) * 4;
                    var dl = Math.Abs((bytes[il] + bytes[il + 1] + bytes[il + 2]) - (bytes[il - 4] + bytes[il - 3] + bytes[il - 2])) * (1.0 / 3.0);
                    var dr = Math.Abs((bytes[ir] + bytes[ir + 1] + bytes[ir + 2]) - (bytes[ir - 4] + bytes[ir - 3] + bytes[ir - 2])) * (1.0 / 3.0);
                    baseVal = 0.5 * (dl + dr);
                }

                vPromRow += bestPk - baseVal;
            }

            vertPromPrefix[y + 1] = vertPromPrefix[y] + (vPromRow / (RitualGridDetection.Columns + 1.0));
        }
        for (var y = h - 2; y <= h; y++)
            vertPromPrefix[y] = vertPromPrefix[h - 2];

        var hMarginD1 = Math.Clamp((int)Math.Round(bestCell * 0.07), 3, 9);
        var hMarginD2 = Math.Clamp((int)Math.Round(bestCell * 0.13), 5, 14);
        var rowHorizPeak = new double[h];
        var rowUpBase = new double[h];
        var rowDownBase = new double[h];
        for (var y = 4; y < h - 4; y++)
        {
            var pk = rowHorizEdge[y];
            if (rowHorizEdge[y - 1] > pk) pk = rowHorizEdge[y - 1];
            if (rowHorizEdge[y + 1] > pk) pk = rowHorizEdge[y + 1];
            rowHorizPeak[y] = pk;

            rowUpBase[y] = Math.Min(rowHorizEdge[Math.Max(2, y - hMarginD1)], rowHorizEdge[Math.Max(2, y - hMarginD2)]);
            rowDownBase[y] = Math.Min(rowHorizEdge[Math.Min(h - 3, y + hMarginD1)], rowHorizEdge[Math.Min(h - 3, y + hMarginD2)]);
        }

        double AvgVertProm(double yStartF, double yEndF)
        {
            var a = Math.Clamp((int)Math.Round(yStartF), 2, h - 4);
            var b = Math.Clamp((int)Math.Round(yEndF), a + 1, h - 3);
            return (vertPromPrefix[b] - vertPromPrefix[a]) / (b - a);
        }

        var ySearchStart = Math.Max(6, (int)Math.Round(h * 0.14));
        var ySearchEnd = Math.Min(h - gridHeightPx - 6, (int)Math.Round(h * 0.46));
        var bestYScore = double.NegativeInfinity;
        var bestY = -1;

        for (var y0 = ySearchStart; y0 <= ySearchEnd; y0++)
        {
            var ly0 = y0;
            var ly10 = Math.Clamp((int)Math.Round(y0 + RitualGridDetection.Rows * bestCell), 4, h - 5);
            var hPromSum = (rowHorizPeak[ly0] - rowDownBase[ly0]) + (rowHorizPeak[ly10] - rowUpBase[ly10]);
            for (var r = 1; r < RitualGridDetection.Rows; r++)
            {
                var ly = Math.Clamp((int)Math.Round(y0 + r * bestCell), 4, h - 5);
                hPromSum += rowHorizPeak[ly] - 0.5 * (rowUpBase[ly] + rowDownBase[ly]);
            }

            var vRow0 = AvgVertProm(y0 + 0.15 * bestCell, y0 + 0.85 * bestCell);
            var vRow9 = AvgVertProm(y0 + 9.15 * bestCell, y0 + 9.85 * bestCell);
            var vAbove = AvgVertProm(y0 - 0.85 * bestCell, y0 - 0.15 * bestCell);
            var vBelow = AvgVertProm(y0 + 10.15 * bestCell, y0 + 10.85 * bestCell);

            // Require actual 13-column vertical grid structure inside the grid interior so flat non-grid banners cannot win
            var vInterior = AvgVertProm(y0 + 0.20 * bestCell, y0 + 9.80 * bestCell);
            if (vInterior < 1.2)
                continue;

            var score = (hPromSum / 11.0) + 2.2 * (vRow0 + vRow9) - 2.8 * (Math.Max(0, vAbove) + Math.Max(0, vBelow));
            if (score > bestYScore)
            {
                bestYScore = score;
                bestY = y0;
            }
        }

        if (bestY < 0)
            return RitualGridDetection.Empty;

        // 3b. 2D horizontal-line column alignment guard:
        // Verify that bestX did not shift +1 col right (skipping a Deferred-packed Col 0 onto the right wooden frame!)
        // or -1 col left by comparing 11-row horizontal grid-border prominence inside candidate edge columns.
        var cellInt = (int)Math.Round(bestCell);
        if (bestX - cellInt >= 6 &&
            MeasureColumnHorizontalGridProminence(bytes, stride, w, h, bestX - cellInt, bestY, bestCell) >
            MeasureColumnHorizontalGridProminence(bytes, stride, w, h, bestX + 11 * cellInt, bestY, bestCell) * 1.15 + 1.0)
        {
            bestX -= cellInt;
        }
        else if (bestX + 13 * cellInt < w - 6 &&
                 MeasureColumnHorizontalGridProminence(bytes, stride, w, h, bestX + 12 * cellInt, bestY, bestCell) >
                 MeasureColumnHorizontalGridProminence(bytes, stride, w, h, bestX, bestY, bestCell) * 1.15 + 1.0)
        {
            bestX += cellInt;
        }

        // 4. Reject non-Ritual panels (Expedition bright parchment "Runeshape Combinations", 12x12 Hideout Stash, Vendor/Gamble grids):
        //    - True Ritual Favours has a dark obsidian Tribute header bar above Row 0 and a dark preview bar below Row 9 (never bright cream parchment!),
        //    - Grid interior sits on dark obsidian/navy/crimson/bronze slot grounds (never >45% washed beige parchment where min(R,G,B) > 85),
        //    - Right edge of Favours sits near the centerline (>= 42% of activeW on >= 16:10 displays),
        //    - Does not continue as a 12x12 Stash grid above Row 0 or below Row 9.
        if ((double)w / h >= 1.55 && bestX + gridWidthPx < activeLeft + (int)Math.Round(activeW * 0.42))
            return RitualGridDetection.Empty;

        if (!HasDarkRitualHeaderAndFooterBars(bytes, stride, w, h, bestX, bestY, bestCell))
            return RitualGridDetection.Empty;

        if (LooksLikeTwelveRowStashInsteadOfFavours(bytes, stride, w, h, bestX, bestY, bestCell))
            return RitualGridDetection.Empty;

        if (LooksLikeQuadStashSubdivision(colPeak, colLeftBase, colRightBase, xMin, xMax, bestX, bestCell))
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

                        // Navy blue slot ground, red unmet-req slot ground, emerald green hovered slot ground, or gold/amber Deferred slot frame
                        if ((b > rv * 1.25 + 4 && b > g * 1.12 + 3) ||
                            (rv > b * 1.25 + 4 && rv > g * 1.25 + 4) ||
                            (g > rv * 1.25 + 4 && g > b * 1.25 + 4) ||
                            (rv > b * 1.35 + 6 && g > b * 1.18 + 4))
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

    private static double MeasureColumnHorizontalGridProminence(
        byte[] bytes,
        int stride,
        int w,
        int h,
        int colLeftPx,
        int gridTopPx,
        double cell)
    {
        var x0 = Math.Clamp((int)Math.Round(colLeftPx + 0.14 * cell), 2, w - 4);
        var x1 = Math.Clamp((int)Math.Round(colLeftPx + 0.86 * cell), x0 + 2, w - 3);
        var dOff = Math.Clamp((int)Math.Round(cell * 0.16), 4, 15);
        var promSum = 0.0;

        for (var r = 0; r <= RitualGridDetection.Rows; r++)
        {
            var ly = Math.Clamp((int)Math.Round(gridTopPx + r * cell), 4, h - 5);
            var peak = 0.0;
            for (var dy = -1; dy <= 1; dy++)
            {
                var yy = ly + dy;
                var s = 0.0;
                for (var x = x0; x < x1; x += 2)
                {
                    var i1 = yy * stride + x * 4;
                    var i0 = (yy - 1) * stride + x * 4;
                    s += Math.Abs((bytes[i1] + bytes[i1 + 1] + bytes[i1 + 2]) - (bytes[i0] + bytes[i0 + 1] + bytes[i0 + 2])) * (1.0 / 3.0);
                }
                if (s > peak) peak = s;
            }

            var yBase = r == 0 ? Math.Min(h - 3, ly + dOff) : Math.Max(3, ly - dOff);
            var baseS = 0.0;
            for (var x = x0; x < x1; x += 2)
            {
                var i1 = yBase * stride + x * 4;
                var i0 = (yBase - 1) * stride + x * 4;
                baseS += Math.Abs((bytes[i1] + bytes[i1 + 1] + bytes[i1 + 2]) - (bytes[i0] + bytes[i0 + 1] + bytes[i0 + 2])) * (1.0 / 3.0);
            }

            var samples = Math.Max(1, (x1 - x0 + 1) / 2);
            promSum += Math.Max(0.0, (peak - baseS) / samples);
        }

        return promSum / (RitualGridDetection.Rows + 1.0);
    }

    private static bool HasDarkRitualHeaderAndFooterBars(
        byte[] bytes,
        int stride,
        int w,
        int h,
        int gridX,
        int gridY,
        double cell)
    {
        // 1. Tribute bar above Row 0 ([+2.5..+9.5 cell] x [-1.10..-0.35 cell]) must be dark obsidian, NOT bright cream parchment!
        var hx0 = Math.Clamp((int)Math.Round(gridX + 2.5 * cell), 2, w - 4);
        var hx1 = Math.Clamp((int)Math.Round(gridX + 9.5 * cell), hx0 + 2, w - 2);
        var hy0 = Math.Clamp((int)Math.Round(gridY - 1.10 * cell), 2, h - 4);
        var hy1 = Math.Clamp((int)Math.Round(gridY - 0.35 * cell), hy0 + 2, h - 2);

        double hLumSum = 0;
        var hCount = 0;
        for (var y = hy0; y < hy1; y += 2)
        {
            var rowOff = y * stride;
            for (var x = hx0; x < hx1; x += 4)
            {
                var idx = rowOff + x * 4;
                hLumSum += (bytes[idx] + bytes[idx + 1] + bytes[idx + 2]) * (1.0 / 3.0);
                hCount++;
            }
        }
        if (hCount > 0 && hLumSum / hCount > 78.0)
            return false;

        // 2. Grid interior must not be predominantly washed light parchment (min(R,G,B) > 85 across > 45% of the entire 12x10 area)
        var gx0 = Math.Clamp(gridX + 4, 2, w - 4);
        var gx1 = Math.Clamp((int)Math.Round(gridX + RitualGridDetection.Columns * cell) - 4, gx0 + 2, w - 2);
        var gy0 = Math.Clamp(gridY + 4, 2, h - 4);
        var gy1 = Math.Clamp((int)Math.Round(gridY + RitualGridDetection.Rows * cell) - 4, gy0 + 2, h - 2);
        var step = Math.Max(3, (int)Math.Round(cell * 0.12));

        var parchmentLight = 0;
        var gridTotal = 0;
        for (var y = gy0; y < gy1; y += step)
        {
            var rowOff = y * stride;
            for (var x = gx0; x < gx1; x += step)
            {
                var idx = rowOff + x * 4;
                var b = bytes[idx];
                var g = bytes[idx + 1];
                var r = bytes[idx + 2];
                var minCh = b < g ? (b < r ? b : r) : (g < r ? g : r);
                gridTotal++;
                if (minCh > 85)
                    parchmentLight++;
            }
        }

        return gridTotal == 0 || (double)parchmentLight / gridTotal <= 0.45;
    }

    private static bool LooksLikeQuadStashSubdivision(
        double[] colPeak,
        double[] colLeftBase,
        double[] colRightBase,
        int xMin,
        int xMax,
        int gridX,
        double cell)
    {
        // A 24x24 Quad Stash Tab has 24 columns of 0.5*cell width, so all 12 half-cell midpoints x0 + (k + 0.5)*cell
        // ALSO exhibit strong periodic vertical grid border lines comparable to the 13 main lines!
        double mainProm = 0.0, halfProm = 0.0;
        for (var k = 0; k <= RitualGridDetection.Columns; k++)
        {
            var lx = Math.Clamp((int)Math.Round(gridX + k * cell), xMin, xMax);
            var b = k == 0 ? colRightBase[lx] : (k == RitualGridDetection.Columns ? colLeftBase[lx] : 0.5 * (colLeftBase[lx] + colRightBase[lx]));
            mainProm += Math.Max(0.0, colPeak[lx] - b);
        }

        for (var k = 0; k < RitualGridDetection.Columns; k++)
        {
            var hx = Math.Clamp((int)Math.Round(gridX + (k + 0.5) * cell), xMin, xMax);
            var hb = 0.5 * (colLeftBase[hx] + colRightBase[hx]);
            halfProm += Math.Max(0.0, colPeak[hx] - hb);
        }

        var mainMean = mainProm / (RitualGridDetection.Columns + 1.0);
        var halfMean = halfProm / RitualGridDetection.Columns;
        return mainMean > 0 && halfMean >= mainMean * 0.58;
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
        // NEVER exempt a 12-row grid just because hideout torchlight / gold stash trim is warm near the bottom corners!
        // A true 12x10 Ritual Favours grid NEVER has 12-col vertical grid lines continuing above Row 0 (Tribute counter bar)
        // or below Row 9 (Offer Tribute bar). Any continuation above or below is 100% a 12x12 Stash / Vendor grid.
        return HasTwelveColumnGridBand(bytes, stride, w, h, gridX, cell, (int)Math.Round(gridY + 10.18 * cell), (int)Math.Round(gridY + 10.95 * cell)) ||
               HasTwelveColumnGridBand(bytes, stride, w, h, gridX, cell, (int)Math.Round(gridY - 0.95 * cell), (int)Math.Round(gridY - 0.18 * cell));
    }

    private static bool HasTwelveColumnGridBand(
        byte[] bytes,
        int stride,
        int w,
        int h,
        int gridX,
        double cell,
        int bandY0,
        int bandY1)
    {
        if (bandY0 < 4 || bandY1 >= h - 4 || bandY1 <= bandY0 + 8)
            return false;

        var lineSum = 0.0;
        var marginSum = 0.0;
        var off = Math.Clamp((int)Math.Round(cell * 0.09), 3, 9);
        for (var k = 0; k <= RitualGridDetection.Columns; k++)
        {
            var lx = Math.Clamp((int)Math.Round(gridX + k * cell), 4, w - 5);
            var best = 0.0;
            for (var dx = -1; dx <= 1; dx++)
            {
                var s = 0.0;
                for (var y = bandY0; y < bandY1; y += 2)
                {
                    var i = y * stride + (lx + dx) * 4;
                    var g1 = (bytes[i] + bytes[i + 1] + bytes[i + 2]) * (1.0 / 3.0);
                    var g0 = (bytes[i - 4] + bytes[i - 3] + bytes[i - 2]) * (1.0 / 3.0);
                    s += Math.Abs(g1 - g0);
                }
                if (s > best) best = s;
            }
            lineSum += best;

            var mx = k == RitualGridDetection.Columns ? Math.Max(3, lx - off) : Math.Min(w - 4, lx + off);
            var ms = 0.0;
            for (var y = bandY0; y < bandY1; y += 2)
            {
                var i = y * stride + mx * 4;
                var g1 = (bytes[i] + bytes[i + 1] + bytes[i + 2]) * (1.0 / 3.0);
                var g0 = (bytes[i - 4] + bytes[i - 3] + bytes[i - 2]) * (1.0 / 3.0);
                ms += Math.Abs(g1 - g0);
            }
            marginSum += ms;
        }

        var snrBand = (lineSum / 13.0) / Math.Max(1.0, marginSum / 13.0);
        return snrBand >= 1.95;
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
