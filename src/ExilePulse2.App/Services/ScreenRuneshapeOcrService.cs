using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ExilePulse2.App.Interop;
using ExilePulse2.Core.Models;
using ExilePulse2.Core.Parsing;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using DrawingRect = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;

namespace ExilePulse2.App.Services;

public sealed class ScreenRuneshapeOcrService
{
    private readonly OcrEngine? _enEngine;
    private readonly OcrEngine? _ruEngine;

    public ScreenRuneshapeOcrService()
    {
        _enEngine = CreateEngine("en-US") ?? OcrEngine.TryCreateFromUserProfileLanguages();
        _ruEngine = CreateEngine("ru");
    }

    private static OcrEngine? CreateEngine(string tag)
    {
        try
        {
            var lang = new Language(tag);
            return OcrEngine.IsLanguageSupported(lang) ? OcrEngine.TryCreateFromLanguage(lang) : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<RuneshapeScanResult> ScanForegroundRuneshapeAsync(
        NinjaExchangeSnapshot snapshot,
        Func<string, string?>? ruToEnTranslator = null,
        IReadOnlyList<string>? knownGemNames = null,
        CancellationToken ct = default)
    {
        if (!NativeOverlayHooks.TryGetForegroundWindowBounds(out var bounds) || bounds.Width < 320 || bounds.Height < 240)
            return new RuneshapeScanResult(false, Array.Empty<RuneshapeRewardRow>(), 0, string.Empty);

        // Compute left-panel crop cleanly across 16:9, 16:10, and ultrawide (21:9 / 32:9) displays.
        // On ultrawide, PoE 2 anchors some UI panels to the screen edge and some to a 16:9 virtual frame;
        // check the direct left panel first, then the cursor region, then the 16:9 safe-frame left panel if ultrawide.
        var cropW = Math.Clamp((int)(bounds.Width * 0.44), 240, Math.Min(bounds.Width, (int)(bounds.Height * 1.1)));
        var cropH = Math.Clamp((int)(bounds.Height * 0.80), 200, bounds.Height);
        var cropX = bounds.Left;
        var cropY = Math.Clamp(bounds.Top + (int)(bounds.Height * 0.04), bounds.Top, Math.Max(bounds.Top, bounds.Bottom - cropH));

        using (var rawCrop = CaptureScreenRegion(cropX, cropY, cropW, cropH))
        {
            var res = await RecognizeAndParseAsync(rawCrop, snapshot, ruToEnTranslator, knownGemNames, ct);
            if (res.Rows.Count > 0)
                return res;
        }

        // Ultrawide centered 16:9 safe-frame left panel check (for 21:9 / 32:9 monitors)
        if (bounds.Width > bounds.Height * 2.05)
        {
            var safeW = (int)(bounds.Height * (16.0 / 9.0));
            var safeLeft = bounds.Left + (bounds.Width - safeW) / 2;
            var uwCropW = Math.Clamp((int)(safeW * 0.46), 240, Math.Max(240, bounds.Right - safeLeft));
            using var uwCrop = CaptureScreenRegion(safeLeft, cropY, uwCropW, cropH);
            var uwRes = await RecognizeAndParseAsync(uwCrop, snapshot, ruToEnTranslator, knownGemNames, ct);
            if (uwRes.Rows.Count > 0)
                return uwRes;
        }

        // Secondary fallback: scan a box around the cursor in case user hovered another UI/panel
        var cursor = NativeOverlayHooks.GetCursorScreenPosition();
        var curW = Math.Min(900, bounds.Width);
        var curH = Math.Min(560, bounds.Height);
        var curX = Math.Clamp(cursor.X - curW / 2, bounds.Left, Math.Max(bounds.Left, bounds.Right - curW));
        var curY = Math.Clamp(cursor.Y - curH / 2, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - curH));

        using var curCrop = CaptureScreenRegion(curX, curY, curW, curH);
        return await RecognizeAndParseAsync(curCrop, snapshot, ruToEnTranslator, knownGemNames, ct);
    }

    public async Task<RuneshapeScanResult> RecognizeAndParseAsync(
        Bitmap sourceBitmap,
        NinjaExchangeSnapshot snapshot,
        Func<string, string?>? ruToEnTranslator = null,
        IReadOnlyList<string>? knownGemNames = null,
        CancellationToken ct = default)
    {
        if (_enEngine == null && _ruEngine == null)
            return new RuneshapeScanResult(false, Array.Empty<RuneshapeRewardRow>(), 0, string.Empty);

        // Pass 1: high-quality bicubic upscaled original
        using (var upscaled = UpscaleForOcr(sourceBitmap))
        using (var softwareBitmap = ToSoftwareBitmap(upscaled))
        {
            var pass1 = await RunEnginesAndParseAsync(softwareBitmap, snapshot, ruToEnTranslator, knownGemNames, ct);
            if (pass1.Rows.Count > 0)
                return pass1;
        }

        // Pass 2: contrast-boosted grayscale fallback for dark/parchment Expedition UI
        using (var upscaled = UpscaleForOcr(sourceBitmap))
        using (var boosted = EnhanceContrastForOcr(upscaled))
        using (var softwareBitmap = ToSoftwareBitmap(boosted))
        {
            return await RunEnginesAndParseAsync(softwareBitmap, snapshot, ruToEnTranslator, knownGemNames, ct);
        }
    }

    private async Task<RuneshapeScanResult> RunEnginesAndParseAsync(
        SoftwareBitmap softwareBitmap,
        NinjaExchangeSnapshot snapshot,
        Func<string, string?>? ruToEnTranslator,
        IReadOnlyList<string>? knownGemNames,
        CancellationToken ct)
    {
        if (_enEngine != null)
        {
            var enRes = await _enEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            var enLines = enRes?.Lines?.Select(l => l.Text).ToList() ?? new List<string>();
            var parsedEn = RuneshapeOcrParser.ParseOcrLines(enLines, snapshot, ruToEnTranslator, knownGemNames);
            if (parsedEn.Rows.Count > 0)
                return parsedEn;
        }

        if (_ruEngine != null)
        {
            var ruRes = await _ruEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            var ruLines = ruRes?.Lines?.Select(l => l.Text).ToList() ?? new List<string>();
            var parsedRu = RuneshapeOcrParser.ParseOcrLines(ruLines, snapshot, ruToEnTranslator, knownGemNames);
            if (parsedRu.Rows.Count > 0)
                return parsedRu;
        }

        return new RuneshapeScanResult(false, Array.Empty<RuneshapeRewardRow>(), 0, string.Empty);
    }

    public async Task<IReadOnlyList<string>> RecognizeLinesAsync(Bitmap sourceBitmap, CancellationToken ct = default)
    {
        if (_enEngine == null && _ruEngine == null)
            return Array.Empty<string>();

        using var upscaled = UpscaleForOcr(sourceBitmap);
        var lines = await RecognizeLinesFromBitmapAsync(upscaled, ct);
        if (lines.Count > 0)
            return lines;

        using var boosted = EnhanceContrastForOcr(upscaled);
        return await RecognizeLinesFromBitmapAsync(boosted, ct);
    }

    /// <summary>
    /// Verifies in-memory (zero cursor movement!) that the captured header band above a candidate 12x10 grid
    /// explicitly contains the PoE 2 Ritual "FAVOURS" / "TRIBUTE" (EN) or "ПОДНОШЕНИЯ" / "НАГРАДЫ" / "ДАНЬ" (RU) title,
    /// guaranteeing Hideout Stash Tabs (12x12, 24x24 Quad, Currency, Map, Unique tabs) are NEVER scanned as Ritual.
    /// </summary>
    public async Task<bool> IsRitualFavoursHeaderPresentAsync(Bitmap headerBitmap, CancellationToken ct = default)
    {
        if (headerBitmap == null || (_enEngine == null && _ruEngine == null))
            return false;

        using var upscaled = UpscaleForOcr(headerBitmap);
        var verdict = await CheckRitualHeaderBitmapAsync(upscaled, ct);
        if (verdict.HasValue)
            return verdict.Value;

        using var boosted = EnhanceContrastForOcr(upscaled);
        var boostedVerdict = await CheckRitualHeaderBitmapAsync(boosted, ct);
        return boostedVerdict == true;
    }

    private async Task<bool?> CheckRitualHeaderBitmapAsync(Bitmap bmp, CancellationToken ct)
    {
        using var softwareBitmap = ToSoftwareBitmap(bmp);

        if (_enEngine != null)
        {
            var enRes = await _enEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            if (enRes?.Lines != null)
            {
                var enVerdict = EvaluateRitualHeaderLines(enRes.Lines.Select(l => l.Text));
                if (enVerdict.HasValue)
                    return enVerdict.Value;
            }
        }

        if (_ruEngine != null)
        {
            var ruRes = await _ruEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            if (ruRes?.Lines != null)
            {
                var ruVerdict = EvaluateRitualHeaderLines(ruRes.Lines.Select(l => l.Text));
                if (ruVerdict.HasValue)
                    return ruVerdict.Value;
            }
        }

        return null;
    }

    public static bool? EvaluateRitualHeaderLines(IEnumerable<string> lines)
    {
        var matchedRitual = false;
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var upper = raw.ToUpperInvariant();
            if (upper.Contains("STASH", StringComparison.Ordinal) ||
                upper.Contains("ТАЙНИК", StringComparison.Ordinal) ||
                upper.Contains("СУНДУК", StringComparison.Ordinal) ||
                upper.Contains("GAMBLE", StringComparison.Ordinal) ||
                upper.Contains("ТОРГОВ", StringComparison.Ordinal))
            {
                return false;
            }

            if (upper.Contains("FAVOUR", StringComparison.Ordinal) ||
                upper.Contains("FAVOR", StringComparison.Ordinal) ||
                upper.Contains("TRIBUT", StringComparison.Ordinal) ||
                upper.Contains("ДАНЬ", StringComparison.Ordinal) ||
                upper.Contains("ДАНИ", StringComparison.Ordinal) ||
                upper.Contains("ПОДНОШ", StringComparison.Ordinal) ||
                upper.Contains("НАГРАД", StringComparison.Ordinal) ||
                upper.Contains("МИЛОСТ", StringComparison.Ordinal) ||
                upper.Contains("РИТУАЛ", StringComparison.Ordinal))
            {
                matchedRitual = true;
            }
        }

        return matchedRitual ? true : null;
    }

    private async Task<IReadOnlyList<string>> RecognizeLinesFromBitmapAsync(Bitmap bmp, CancellationToken ct)
    {
        using var softwareBitmap = ToSoftwareBitmap(bmp);
        var lines = new List<string>();
        if (_enEngine != null)
        {
            var enRes = await _enEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            if (enRes?.Lines != null)
                lines.AddRange(enRes.Lines.Select(l => l.Text));
        }

        if (_ruEngine != null && lines.Count == 0)
        {
            var ruRes = await _ruEngine.RecognizeAsync(softwareBitmap).AsTask(ct);
            if (ruRes?.Lines != null)
                lines.AddRange(ruRes.Lines.Select(l => l.Text));
        }

        return lines;
    }

    private static Bitmap CaptureScreenRegion(int x, int y, int width, int height)
    {
        var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(x, y, 0, 0, new DrawingSize(width, height), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    private static Bitmap UpscaleForOcr(Bitmap src)
    {
        // Upscaling 2x-3x dramatically improves Windows OCR accuracy on PoE 2 parchment text
        var scale = (src.Width < 700 && src.Height < 700) ? 3 : ((src.Width < 1400 && src.Height < 1400) ? 2 : 1);
        var dst = new Bitmap(src.Width * scale, src.Height * scale, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, 0, 0, dst.Width, dst.Height);
        return dst;
    }

    internal static Bitmap EnhanceContrastForOcr(Bitmap src)
    {
        var dst = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rect = new DrawingRect(0, 0, src.Width, src.Height);
        var srcData = src.LockBits(rect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var dstData = dst.LockBits(rect, ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        try
        {
            var byteCount = Math.Abs(srcData.Stride) * src.Height;
            var pixels = new byte[byteCount];
            Marshal.Copy(srcData.Scan0, pixels, 0, byteCount);

            var stride = Math.Abs(srcData.Stride);
            for (var y = 0; y < src.Height; y++)
            {
                var rowStart = y * stride;
                for (var x = 0; x < src.Width; x++)
                {
                    var idx = rowStart + x * 4;
                    var b = pixels[idx];
                    var g = pixels[idx + 1];
                    var r = pixels[idx + 2];

                    // Weighted luminance + high-contrast S-curve stretch for gold/cream text on dark/parchment UI
                    var luma = (0.114 * b + 0.587 * g + 0.299 * r);
                    var stretched = Math.Clamp((luma - 82.0) * 2.15 + 115.0, 0.0, 255.0);
                    var val = (byte)stretched;

                    pixels[idx] = val;
                    pixels[idx + 1] = val;
                    pixels[idx + 2] = val;
                    pixels[idx + 3] = 255;
                }
            }

            Marshal.Copy(pixels, 0, dstData.Scan0, byteCount);
        }
        finally
        {
            src.UnlockBits(srcData);
            dst.UnlockBits(dstData);
        }

        return dst;
    }

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap bmp)
    {
        var rect = new DrawingRect(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var byteCount = Math.Abs(data.Stride) * bmp.Height;
            var pixels = new byte[byteCount];
            if (data.Stride == bmp.Width * 4)
            {
                Marshal.Copy(data.Scan0, pixels, 0, byteCount);
            }
            else
            {
                for (var row = 0; row < bmp.Height; row++)
                    Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * bmp.Width * 4, bmp.Width * 4);
            }

            return SoftwareBitmap.CreateCopyFromBuffer(
                pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                bmp.Width,
                bmp.Height,
                BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}
