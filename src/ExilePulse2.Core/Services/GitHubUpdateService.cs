using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExilePulse2.Core.Services;

public sealed class UpdateCheckResult
{
    public bool IsUpdateAvailable { get; init; }
    public string CurrentVersionText { get; init; } = "1.1.0";
    public string LatestTag { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
    public string? DownloadUrl { get; init; }
    public string? AssetName { get; init; }
    public long AssetSizeBytes { get; init; }
    public string ReleaseNotes { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
}

public sealed class GitHubUpdateService
{
    private static readonly Regex RepoSlugRegex = new(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
    private readonly HttpClient _http;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        if (httpClient != null)
        {
            _http = httpClient;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                AllowAutoRedirect = true
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(120) };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ExilePulse2-Updater", "1.1.0"));
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }
    }

    public static Version GetCurrentVersion()
    {
        var raw = Assembly.GetEntryAssembly()?.GetName().Version
                  ?? typeof(GitHubUpdateService).Assembly.GetName().Version
                  ?? new Version(1, 1, 0);
        var major = Math.Max(0, raw.Major);
        var minor = Math.Max(0, raw.Minor);
        var build = raw.Build >= 0 ? raw.Build : 0;
        return new Version(major, minor, build);
    }

    public static bool TryParseTagVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var clean = tag.Trim();
        if (clean.StartsWith('v') || clean.StartsWith('V'))
            clean = clean[1..];

        var dashIdx = clean.IndexOf('-');
        if (dashIdx > 0)
            clean = clean[..dashIdx];
        var plusIdx = clean.IndexOf('+');
        if (plusIdx > 0)
            clean = clean[..plusIdx];

        if (!Version.TryParse(clean, out var parsed) || parsed == null)
            return false;

        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            parsed.Build >= 0 ? parsed.Build : 0);
        return true;
    }

    public static bool IsTrustedGitHubDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        var host = uri.Host.ToLowerInvariant();
        return host == "github.com" ||
               host.EndsWith(".github.com", StringComparison.Ordinal) ||
               host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        string repoSlug,
        Version? currentVersion = null,
        CancellationToken ct = default,
        string? installBaseDir = null)
    {
        var cur = currentVersion != null
            ? new Version(Math.Max(0, currentVersion.Major), Math.Max(0, currentVersion.Minor), currentVersion.Build >= 0 ? currentVersion.Build : 0)
            : GetCurrentVersion();
        var curText = $"{cur.Major}.{cur.Minor}.{cur.Build}";
        var baseDir = string.IsNullOrWhiteSpace(installBaseDir) ? AppContext.BaseDirectory : installBaseDir;
        var isNet10Runtime = Environment.Version.Major == 10;
        var hasLocalSelfContainedRuntime = isNet10Runtime && File.Exists(Path.Combine(baseDir, "coreclr.dll"));
        var hasGlobalNet10Runtime = isNet10Runtime && !hasLocalSelfContainedRuntime && File.Exists(Path.Combine(baseDir, "ExilePulse2.runtimeconfig.json"));

        var slug = (repoSlug ?? string.Empty).Trim().Trim('/');
        if (!RepoSlugRegex.IsMatch(slug))
        {
            return new UpdateCheckResult
            {
                IsUpdateAvailable = false,
                CurrentVersionText = curText,
                ErrorMessage = "Некорректный формат репозитория (ожидается owner/repo)"
            };
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{slug}/releases/latest");
            req.Headers.UserAgent.TryParseAdd("ExilePulse2-Updater/1.1.0");
            req.Headers.Accept.TryParseAdd("application/vnd.github+json");

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult
                {
                    IsUpdateAvailable = false,
                    CurrentVersionText = curText,
                    LatestTag = $"v{curText}",
                    ReleaseUrl = $"https://github.com/{slug}/releases"
                };
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    IsUpdateAvailable = false,
                    CurrentVersionText = curText,
                    ErrorMessage = $"GitHub API вернул HTTP {(int)resp.StatusCode}"
                };
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var hp) ? hp.GetString() ?? $"https://github.com/{slug}/releases" : $"https://github.com/{slug}/releases";
            var body = root.TryGetProperty("body", out var bp) ? bp.GetString() ?? string.Empty : string.Empty;

            if (!TryParseTagVersion(tagName, out var remoteVer))
            {
                return new UpdateCheckResult
                {
                    IsUpdateAvailable = false,
                    CurrentVersionText = curText,
                    LatestTag = tagName,
                    ReleaseUrl = htmlUrl,
                    ErrorMessage = $"Не удалось распознать версию тега '{tagName}'"
                };
            }

            string? bestUrl = null;
            string? bestName = null;
            long bestSize = 0;
            var bestScore = -1;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var np) ? np.GetString() ?? string.Empty : string.Empty;
                    var dlUrl = asset.TryGetProperty("browser_download_url", out var dp) ? dp.GetString() ?? string.Empty : string.Empty;
                    var size = asset.TryGetProperty("size", out var sp) && sp.TryGetInt64(out var sz) ? sz : 0L;

                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !IsTrustedGitHubDownloadUrl(dlUrl))
                        continue;

                    var score = 1;
                    if (string.Equals(name, "delta-patch-net10.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!hasLocalSelfContainedRuntime)
                            continue;
                        score = 12;
                    }
                    else if (string.Equals(name, "fxdep-patch-net10.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!hasGlobalNet10Runtime)
                            continue;
                        score = 12;
                    }
                    else
                    {
                        if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) score += 4;
                        if (name.Contains("ExilePulse", StringComparison.OrdinalIgnoreCase)) score += 2;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUrl = dlUrl;
                        bestName = name;
                        bestSize = size;
                    }
                }
            }

            var isNewer = remoteVer > cur;
            if (isNewer && string.IsNullOrEmpty(bestUrl))
            {
                return new UpdateCheckResult
                {
                    IsUpdateAvailable = false,
                    CurrentVersionText = curText,
                    LatestTag = tagName,
                    ReleaseUrl = htmlUrl,
                    ErrorMessage = $"В релизе {tagName} ещё не загружен .zip архив (сборка GitHub Actions в процессе)"
                };
            }

            return new UpdateCheckResult
            {
                IsUpdateAvailable = isNewer,
                CurrentVersionText = curText,
                LatestTag = tagName,
                ReleaseUrl = htmlUrl,
                DownloadUrl = bestUrl,
                AssetName = bestName,
                AssetSizeBytes = bestSize,
                ReleaseNotes = body
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                IsUpdateAvailable = false,
                CurrentVersionText = curText,
                ErrorMessage = $"Ошибка проверки обновлений: {ex.Message}"
            };
        }
    }

    public async Task<(string TempRootDir, string StagedAppDir)> DownloadAndStageUpdateAsync(
        string downloadUrl,
        IProgress<int>? percentProgress = null,
        CancellationToken ct = default)
    {
        if (!IsTrustedGitHubDownloadUrl(downloadUrl))
            throw new InvalidOperationException("Недопустимый URL загрузки обновления (разрешён только HTTPS GitHub).");

        var tempRoot = Path.Combine(Path.GetTempPath(), "ExilePulse2_Update_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var zipPath = Path.Combine(tempRoot, "release.zip");
        var extractDir = Path.Combine(tempRoot, "extracted");
        Directory.CreateDirectory(extractDir);

        using (var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
        {
            req.Headers.UserAgent.TryParseAdd("ExilePulse2-Updater/1.1.0");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
            await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long readTotal = 0;
            var lastPct = -1;
            int read;
            while ((read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                readTotal += read;
                if (totalBytes > 0 && percentProgress != null)
                {
                    var pct = (int)Math.Clamp(readTotal * 100L / totalBytes, 0, 100);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        percentProgress.Report(pct);
                    }
                }
            }
        }

        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        // Locate directory containing ExilePulse2.exe
        var exeMatch = Directory.GetFiles(extractDir, "ExilePulse2.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (string.IsNullOrEmpty(exeMatch))
            throw new FileNotFoundException("В скачанном архиве релиза не найден ExilePulse2.exe.");

        var stagedAppDir = Path.GetDirectoryName(exeMatch)!;

        // Safety: never allow a packaged settings.json to overwrite the user's local settings/POESESSID
        var packagedSettings = Path.Combine(stagedAppDir, "data", "settings.json");
        if (File.Exists(packagedSettings))
            File.Delete(packagedSettings);

        return (tempRoot, stagedAppDir);
    }

    public static string BuildUpdaterPowerShellScript(
        int waitPid,
        string tempRootDir,
        string stagedAppDir,
        string targetAppDir,
        string exeName = "ExilePulse2.exe")
    {
        static string EscPsSingleQuote(string s) => s.Replace("'", "''", StringComparison.Ordinal);

        var escapedTempRoot = EscPsSingleQuote(Path.GetFullPath(tempRootDir));
        var escapedStaged = EscPsSingleQuote(Path.GetFullPath(stagedAppDir));
        var escapedTarget = EscPsSingleQuote(Path.GetFullPath(targetAppDir));
        var escapedExe = EscPsSingleQuote(exeName);

        return $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $waitPid = {{waitPid}}
            $tempRoot = '{{escapedTempRoot}}'
            $stagedDir = '{{escapedStaged}}'
            $targetDir = '{{escapedTarget}}'
            $exePath = Join-Path $targetDir '{{escapedExe}}'

            for ($i = 0; $i -lt 40; $i++) {
                $p = Get-Process -Id $waitPid -ErrorAction SilentlyContinue
                if (-not $p) { break }
                Start-Sleep -Milliseconds 500
            }
            Start-Sleep -Milliseconds 400

            Get-ChildItem -LiteralPath $stagedDir -Force | ForEach-Object {
                if ($_.Name -ieq 'data') {
                    return
                }
                $dest = Join-Path $targetDir $_.Name
                for ($retry = 0; $retry -lt 6; $retry++) {
                    Copy-Item -LiteralPath $_.FullName -Destination $dest -Recurse -Force -ErrorAction SilentlyContinue
                    if ($?) { break }
                    Start-Sleep -Milliseconds 400
                }
            }

            if (Test-Path -LiteralPath $exePath) {
                Start-Process -FilePath $exePath -WorkingDirectory $targetDir
            }

            Start-Sleep -Seconds 2
            if (Test-Path -LiteralPath $tempRoot) {
                Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            }
            """;
    }

    public void LaunchUpdaterScriptAndShutdown(
        string tempRootDir,
        string stagedAppDir,
        string targetAppDir,
        Action shutdownCallback)
    {
        var scriptPath = Path.Combine(Path.GetTempPath(), $"exilepulse2_apply_{Guid.NewGuid():N}.ps1");
        var scriptContent = BuildUpdaterPowerShellScript(
            Environment.ProcessId,
            tempRootDir,
            stagedAppDir,
            targetAppDir);
        File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath()
        };
        Process.Start(psi);
        shutdownCallback();
    }
}
