# SENTINEL MIN 安装器

iOS 26 暗色风格的单窗口安装器，Tauri 2 + 一段内嵌载荷（`src-tauri/payload/payload.zip`）。

窗口 520×448，无系统边框、透明圆角，标题栏可拖动。

## 流程

```
引导 1/3（品牌） → 引导 2/3（三个功能） → 引导 3/3（检测路径 + 固定清单）
    → 安装中（进度 + 逐条日志） → 完成
卸载：挽留页（先说会失去什么） → 已卸载（设置文件保留）
```

- 组件不让用户选：只有「游戏面板」和「服务端模组」两个 dll，固定全装
- 目录检测：`EscapeFromTarkov.exe` / `BepInEx` / `SPT_Runtime\user\mods` / BigBrain 四项
- 卸载保留 `BepInEx\config\SENTINEL-Min.json`，重装读回原开关
- 安装时写 `HKCU\...\Uninstall\SENTINEL MIN` 卸载项，`--uninstall` 启动直接进挽留页

## 构建

```powershell
# 1) 打包载荷（读 ..\bin\Release 与 ..\Server\bin\Release\net10.0）
pwsh -File scripts\build-payload.ps1 -SptClientDir "E:\EFT"

# 2) 编译安装器（离线，依赖已在 cargo 缓存里）
cd src-tauri
cargo build --release --offline

# 3) 产物
dist\SENTINEL-MIN-Setup.exe
```

## 目录

| 路径 | 作用 |
| --- | --- |
| `ui/index.html` | 全部界面与交互（无框架，原生 JS + `__TAURI__.core.invoke`） |
| `src-tauri/src/main.rs` | `detect_path` / `install` / `uninstall` / `open_path` / `product_info` |
| `src-tauri/payload/payload.zip` | 内嵌载荷，`include_bytes!` 编进 exe |
| `scripts/build-payload.ps1` | 从插件与服务端产物生成 payload.zip |
