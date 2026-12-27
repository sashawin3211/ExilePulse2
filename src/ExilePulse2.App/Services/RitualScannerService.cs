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

    private CancellationTokenSource? _activeScanCts;
    private bool _isSweepRunning;

    public bool IsHudVisible => _hudWindow.IsVisible;

    public RitualScannerService(
        AppConfig config,
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        NativeOverlayHooks hooks,
        RitualGridOverlayWindow hudWindow)
    {
        _config = config;
        _metadata = metadata;
        _ninja = ninja;
        _hooks = hooks;
        _hudWindow = hudWindow;
    }

    public void CancelAndDismiss()
    {
        _activeScanCts?.Cancel();
        _hudWindow.DismissHud();
    }

    public bool IsForegroundRitualVisibleAtCursor(NativeOverlayHooks.POINT cursorPx)
    {
        if (!NativeOverlayHooks.IsPoe2Foreground() ||
            !NativeOverlayHooks.TryGetForegroundWindowBounds(out var clientScreenPx) ||
            clientScreenPx.Width < 640 ||
            clientScreenPx.Height < 360)
        {
            return false;
        }

        // Only intercept Ctrl+D on an item when the cursor is inside the left/center Ritual Favours region (not the right-side Inventory!)
        var activeW = Math.Min(clientScreenPx.Width, (int)Math.Round(clientScreenPx.Height * RitualGridDetector.MaxActiveAspectRatio));
        var activeLeft = (clientScreenPx.Width - activeW) / 2;
        var relX = cursorPx.X - clientScreenPx.Left;
        if (relX < activeLeft || relX > activeLeft + (int)Math.Round(activeW * 0.62))
            return false;

        try
        {
            using var clientBmp = CaptureRegion(clientScreenPx);
            var det = RitualGridDetector.Detect(clientBmp);
            if (!det.IsPresent)
                return false;

            var gridScreen = new Rectangle(
                clientScreenPx.Left + det.GridBoundsPx.Left - (int)det.CellSizePx,
                clientScreenPx.Top + det.GridBoundsPx.Top - (int)(det.CellSizePx * 2),
                det.GridBoundsPx.Width + (int)(det.CellSizePx * 2),
                det.GridBoundsPx.Height + (int)(det.CellSizePx * 3));
            return gridScreen.Contains(cursorPx.X, cursorPx.Y);
        }
        catch
        {
            return false;
        }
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
        var movedToPark = false;

        try
        {
            // First check in-memory (0ms, zero cursor movement!) whether a Ritual Favours 12x10 grid is actually on screen.
            // This prevents parking/moving the cursor when the user presses Ctrl+D on Expedition Runeshape Combinations or other panels!
            RitualGridDetection detection;
            using (var initialBmp = CaptureRegion(clientScreenPx))
            {
                detection = RitualGridDetector.Detect(initialBmp);
            }

            if (!detection.IsPresent)
                return false;

            // Ritual Favours IS open: if cursor might be hovering an item inside Favours, park cursor at safe left margin
            // for ~2 frames and re-capture so any large item tooltip occluding neighbouring cells disappears cleanly.
            if (parkCursorToClearTooltip)
            {
                var safeX = clientScreenPx.Left + 14;
                var safeY = clientScreenPx.Top + clientScreenPx.Height / 2;
                NativeOverlayHooks.SetCursorScreenPosition(safeX, safeY);
                movedToPark = true;
                await Task.Delay(45, ct);

                using var cleanBmp = CaptureRegion(clientScreenPx);
                var cleanDet = RitualGridDetector.Detect(cleanBmp);
                if (cleanDet.IsPresent)
                    detection = cleanDet;
            }

            _hudWindow.DismissHud();

            if (detection.OccupiedCellCount == 0)
            {
                if (movedToPark)
                    NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
                return true;
            }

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
            {
                if (movedToPark)
                    NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
                return false;
            }

            RestoreCursorWithoutTooltipOcclusion(origCursor, clientScreenPx, detection);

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

    private static void RestoreCursorWithoutTooltipOcclusion(
        NativeOverlayHooks.POINT origCursor,
        Rectangle clientScreenPx,
        RitualGridDetection detection)
    {
        var relX = origCursor.X - clientScreenPx.Left - detection.GridLeftPx;
        var relY = origCursor.Y - clientScreenPx.Top - detection.GridTopPx;
        var col = (int)Math.Floor(relX / detection.CellSizePx);
        var row = (int)Math.Floor(relY / detection.CellSizePx);

        if (col >= 0 && col < RitualGridDetection.Columns &&
            row >= 0 && row < RitualGridDetection.Rows &&
            detection.Occupied[row, col])
        {
            var parkCol = col + 1;
            while (parkCol < RitualGridDetection.Columns && detection.Occupied[row, parkCol])
                parkCol++;

            var targetX = parkCol < RitualGridDetection.Columns
                ? clientScreenPx.Left + (int)Math.Round(detection.GridLeftPx + (parkCol + 0.5) * detection.CellSizePx)
                : clientScreenPx.Left + detection.GridBoundsPx.Right + 18;
            NativeOverlayHooks.SetCursorScreenPosition(targetX, origCursor.Y);
        }
        else
        {
            NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
        }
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
