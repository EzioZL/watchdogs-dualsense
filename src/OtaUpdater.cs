using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DS5WD
{
    public sealed class OtaUpdateInfo
    {
        public string LatestTag = "";
        public string LatestVersion = "";
        public string DownloadUrl = "";
        public string ReleasePageUrl = "";
        public string Summary = "";
        public bool HasUpdate;
        public string Error = "";
    }

    /// <summary>
    /// GitHub Releases 免限流在线 OTA 检查、校验下载与无损热替换更新器。
    ///   1. 通过 releases/latest 的 HTTP 302 跳转读取最新 Tag，彻底规避 GitHub REST API 匿名限流；
    ///   2. 下载 ZIP 后先用 ZipFile 预校验完整性与 WatchDogs_DS5.exe 存在性；
    ///   3. 热替换时自动停止 DS5Engine、保留用户的 config.ini 与 logs\，替换完自动拉起新版。
    /// </summary>
    public static class OtaUpdater
    {
        public const string RepoOwner = "EzioZL";
        public const string RepoName = "watchdogs-dualsense";
        public const string LatestReleaseUrl = "https://github.com/EzioZL/watchdogs-dualsense/releases/latest";
        public const string LatestApiUrl = "https://api.github.com/repos/EzioZL/watchdogs-dualsense/releases/latest";

        static readonly HttpClient _dlClient = CreateClient(allowRedirect: true, timeoutSec: 180);

        static HttpClient CreateClient(bool allowRedirect, int timeoutSec)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = allowRedirect,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("WatchDogs-DS5-Updater/1.0");
            return c;
        }

        public static async Task<OtaUpdateInfo> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
        {
            var info = new OtaUpdateInfo
            {
                ReleasePageUrl = LatestReleaseUrl
            };

            try
            {
                string tag = "";
                string downloadUrl = "";

                // 策略 A：通过 /releases/latest 302 跳转拿最新 Tag（永不触发 GitHub API 60次/小时限流）
                using (var noRedir = CreateClient(allowRedirect: false, timeoutSec: 15))
                using (var req = new HttpRequestMessage(HttpMethod.Head, LatestReleaseUrl))
                using (var resp = await noRedir.SendAsync(req, ct).ConfigureAwait(false))
                {
                    if ((int)resp.StatusCode >= 300 && (int)resp.StatusCode < 400 && resp.Headers.Location != null)
                    {
                        string loc = resp.Headers.Location.IsAbsoluteUri
                            ? resp.Headers.Location.AbsoluteUri
                            : new Uri(new Uri("https://github.com"), resp.Headers.Location).AbsoluteUri;
                        info.ReleasePageUrl = loc;
                        var m = Regex.Match(loc, @"/releases/tag/([^/?#]+)$", RegexOptions.IgnoreCase);
                        if (m.Success)
                            tag = Uri.UnescapeDataString(m.Groups[1].Value);
                    }
                }

                // 策略 B：补充尝试 GitHub API 拿精准资产直链（失败或限流时静默忽略，用规范直链兜底）
                try
                {
                    using var apiClient = CreateClient(allowRedirect: true, timeoutSec: 10);
                    apiClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                    using var resp = await apiClient.GetAsync(LatestApiUrl, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        if (string.IsNullOrEmpty(tag))
                        {
                            var mt = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (mt.Success) tag = mt.Groups[1].Value;
                        }
                        var mAsset = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.zip)\"", RegexOptions.IgnoreCase);
                        if (mAsset.Success)
                            downloadUrl = mAsset.Groups[1].Value.Replace("\\/", "/");
                        var mHtml = Regex.Match(json, "\"html_url\"\\s*:\\s*\"(https://github\\.com/[^\"]+/releases/tag/[^\"]+)\"");
                        if (mHtml.Success)
                            info.ReleasePageUrl = mHtml.Groups[1].Value.Replace("\\/", "/");
                    }
                }
                catch { }

                if (string.IsNullOrWhiteSpace(tag))
                {
                    info.Error = "未能解析 GitHub 最新发布版本号";
                    return info;
                }

                string cleanRemote = tag.Trim().TrimStart('v', 'V');
                string cleanLocal = (currentVersion ?? "0.0.0").Trim().TrimStart('v', 'V');
                if (string.IsNullOrEmpty(downloadUrl))
                {
                    downloadUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{tag}/DS5WatchDogs-v{cleanRemote}-win64.zip";
                }

                info.LatestTag = tag;
                info.LatestVersion = cleanRemote;
                info.DownloadUrl = downloadUrl;
                info.HasUpdate = CompareVersions(cleanRemote, cleanLocal) > 0;
                return info;
            }
            catch (Exception ex)
            {
                info.Error = ex.Message;
                return info;
            }
        }

        public static int CompareVersions(string a, string b)
        {
            if (TryParseVer(a, out var va) && TryParseVer(b, out var vb))
                return va.CompareTo(vb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static bool TryParseVer(string s, out Version v)
        {
            v = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(s)) return false;
            var m = Regex.Match(s, @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            if (!m.Success) return false;
            int maj = int.Parse(m.Groups[1].Value);
            int min = int.Parse(m.Groups[2].Value);
            int pat = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            int rev = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
            v = new Version(maj, min, pat, rev);
            return true;
        }

        /// <summary>下载新版 ZIP 到临时目录，回调 0..100 进度并预校验压缩包内容。</summary>
        public static async Task<string> DownloadAndVerifyZipAsync(
            OtaUpdateInfo info,
            IProgress<int> progress,
            CancellationToken ct = default)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "WatchDogs_DS5_OTA");
            Directory.CreateDirectory(tempRoot);
            string safeTag = Regex.Replace(info.LatestTag ?? "latest", @"[^a-zA-Z0-9._-]", "_");
            string zipPath = Path.Combine(tempRoot, $"update_{safeTag}.zip");
            string partPath = zipPath + ".part";
            if (File.Exists(partPath)) File.Delete(partPath);

            using (var resp = await _dlClient.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1L;
                long received = 0;
                int lastPct = -1;

                using (var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                {
                    var buf = new byte[65536];
                    int n;
                    while ((n = await net.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                        received += n;
                        if (total > 0)
                        {
                            int pct = (int)Math.Min(100, (received * 100L) / total);
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                progress?.Report(pct);
                            }
                        }
                    }
                }
            }

            // 预校验 ZIP 完整性及核心文件
            bool hasHubExe = false;
            using (var z = ZipFile.OpenRead(partPath))
            {
                foreach (var entry in z.Entries)
                {
                    if (entry.Name.Equals("WatchDogs_DS5.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        hasHubExe = true;
                        break;
                    }
                }
            }
            if (!hasHubExe)
            {
                try { File.Delete(partPath); } catch { }
                throw new InvalidDataException("下载的更新包不完整（未包含 WatchDogs_DS5.exe）");
            }

            if (File.Exists(zipPath)) File.Delete(zipPath);
            File.Move(partPath, zipPath);
            progress?.Report(100);
            return zipPath;
        }

        /// <summary>
        /// 解压更新包并拉起外部热替换脚本（自动保留 config.ini 与 logs\），完成后自动重启新版控制中心。
        /// 调用方在返回后应立刻退出当前进程释放文件锁。
        /// </summary>
        public static void LaunchHotSwapUpdater(string zipPath, string appDir, int currentPid)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "WatchDogs_DS5_OTA");
            string extractDir = Path.Combine(tempRoot, "extracted");
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
            Directory.CreateDirectory(extractDir);

            ZipFile.ExtractToDirectory(zipPath, extractDir);

            // 自动定位包内真正的根目录（兼容外层包一层 WatchDogs_DS5\ 的标准发布结构）
            string srcRoot = extractDir;
            if (!File.Exists(Path.Combine(srcRoot, "WatchDogs_DS5.exe")))
            {
                string nested = Path.Combine(extractDir, "WatchDogs_DS5");
                if (File.Exists(Path.Combine(nested, "WatchDogs_DS5.exe")))
                {
                    srcRoot = nested;
                }
                else
                {
                    foreach (var d in Directory.GetDirectories(extractDir))
                    {
                        if (File.Exists(Path.Combine(d, "WatchDogs_DS5.exe")))
                        {
                            srcRoot = d;
                            break;
                        }
                    }
                }
            }

            if (!File.Exists(Path.Combine(srcRoot, "WatchDogs_DS5.exe")))
                throw new InvalidDataException("解压后的更新目录中未找到 WatchDogs_DS5.exe");

            // 保护用户现有 config.ini：如果目标已有配置，从待覆盖源中删掉默认 config.ini
            string dstCfg = Path.Combine(appDir, "config.ini");
            string srcCfg = Path.Combine(srcRoot, "config.ini");
            if (File.Exists(dstCfg) && File.Exists(srcCfg))
            {
                try { File.Delete(srcCfg); } catch { }
            }

            string scriptPath = Path.Combine(tempRoot, "apply_update.ps1");
            string psScript = @"param(
    [int]$ParentPid,
    [string]$SrcDir,
    [string]$DstDir,
    [string]$CleanupDir
)
$ErrorActionPreference = 'SilentlyContinue'
for ($i = 0; $i -lt 40; $i++) {
    if (-not (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}
Get-Process -Name 'DS5Engine' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$srcPrefix = $SrcDir.TrimEnd('\', '/')
Get-ChildItem -Path $SrcDir -Recurse -File -Force | ForEach-Object {
    $rel = $_.FullName.Substring($srcPrefix.Length).TrimStart('\', '/')
    if ($rel -match '^(?i)logs(\\|/)') { return }
    $target = Join-Path $DstDir $rel
    $parent = Split-Path -Path $target -Parent
    if ($parent -and -not (Test-Path $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    for ($r = 0; $r -lt 12; $r++) {
        try {
            Copy-Item -Path $_.FullName -Destination $target -Force -ErrorAction Stop
            break
        } catch {
            Start-Sleep -Milliseconds 300
        }
    }
}

$exe = Join-Path $DstDir 'WatchDogs_DS5.exe'
if (Test-Path $exe) {
    Start-Process -FilePath $exe -WorkingDirectory $DstDir
}
Start-Sleep -Seconds 2
Remove-Item -Path $CleanupDir -Recurse -Force -ErrorAction SilentlyContinue
";
            File.WriteAllText(scriptPath, psScript, new UTF8Encoding(false));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -ParentPid {currentPid} -SrcDir \"{srcRoot}\" -DstDir \"{appDir}\" -CleanupDir \"{tempRoot}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
    }
}
