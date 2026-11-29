using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using StArray.ModManager.Behaviours;
using StArray.ModManager.Manager;
using StArray.ModManager.Runtime;
using StArray.ModManager.RuntimeAbstractions;

[assembly: ModEntryPoint(typeof(LevelLoader.LevelLoaderMod))]

namespace LevelLoader;

/// <summary>
/// 自定义关卡加载（so 版）。
/// 实际加载由 headless 版 libadofailoader.so 完成（它负责 il2cpp 管线 hook 与
/// 字符串 bug 修正），本 mod 只提供界面和一次入队调用。
/// 如果 APK 里没有那个 so，界面会提示"当前版本不支持此模组"。
/// </summary>
public sealed class LevelLoaderMod : IModPlugin, IModSettings
{
    private const string Tag = "LevelLoader";
    private const string DefaultDir = "/storage/emulated/0/ADOFAI/Levels";
    private const string UnsupportedText = "很抱歉，您当前的版本并不支持此模组";

    // ---- libadofailoader.so 导出
    [DllImport("libadofailoader.so", EntryPoint = "adofai_load_level")]
    private static extern int AdofaiLoadLevel([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport("libadofailoader.so", EntryPoint = "adofai_ready")]
    private static extern int AdofaiReady();

    public string Id => "com.dsh.levelloader";
    public string Name => "自定义关卡加载";
    public string Version => "2.1.0";
    public string Author => "DSH";
    public string Description => "选择并加载 .adofai 关卡，附带自动播放 / 不死开关。";
    public IReadOnlyList<string> Dependencies => Array.Empty<string>();

    private string _dir = DefaultDir;
    private readonly List<string> _paths = new();
    private readonly List<string> _names = new();
    private int _sel = -1;
    private string _status = "就绪";
    private float _scroll;
    private bool _auto, _nofail;

    // ---- so 可用性（只探测一次）
    private static bool? _soOk;
    private static bool SoAvailable()
    {
        if (_soOk.HasValue) return _soOk.Value;
        try
        {
            AdofaiReady();          // 能调到就说明 so 已加载
            _soOk = true;
        }
        catch (DllNotFoundException)
        {
            _soOk = false;
        }
        catch (EntryPointNotFoundException)
        {
            _soOk = false;          // so 存在但版本太旧、没有这个导出
        }
        catch
        {
            _soOk = true;           // 其它异常说明 so 本身加载成功了
        }
        return _soOk.Value;
    }

    private OptionApplier? _applier;

    public void OnLoad()
    {
        Logger.Info(Tag, "loaded (so=" + (SoAvailable() ? "yes" : "no") + ")", null, 0);
        try { _applier = BehaviourManager.Add(new OptionApplier()); } catch { }
        LoadSettings();
        Scan();
        UpdateChecker.CheckAsync(Version);
    }

    public void OnUnload() { }

    // ---------------------------------------------------------------- UI

    public void OnGui()
    {
        bool soOk = SoAvailable();

        if (ImGui.Checkbox("自动播放 (Auto)", ref _auto))
        {
            OptionApplier.WantAuto = _auto;
            _status = SetAutoplay(_auto) ? (_auto ? "自动播放已开启" : "自动播放已关闭") : "自动播放设置失败";
        }
        ImGui.SameLine();
        if (ImGui.Checkbox("不死 (No Fail)", ref _nofail))
        {
            OptionApplier.WantNoFail = _nofail;
            _status = SetNoFail(_nofail) ? (_nofail ? "不死已开启" : "不死已关闭") : "不死设置失败";
        }

        ImGui.Separator();

        if (ImGui.Button("刷新")) Scan();
        ImGui.SameLine();
        if (ImGui.Button("上级")) GoUp();
        ImGui.SameLine();
        if (ImGui.Button("数据目录"))
        {
            _dir = "/storage/emulated/0/Android/data/com.fizzd.connectedworlds/files";
            Scan();
        }

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputText("##dir", ref _dir, 512, ImGuiInputTextFlags.EnterReturnsTrue)) Scan();

        if (ImGui.Button("▲ 上滚")) _scroll -= 240f;
        ImGui.SameLine();
        if (ImGui.Button("▼ 下滚")) _scroll += 240f;
        ImGui.SameLine();
        ImGui.TextDisabled($"{_names.Count} 项");

        ImGui.BeginChild("LevelLoaderList", new Vector2(0, 240), ImGuiChildFlags.Borders);
        for (int i = 0; i < _names.Count; i++)
        {
            if (ImGui.Selectable(_names[i], _sel == i)) _sel = i;
        }
        if (_scroll != 0f)
        {
            ImGui.SetScrollY(Math.Max(0f, ImGui.GetScrollY() + _scroll));
            _scroll = 0f;
        }
        ImGui.EndChild();

        bool hasSel = _sel >= 0 && _sel < _paths.Count;
        bool selIsDir = hasSel && _paths[_sel].EndsWith("/");

        if (hasSel) ImGui.TextUnformatted((selIsDir ? "[文件夹] " : "[关卡] ") + _paths[_sel]);
        else ImGui.TextDisabled("未选择");

        if (selIsDir)
        {
            if (ImGui.Button("进入文件夹", new Vector2(160, 0)))
            {
                _dir = _paths[_sel].TrimEnd('/');
                Scan();
            }
        }
        else
        {
            bool canLoad = hasSel && soOk;
            if (!canLoad) ImGui.BeginDisabled();
            if (ImGui.Button("加载所选关卡", new Vector2(160, 0))) DoLoad(_paths[_sel]);
            if (!canLoad) ImGui.EndDisabled();

            if (!soOk)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.45f, 0.45f, 1f), UnsupportedText);
            }
            else
            {
                ImGui.SameLine();
                ImGui.TextUnformatted(_status);
            }
        }

        if (selIsDir && !soOk)
        {
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.45f, 0.45f, 1f), UnsupportedText);
        }

        DrawUpdateRow();
    }

    // ------------------------------------------------------------- 更新

    private void DrawUpdateRow()
    {
        ImGui.Separator();
        if (UpdateChecker.Busy) ImGui.BeginDisabled();
        if (ImGui.Button("检查更新")) UpdateChecker.CheckAsync(Version);
        if (UpdateChecker.Busy) ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.TextDisabled("当前 v" + Version);

        if (UpdateChecker.HasUpdate)
        {
            ImGui.SameLine();
            if (UpdateChecker.Busy) ImGui.BeginDisabled();
            if (ImGui.Button("更新到 " + UpdateChecker.LatestTag))
            {
                var dir = Path.GetDirectoryName(typeof(LevelLoaderMod).Assembly.Location);
                if (!string.IsNullOrEmpty(dir)) UpdateChecker.ApplyAsync(dir!, Version);
            }
            if (UpdateChecker.Busy) ImGui.EndDisabled();
        }

        var st = UpdateChecker.Status;
        if (!string.IsNullOrEmpty(st))
        {
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(0.7f, 0.9f, 1f, 1f), st);
        }
    }

    // ----------------------------------------------------------- 文件浏览

    private void GoUp()
    {
        try
        {
            var parent = Path.GetDirectoryName(_dir.TrimEnd('/'));
            if (string.IsNullOrEmpty(parent)) parent = "/storage/emulated/0";
            _dir = parent!;
            Scan();
        }
        catch (Exception e) { _status = "上级失败: " + e.Message; }
    }

    private void Scan()
    {
        _paths.Clear(); _names.Clear(); _sel = -1;
        try
        {
            if (Directory.Exists(_dir))
            {
                foreach (var d in Directory.GetDirectories(_dir).OrderBy(x => x))
                { _paths.Add(d + "/"); _names.Add(Path.GetFileName(d) + "/"); }
                foreach (var f in Directory.GetFiles(_dir, "*.adofai").OrderBy(x => x))
                { _paths.Add(f); _names.Add(Path.GetFileName(f)); }
                _status = $"{_names.Count} 项";
            }
            else _status = "目录不存在: " + _dir;
        }
        catch (Exception e) { _status = "扫描失败: " + e.Message; }
        SaveSettings();
    }

    // ------------------------------------------------------------- 加载

    private void DoLoad(string path)
    {
        try
        {
            if (!SoAvailable()) { _status = UnsupportedText; return; }

            int ready;
            try { ready = AdofaiReady(); }
            catch (Exception e)
            {
                _soOk = false;
                _status = UnsupportedText;
                Logger.Error(Tag, "ready failed: " + e.Message, null, 0);
                return;
            }

            if (ready == 0)
            {
                _status = "加载器 bindings 尚未就绪，请稍后再点";
                Logger.Warn(Tag, "adofai_ready()=0", null, 0);
                return;
            }

            try { SetAutoplay(_auto); } catch { }
            try { SetNoFail(_nofail); } catch { }

            int r = AdofaiLoadLevel(path);
            if (r != 0)
            {
                OptionApplier.WantAuto = _auto;
                OptionApplier.WantNoFail = _nofail;
                OptionApplier.ApplyAtTicks = DateTime.UtcNow.AddSeconds(2).Ticks;
                _status = "已排队加载: " + Path.GetFileName(path);
                Logger.Info(Tag, "adofai_load_level queued -> " + path, null, 0);
            }
            else
            {
                _status = "加载被拒绝";
                Logger.Warn(Tag, "adofai_load_level returned 0", null, 0);
            }
        }
        catch (Exception e)
        {
            _status = "失败: " + e.Message;
            Logger.Error(Tag, e.ToString(), null, 0);
        }
    }

    // ------------------------------------------------------------- 选项（反射，不依赖 so）

    private static (IAppDomain? domain, IRuntimeAssembly? asm) GetAssembly()
    {
        var domain = RuntimeManager.GetDomain();
        if (domain == null || !domain.IsValid) return (null, null);
        var asm = domain.OpenAssembly("Assembly-CSharp.dll");
        if (asm == null || !asm.IsValid) return (domain, null);
        return (domain, asm);
    }

    public static void ApplyOptions(bool auto, bool noFail, bool log)
    {
        try
        {
            var inst = new LevelLoaderMod();
            inst.SetAutoplay(auto);
            inst.SetNoFail(noFail);
            if (log) Logger.Info(Tag, "options re-applied after load (auto=" + auto + " noFail=" + noFail + ")", null, 0);
        }
        catch (Exception e) { Logger.Warn(Tag, "applyOptions: " + e.Message, null, 0); }
    }

    // 反射对象缓存（每帧调用时不再重复查找）
    private static IRuntimeMethod? _mGetData;
    private static IRuntimeField? _fAuto;
    private static IRuntimeField? _fNoFail;
    private static bool _resolved;

    private static void ResolveOptionObjects()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var (_, asm) = GetAssembly();
            if (asm == null) return;
            var rdc = asm.GetClass("", "RDC");
            var rd = asm.GetClass("", "RDConstants");
            if (rd != null && rd.IsValid) _fAuto = rd.GetField("auto");
            if (rdc != null && rdc.IsValid) _mGetData = rdc.GetMethod("get_data", 0);
            var gcs = asm.GetClass("", "GCS");
            if (gcs != null && gcs.IsValid) _fNoFail = gcs.GetField("useNoFail");
        }
        catch { }
    }

    private bool SetAutoplay(bool on)
    {
        try
        {
            ResolveOptionObjects();
            if (_mGetData == null || !_mGetData.IsValid || _fAuto == null || !_fAuto.IsValid) return false;

            nint data = _mGetData.InvokeStatic();
            if (data == nint.Zero) return false;

            _fAuto.SetValue<byte>(data, (byte)(on ? 1 : 0));
            return true;
        }
        catch (Exception e)
        {
            Logger.Error(Tag, "autoplay: " + e.Message, null, 0);
            return false;
        }
    }

    private bool SetNoFail(bool on)
    {
        try
        {
            ResolveOptionObjects();
            if (_fNoFail == null || !_fNoFail.IsValid) return false;
            _fNoFail.SetValue<byte>(0, (byte)(on ? 1 : 0));
            return true;
        }
        catch (Exception e)
        {
            Logger.Error(Tag, "nofail: " + e.Message, null, 0);
            return false;
        }
    }

    // ------------------------------------------------------------ 设置持久化

    private static string SettingsPath
    {
        get
        {
            try
            {
                var dll = typeof(LevelLoaderMod).Assembly.Location;
                var dir = Path.GetDirectoryName(dll);
                if (!string.IsNullOrEmpty(dir)) return Path.Combine(dir!, "settings.txt");
            }
            catch { }
            return "/storage/emulated/0/adofai/ModManager/mods/LevelLoader/settings.txt";
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var dir = File.ReadAllText(SettingsPath).Trim();
                if (!string.IsNullOrEmpty(dir)) _dir = dir;
            }
        }
        catch { }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, _dir);
        }
        catch { }
    }
}
