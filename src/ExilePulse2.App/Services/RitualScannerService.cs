using System.Drawing;
using ExilePulse2.App.Interop;
using ExilePulse2.App.Views;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;

namespace ExilePulse2.App.Services;

public sealed class RitualScannerService
{
    private readonly AppConfig _config;
    private readonly TradeMetadataService _metadata;
    private readonly PoeNinjaExchangeService _ninja;
    private readonly NativeOverlayHooks _hooks;
    private readonly RitualGridOverlayWindow _hudWindow;
    private readonly ScreenRuneshapeOcrService _ocr;

    private CancellationTokenSource? _activeScanCts;
    private bool _isSweepRunning;

    public bool IsHudVisible => _hudWindow.IsVisible;

    public RitualScannerService(
        AppConfig config,
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        NativeOverlayHooks hooks,
        RitualGridOverlayWindow hudWindow,
        ScreenRuneshapeOcrService ocr)
    {
        _config = config;
        _metadata = metadata;
        _ninja = ninja;
        _hooks = hooks;
        _hudWindow = hudWindow;
        _ocr = ocr;
    }

    public void CancelAndDismiss()
    {
        _activeScanCts?.Cancel();
        _hudWindow.DismissHud();
    }

    public async Task<bool> TryScanForegroundRitualAsync(bool parkCursorToClearTooltip)
    {
        if (_isSweepRunning)
            return true;

        if (!NativeOverlayHooks.IsPoe2Foreground() ||
            !NativeOverlayHooks.TryGetForegroundWindowBounds(out var clientScreenPx) ||
            clientScreenPx.Width < 640 ||
            clientScreenPx.Height < 360)
        {
            return false;
        }

        _activeScanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _activeScanCts = cts;
        var ct = cts.Token;

        _isSweepRunning = true;
        var origCursor = NativeOverlayHooks.GetCursorScreenPosition();
        var movedCursor = false;
        var lastTargetX = origCursor.X;
        var lastTargetY = origCursor.Y;

        try
        {
            // 1. In-memory check (0ms, ZERO cursor movement!) for 12x10 Ritual grid + WinRT OCR verification of "FAVOURS" / "TRIBUTE" header.
            // This makes it 100% impossible to ever scan a Hideout Stash Tab (12x12, 24x24 Quad, Currency, Map, Unique) or move the mouse outside Ritual!
            RitualGridDetection detection;
            using (var initialBmp = CaptureRegion(clientScreenPx))
            {
                detection = RitualGridDetector.Detect(initialBmp);
                if (!detection.IsPresent)
                    return false;

                var hx = Math.Clamp((int)Math.Round(detection.GridLeftPx), 0, Math.Max(0, initialBmp.Width - 16));
                var hy = Math.Clamp((int)Math.Round(detection.GridTopPx - 3.15 * detection.CellSizePx), 0, Math.Max(0, initialBmp.Height - 16));
                var hw = Math.Clamp((int)Math.Round(RitualGridDetection.Columns * detection.CellSizePx), 16, initialBmp.Width - hx);
                var hh = Math.Clamp((int)Math.Round(3.05 * detection.CellSizePx), 16, initialBmp.Height - hy);

                using var headerCrop = initialBmp.Clone(new Rectangle(hx, hy, hw, hh), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                if (!await _ocr.IsRitualFavoursHeaderPresentAsync(headerCrop, ct))
                    return false;
            }

            // 2. Confirmed Ritual Favours window: only park cursor if the cursor is currently inside the 12x10 item grid
            // (where an open item tooltip could occlude neighbouring cells), parking gently on the Tribute bar right above the grid (NEVER at X=14 screen edge!).
            var gridScreenRect = new Rectangle(
                clientScreenPx.Left + detection.GridBoundsPx.Left,
                clientScreenPx.Top + detection.GridBoundsPx.Top,
                detection.GridBoundsPx.Width,
                detection.GridBoundsPx.Height);

            if (parkCursorToClearTooltip && gridScreenRect.Contains(origCursor.X, origCursor.Y))
            {
                var safeX = clientScreenPx.Left + detection.GridBoundsPx.Left + detection.GridBoundsPx.Width / 2;
                var safeY = Math.Max(clientScreenPx.Top + 12, clientScreenPx.Top + detection.GridBoundsPx.Top - (int)Math.Round(detection.CellSizePx * 0.85));
                lastTargetX = safeX;
                lastTargetY = safeY;
                NativeOverlayHooks.SetCursorScreenPosition(safeX, safeY);
                movedCursor = true;
                await Task.Delay(45, ct);

                using var cleanBmp = CaptureRegion(clientScreenPx);
                var cleanDet = RitualGridDetector.Detect(cleanBmp);
                if (cleanDet.IsPresent)
                    detection = cleanDet;
            }

            _hudWindow.DismissHud();

            if (detection.OccupiedCellCount == 0)
                return true;

            var visited = new bool[RitualGridDetection.Rows, RitualGridDetection.Columns];
            var scannedSlots = new List<(RitualSlotBadgeVm Badge, ItemSlotFootprint Footprint, string RawText)>();

            // Row-major sweep over occupied top-left cells only (100% local DB valuation — ZERO GGG Trade2 API calls!)
            for (var r = 0; r < RitualGridDetection.Rows; r++)
            {
                for (var c = 0; c < RitualGridDetection.Columns; c++)
                {
                    if (!detection.Occupied[r, c] || visited[r, c])
                        continue;

                    ct.ThrowIfCancellationRequested();

                    var centerClient = detection.GetCellCenterClientPx(c, r);
                    var targetScreenX = clientScreenPx.Left + centerClient.X;
                    var targetScreenY = clientScreenPx.Top + centerClient.Y;
                    lastTargetX = targetScreenX;
                    lastTargetY = targetScreenY;
                    movedCursor = true;

                    var rawText = await _hooks.MoveAndCopyItemFastAsync(targetScreenX, targetScreenY, ct);
                    if (string.IsNullOrWhiteSpace(rawText))
                    {
                        visited[r, c] = true;
                        continue;
                    }

                    // Merge adjacent cell if it belongs to a variable-footprint item already scanned (e.g. 1x4 Shrine Sceptre or 2x4 Tower Shield)
                    var mergedIntoExisting = false;
                    for (var idx = scannedSlots.Count - 1; idx >= 0; idx--)
                    {
                        var prev = scannedSlots[idx];
                        if (prev.Footprint.IsFixed || !string.Equals(prev.RawText, rawText, StringComparison.Ordinal))
                            continue;

                        var newW = Math.Max(prev.Badge.WidthCols, (c - prev.Badge.Col) + 1);
                        var newH = Math.Max(prev.Badge.HeightRows, (r - prev.Badge.Row) + 1);
                        if (c >= prev.Badge.Col &&
                            r >= prev.Badge.Row &&
                            newW <= prev.Footprint.MaxCols &&
                            newH <= prev.Footprint.MaxRows)
                        {
                            prev.Badge.WidthCols = newW;
                            prev.Badge.HeightRows = newH;
                            MarkVisited(visited, detection.Occupied, prev.Badge.Col, prev.Badge.Row, newW, newH);
                            mergedIntoExisting = true;
                            break;
                        }
                    }

                    if (mergedIntoExisting)
                        continue;

                    var parsed = Poe2ClipboardParser.Parse(rawText, _metadata, _config.DefaultMinRollRatio);
                    if (!parsed.IsValid)
                    {
                        visited[r, c] = true;
                        continue;
                    }

                    var fp = RitualGridDetector.GetItemFootprintBounds(parsed);
                    var wCols = ClampSpanCols(detection.Occupied, c, r, fp.MinCols);
                    var hRows = ClampSpanRows(detection.Occupied, c, r, wCols, fp.MinRows);
                    MarkVisited(visited, detection.Occupied, c, r, wCols, hRows);

                    var badge = new RitualSlotBadgeVm(c, r, wCols, hRows, parsed.DisplayTitle);
                    ApplyLocalDatabasePrice(badge, parsed);
                    scannedSlots.Add((badge, fp, rawText));
                }
            }

            if (scannedSlots.Count == 0)
                return false;

            var badges = scannedSlots.Select(s => s.Badge).ToList();
            _hudWindow.ShowOverGrid(clientScreenPx, detection, badges);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            // Always return cursor cleanly to where the user had it (unless the user actively moved their mouse away mid-sweep)
            if (movedCursor)
            {
                var cur = NativeOverlayHooks.GetCursorScreenPosition();
                if (Math.Abs(cur.X - lastTargetX) <= 85 && Math.Abs(cur.Y - lastTargetY) <= 85)
                    NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
            }

            _isSweepRunning = false;
            _hooks.ReleaseStuckInjectedModifiersAndResetGuard();
        }
    }

    private void ApplyLocalDatabasePrice(RitualSlotBadgeVm badge, ParsedPoe2Item item)
    {
        var stackMult = Math.Max(1, item.StackSize);
        if (_ninja.TryGetInstantQuote(item, out var quote))
        {
            badge.SetPrice(quote.ExaltedValue * stackMult, quote.DivineValue * stackMult);
            return;
        }

        // Unlisted / 0-value Unique in economy DB -> cheap < 1 ex fodder, zero Trade2 requests
        badge.SetPrice(0, 0, item.Rarity == Poe2ItemRarity.Unique ? "< 1 ex" : "?");
    }

    private static int ClampSpanCols(bool[,] occ, int c0, int r0, int desiredCols)
    {
        var cols = 1;
        while (cols < desiredCols && c0 + cols < RitualGridDetection.Columns && occ[r0, c0 + cols])
            cols++;
        return cols;
    }

    private static int ClampSpanRows(bool[,] occ, int c0, int r0, int cols, int desiredRows)
    {
        var rows = 1;
        while (rows < desiredRows && r0 + rows < RitualGridDetection.Rows)
        {
            var allOcc = true;
            for (var dc = 0; dc < cols; dc++)
            {
                if (!occ[r0 + rows, c0 + dc])
                {
                    allOcc = false;
                    break;
                }
            }
            if (!allOcc)
                break;
            rows++;
        }
        return rows;
    }

    private static void MarkVisited(bool[,] visited, bool[,] occ, int c0, int r0, int wCols, int hRows)
    {
        for (var r = r0; r < Math.Min(RitualGridDetection.Rows, r0 + hRows); r++)
        {
            for (var c = c0; c < Math.Min(RitualGridDetection.Columns, c0 + wCols); c++)
            {
                if (occ[r, c])
                    visited[r, c] = true;
            }
        }
    }

    private static Bitmap CaptureRegion(Rectangle screenRect)
    {
        var bmp = new Bitmap(screenRect.Width, screenRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, new Size(screenRect.Width, screenRect.Height), CopyPixelOperation.SourceCopy);
        return bmp;
    }
}
