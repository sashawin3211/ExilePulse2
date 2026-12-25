using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Text.Json;
using ExilePulse2.App.Interop;
using ExilePulse2.App.Views;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using ExilePulse2.Core.Services;

namespace ExilePulse2.App.Services;

public sealed class RitualScannerService
{
    private sealed record CachedUniqueFloor(double ExaltedValue, double DivineValue, DateTime CachedUtc);

    private static readonly TimeSpan UniqueCacheTtl = TimeSpan.FromMinutes(30);

    private readonly AppConfig _config;
    private readonly string _cacheDir;
    private readonly TradeMetadataService _metadata;
    private readonly PoeNinjaExchangeService _ninja;
    private readonly Poe2TradeApiClient _tradeClient;
    private readonly NativeOverlayHooks _hooks;
    private readonly RitualGridOverlayWindow _hudWindow;

    private readonly ConcurrentDictionary<string, CachedUniqueFloor> _uniqueFloorCache = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _activeScanCts;
    private bool _isSweepRunning;

    public bool IsHudVisible => _hudWindow.IsVisible;

    public RitualScannerService(
        AppConfig config,
        string cacheDir,
        TradeMetadataService metadata,
        PoeNinjaExchangeService ninja,
        Poe2TradeApiClient tradeClient,
        NativeOverlayHooks hooks,
        RitualGridOverlayWindow hudWindow)
    {
        _config = config;
        _cacheDir = cacheDir;
        _metadata = metadata;
        _ninja = ninja;
        _tradeClient = tradeClient;
        _hooks = hooks;
        _hudWindow = hudWindow;

        LoadUniqueCacheFromDisk();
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
        var movedToPark = false;

        try
        {
            // When triggered directly via F6 / Ctrl+Shift+D, cursor might be hovering an item inside the Favours grid,
            // opening a large item tooltip that occludes neighbouring cells. Park cursor at safe left margin for 1 frame first.
            if (parkCursorToClearTooltip)
            {
                var safeX = clientScreenPx.Left + 14;
                var safeY = clientScreenPx.Top + clientScreenPx.Height / 2;
                NativeOverlayHooks.SetCursorScreenPosition(safeX, safeY);
                movedToPark = true;
                await Task.Delay(20, ct);
            }

            RitualGridDetection detection;
            using (var clientBmp = CaptureRegion(clientScreenPx))
            {
                detection = RitualGridDetector.Detect(clientBmp);
            }

            if (!detection.IsPresent)
            {
                if (movedToPark)
                    NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
                return false;
            }

            _hudWindow.DismissHud();

            if (detection.OccupiedCellCount == 0)
            {
                if (movedToPark)
                    NativeOverlayHooks.SetCursorScreenPosition(origCursor.X, origCursor.Y);
                return true;
            }

            var visited = new bool[RitualGridDetection.Rows, RitualGridDetection.Columns];
            var scannedSlots = new List<(RitualSlotBadgeVm Badge, ParsedPoe2Item Item, ItemSlotFootprint Footprint, string RawText)>();

            // Row-major sweep over occupied top-left cells only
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
                        // Unrevealed (mist-covered) cell
                        visited[r, c] = true;
                        continue;
                    }

                    // Check if this cell belongs to an adjacent variable-footprint item already scanned (e.g. 1x4 Shrine Sceptre or 2x4 Tower Shield)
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
                    ApplyInstantPriceOrQueue(badge, parsed);
                    scannedSlots.Add((badge, parsed, fp, rawText));
                }
            }

            // Restore cursor cleanly: if original cursor sat on top of an occupied cell in the Favours grid,
            // park just outside the occupied columns so PoE 2's item tooltip does not cover the newly drawn price badges!
            RestoreCursorWithoutTooltipOcclusion(origCursor, clientScreenPx, detection);

            var badges = scannedSlots.Select(s => s.Badge).ToList();
            _hudWindow.ShowOverGrid(clientScreenPx, detection, badges);

            // Resolve any uncached Unique items asynchronously in the background without blocking gameplay
            var pendingUniques = scannedSlots.Where(s => s.Badge.IsPending && s.Item.Rarity == Poe2ItemRarity.Unique).ToList();
            if (pendingUniques.Count > 0)
                _ = ResolvePendingUniquesBackgroundAsync(pendingUniques, ct);

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _isSweepRunning = false;
        }
    }

    private void ApplyInstantPriceOrQueue(RitualSlotBadgeVm badge, ParsedPoe2Item item)
    {
        var stackMult = Math.Max(1, item.StackSize);
        if (_ninja.TryGetInstantQuote(item, out var quote))
        {
            badge.SetPrice(quote.ExaltedValue * stackMult, quote.DivineValue * stackMult);
            return;
        }

        if (item.Rarity == Poe2ItemRarity.Unique)
        {
            var uKey = BuildUniqueCacheKey(item);
            if (_uniqueFloorCache.TryGetValue(uKey, out var cached) &&
                DateTime.UtcNow - cached.CachedUtc < UniqueCacheTtl)
            {
                badge.SetPrice(cached.ExaltedValue, cached.DivineValue);
                return;
            }

            badge.SetPending();
            return;
        }

        badge.SetPrice(0, 0, "?");
    }

    private async Task ResolvePendingUniquesBackgroundAsync(
        List<(RitualSlotBadgeVm Badge, ParsedPoe2Item Item, ItemSlotFootprint Footprint, string RawText)> pending,
        CancellationToken ct)
    {
        var exPerDiv = Math.Max(1.0, _ninja.Snapshot.ExaltedPerDivine);
        var byKey = pending.GroupBy(p => BuildUniqueCacheKey(p.Item), StringComparer.OrdinalIgnoreCase);
        var dirtyCache = false;

        foreach (var group in byKey)
        {
            if (ct.IsCancellationRequested)
                return;

            var sampleItem = group.First().Item;
            double exVal = 0;
            double divVal = 0;
            string? customLbl = null;

            if (_uniqueFloorCache.TryGetValue(group.Key, out var hit) &&
                DateTime.UtcNow - hit.CachedUtc < UniqueCacheTtl)
            {
                exVal = hit.ExaltedValue;
                divVal = hit.DivineValue;
            }
            else
            {
                try
                {
                    var opts = new TradeSearchOptions
                    {
                        League = _config.League,
                        StatusOption = _config.ListingStatus,
                        PoeSessId = _config.PoeSessId,
                        CollapseByAccount = true,
                        RarityFilter = RarityFilterOption.Unique,
                        LockBaseType = true
                    };

                    var res = await _tradeClient.SearchAsync(sampleItem, opts, ct);
                    if (res.IsRateLimited)
                    {
                        customLbl = "⏳ лимит";
                    }
                    else if (!string.IsNullOrEmpty(res.ErrorMessage))
                    {
                        customLbl = "?";
                    }
                    else if (res.Listings.Count > 0)
                    {
                        var valid = res.Listings.Where(l => !l.IsPriceFixOutlier).ToList();
                        if (valid.Count == 0)
                            valid = res.Listings;

                        exVal = valid[0].ExaltedEquivalent;
                        divVal = exVal / exPerDiv;
                        _uniqueFloorCache[group.Key] = new CachedUniqueFloor(exVal, divVal, DateTime.UtcNow);
                        dirtyCache = true;
                    }
                    else
                    {
                        customLbl = "нет";
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    customLbl = "?";
                }
            }

            foreach (var entry in group)
                entry.Badge.SetPrice(exVal, divVal, customLbl);

            _hudWindow.ViewModel.RecomputeTopPickAndSummary();
        }

        if (dirtyCache)
            SaveUniqueCacheToDisk();
    }

    private string BuildUniqueCacheKey(ParsedPoe2Item item)
    {
        var variants = string.Join(",", item.Mods
            .Where(m => m.IsChecked && m.MatchedStat != null)
            .Select(m => m.MatchedStat!.Id)
            .OrderBy(s => s, StringComparer.Ordinal));
        return $"{_config.League}|{item.EffectiveSearchName}|{item.EffectiveSearchBaseType}|{variants}";
    }

    private string GetUniqueCacheFilePath() => Path.Combine(_cacheDir, "ritual_unique_floors_v1.json");

    private void LoadUniqueCacheFromDisk()
    {
        try
        {
            var path = GetUniqueCacheFilePath();
            if (!File.Exists(path))
                return;

            var dict = JsonSerializer.Deserialize<Dictionary<string, CachedUniqueFloor>>(File.ReadAllText(path));
            if (dict == null)
                return;

            var now = DateTime.UtcNow;
            foreach (var kv in dict)
            {
                if (now - kv.Value.CachedUtc < UniqueCacheTtl)
                    _uniqueFloorCache[kv.Key] = kv.Value;
            }
        }
        catch { }
    }

    private void SaveUniqueCacheToDisk()
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            var now = DateTime.UtcNow;
            var fresh = _uniqueFloorCache
                .Where(kv => now - kv.Value.CachedUtc < UniqueCacheTtl)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(GetUniqueCacheFilePath(), JsonSerializer.Serialize(fresh));
        }
        catch { }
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
            // Find first empty column on that row (or right edge of grid) so PoE 2 hides the item tooltip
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
