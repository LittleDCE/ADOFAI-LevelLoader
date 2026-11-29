# LevelLoader —— A Dance of Fire and Ice 手机版自定义关卡加载

在 [StArray.ModManager](https://github.com/StArraySharp/StArray.ModManager) 里加载自定义 `.adofai` 关卡的 mod。

底层关卡加载能力来自 [ADOFAI-MobileLevelLoder](https://github.com/Harrot114514/ADOFAI-MobileLevelLoder)（MIT License，作者：不会起名的萝卜君），本项目使用它的 **headless 构建**（只保留关卡加载管线 hook，不绘制自带 UI），以便与 ModManager 的 ImGui 界面共存。

## 功能

- 浏览目录、选择并加载 `.adofai` 关卡
- 上滚 / 下滚按钮，选中文件夹后可点「进入文件夹」
- 自动播放（Auto）开关，持续保持（游戏重开/重载后自动恢复）
- 不死（No Fail）开关，同样持续保持
- APK 中缺少 `libadofailoader.so` 时，界面直接提示「很抱歉，您当前的版本并不支持此模组」，不会崩

## 依赖

| 组件 | 说明 |
|---|---|
| 游戏 | A Dance of Fire and Ice 手机版 `com.fizzd.connectedworlds` 3.3.1（arm64） |
| ModManager | StArray.ModManager 1.0.6 及以上（本 mod 仅引用其 dll，不随仓库分发） |
| libadofailoader.so | headless 构建，需放入 APK 的 `lib/arm64-v8a/` |

## 安装

### 1. 准备 APK

用 MT 管理器 / apktool 打开游戏 APK，做两件事：

**a. 放入 so**

```
lib/arm64-v8a/libadofailoader.so
```

> 从本仓库的 Releases 下载，或按下方「构建 so」自行编译。

**b. 在 dex 里加载它**

找到 `com.unity3d.player.UnityPlayerActivity`，在 `onCreate` 里加：

```smali
const-string v0, "adofailoader"
invoke-static {v0}, Ljava/lang/System;->loadLibrary(Ljava/lang/String;)V
```

重新打包、签名、安装。

### 2. 安装 mod

```
/storage/emulated/0/adofai/ModManager/mods/LevelLoader/LevelLoader.dll
```

（`adofai` 为大写 `ADOFAI` 也可以，取决于你的 ModManager 配置里的 `ModsDirectory`）

重启游戏，在 ModManager 面板里启用「自定义关卡加载」。

## 使用

1. 打开 ModManager → 自定义关卡加载
2. 目录默认 `/storage/emulated/0/ADOFAI/Levels`，`.adofai` 与歌曲/背景图放同一目录
3. 选中文件 → 「加载所选关卡」
4. 需要自动播放/不死就先勾上，重开也会保持

## 已知限制

- **游戏内「重新开始」**（暂停菜单里的重开）走的是游戏自己的路径，背景/装饰资源可能找不到（会弹窗、背景纯黑），但谱面、判定、音乐正常。用 mod 重新加载一次即可完全正常。
- 仅适配 3.3.1（`libil2cpp.so` BuildID `47b7ab40`），其他版本请自行验证。

## 构建 mod

```bash
# 需要 .NET 10 SDK，且本机已安装 StArray.ModManager
./build.sh /storage/emulated/0/ADOFAI/ModManager/manager
# 产物：LevelLoader.dll
```

`src/LevelLoader.csproj` 通过 `ManagerDir` 属性引用 `StArray.ModManager.dll` 与 `ImGui.NET.dll`，这两个文件**不随仓库分发**。

## 构建 so（可选）

基于上游仓库，本项目只改了 `loader/src/main.cpp` 与 `loader/src/render.cpp`：

1. **不安装渲染 hook**：`bootstrap` 里不调用 `render_install_egl_hook()`，避免与 ModManager 的 `eglSwapBuffers` hook 冲突
2. **导出接口**：`adofai_ready()` / `adofai_load_level(path)`，供 mod 通过 P/Invoke 调用
3. **加载改为入队**：`adofai_load_level` 内部走 `input_queue_load_level()`，由 `Input.get_touchCount` 的 hook 在正确时机执行

其余关卡加载管线 hook（`get_isInternalLevel`、`LoadLevel`、`RDFile`、`TextureManager`、`RenderTexture` 防护等）保持上游原样。

## 许可

- 本项目：MIT（见 `LICENSE`）
- 底层 `libadofailoader.so`：MIT，Copyright (c) 2026 不会起名的萝卜君，来自 [ADOFAI-MobileLevelLoder](https://github.com/Harrot114514/ADOFAI-MobileLevelLoder)
- StArray.ModManager：见其仓库

## 致谢

- [ADOFAI-MobileLevelLoder](https://github.com/Harrot114514/ADOFAI-MobileLevelLoder) —— 关卡加载管线与 il2cpp 状态的逆向
- [StArray.ModManager](https://github.com/StArraySharp/StArray.ModManager) —— mod 加载器与 ImGui 界面
