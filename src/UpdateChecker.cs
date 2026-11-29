using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using StArray.ModManager.Manager;

namespace LevelLoader;

/// <summary>
/// GitHub Releases 自动更新（与 iidamie 系 mod 相同的做法）：
///   GET /repos/{owner}/{repo}/releases/latest
///   读 tag_name 比较版本，assets[].browser_download_url 拿 zip
///   zip 内路径约定：LevelLoader/LevelLoader.dll
///   覆盖前先备份 .LevelLoader-backup-{旧版本}
/// </summary>
public static class UpdateChecker
{
    private const string Tag = "LevelLoader.Update";

    // ★ 改成你自己的仓库
    private const string RepoApi = "https://api.github.com/repos/LittleDCE/ADOFAI-LevelLoader/releases/latest";

    private const string PackageEntry = "LevelLoader/LevelLoader.dll";
    private static readonly HttpClient Http = CreateClient();

    public static volatile string? LatestTag;
    public static volatile string? DownloadUrl;
    public static volatile string Status = "";
    private static int _busy;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LevelLoader-Mod");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static bool Busy => Volatile.Read(ref _busy) == 1;
    public static bool HasUpdate => LatestTag != null && DownloadUrl != null;

    /// <summary>后台检查更新（不阻塞）</summary>
    public static void CheckAsync(string currentVersion)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Status = "检查中…";
        _ = Task.Run(async () =>
        {
            try
            {
                var json = await Http.GetStringAsync(RepoApi).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
                string url = "";
                if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        if (!a.TryGetProperty("browser_download_url", out var u)) continue;
                        var s = u.GetString() ?? "";
                        if (s.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                            s.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        {
                            url = s;
                            break;
                        }
                    }
                }

                LatestTag = tag;
                DownloadUrl = url;

                if (string.IsNullOrEmpty(tag)) { Status = "无法解析版本信息"; }
                else if (string.IsNullOrEmpty(url)) { Status = "该版本没有可下载的包"; }
                else if (IsNewer(tag, currentVersion)) { Status = "发现新版本 " + tag; Logger.Info(Tag, "update available: " + tag, null, 0); }
                else { Status = "已是最新（" + currentVersion + "）"; }
            }
            catch (Exception e)
            {
                Status = "检查失败: " + e.Message;
                Logger.Warn(Tag, "check failed: " + e.Message, null, 0);
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        });
    }

    /// <summary>下载并覆盖当前 dll（后台执行，完成后需要重启游戏）</summary>
    public static void ApplyAsync(string modDir, string currentVersion)
    {
        if (!HasUpdate) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        var url = DownloadUrl!;
        Status = "下载中…";

        _ = Task.Run(async () =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), "levelloader-update-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
                Directory.CreateDirectory(tmp);
                var pkg = Path.Combine(tmp, "pkg.zip");
                File.WriteAllBytes(pkg, bytes);

                string? dllPath = null;
                if (url.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    dllPath = pkg;   // 直接给 dll 的情况
                }
                else
                {
                    using var zip = ZipFile.OpenRead(pkg);
                    foreach (var e in zip.Entries)
                    {
                        var full = e.FullName.Replace('\\', '/');
                        if (full.EndsWith(PackageEntry, StringComparison.OrdinalIgnoreCase) ||
                            full.EndsWith("/LevelLoader.dll", StringComparison.OrdinalIgnoreCase))
                        {
                            dllPath = Path.Combine(tmp, "LevelLoader.new.dll");
                            e.ExtractToFile(dllPath, true);
                            break;
                        }
                    }
                }

                if (dllPath == null || !File.Exists(dllPath))
                {
                    Status = "更新包里缺少 " + PackageEntry;
                    return;
                }

                var target = Path.Combine(modDir, "LevelLoader.dll");
                var backup = Path.Combine(modDir, ".LevelLoader-backup-" + currentVersion);
                try { if (File.Exists(target)) File.Copy(target, backup, true); } catch { }

                try
                {
                    File.Copy(dllPath, target, true);
                    Status = "已更新到 " + LatestTag + "，重启游戏生效";
                    Logger.Info(Tag, "updated to " + LatestTag, null, 0);
                }
                catch (Exception e)
                {
                    // Linux 上正在映射的 dll 可能不允许覆盖，退回到“手动替换”
                    var fallback = Path.Combine(modDir, "LevelLoader.new.dll");
                    try { File.Copy(dllPath, fallback, true); } catch { }
                    Status = "无法自动替换（" + e.Message + "），已放到 LevelLoader.new.dll";
                }
            }
            catch (Exception e)
            {
                Status = "更新失败: " + e.Message;
                Logger.Error(Tag, "apply failed: " + e.Message, null, 0);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
                Interlocked.Exchange(ref _busy, 0);
            }
        });
    }

    /// <summary>粗略版本比较：v1.2.3 / 1.2.3 都能处理</summary>
    private static bool IsNewer(string remote, string local)
    {
        static int[] Parse(string v)
        {
            v = v.TrimStart('v', 'V');
            var parts = v.Split('-')[0].Split('.');
            var nums = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i], out nums[i]);
            return nums;
        }
        var r = Parse(remote);
        var l = Parse(local);
        for (int i = 0; i < Math.Max(r.Length, l.Length); i++)
        {
            int a = i < r.Length ? r[i] : 0;
            int b = i < l.Length ? l[i] : 0;
            if (a != b) return a > b;
        }
        return false;
    }
}
