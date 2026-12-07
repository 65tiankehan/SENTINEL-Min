# SENTINEL MIN

> Small, deliberately limited mod for **single-player / offline PvE** on SPT 4.1.6.
> Current version **0.1.25**. Four tabs: **Guard / Items / Repair / Settings**.
> A teammate that actually fights, and a way to make the gear you already own behave better — nothing else.

单人 / 本地 PvE 专用的小体量 mod。当前版本 **0.1.25**，四个页签：**保镖 / 玩家 / 维修 / 设置**。

## 这是什么

| 页签 | 做什么 |
| --- | --- |
| **保镖** | 走游戏官方 bot 管线（自定义 BigBrain 层）生成 AI 队友：跟随、脱离、找掩体、交战、自己包扎。不是脚本 NPC，不读进程内存。 |
| **玩家** | 五个子页签，每个一屏：**医疗 6 样**（IFAK / Grizzly / Propital / 肾上腺素 / 夹板 / MULE）、**食品 4 样**、**弹药 4 种**（按枪族，1 组 = 120 发）、**手雷 4 种**、**贵重 4 样**。每行选数量 ×0–×3，点「发放到背包」，只发勾选的，不覆盖已有物品。 |
| **维修** | 给身上的武器与护甲写入**原版** `BuffComponent` 附魔（散布 / 卡壳防护 / 减伤），不加自定义属性。 |
| **设置** | 中 / 英 / 日 / 俄四语（即时生效并记盘）、面板音效、诊断日志、恢复默认、关闭面板。 |

另有一张「**子弹模式**」卡（在玩家页 · 弹药子页签）：**普通 / 冲击 / 吸血**，只影响你自己打出的子弹。

完整版（`SENTINEL`，3.x）另含战绩、弹道、雷达、价值榜等；MIN 故意只保留「让你多一个会打仗的队友」和
「让你身上的东西好用一点」这两件事。

## 下载

- 安装器 · 直连：<https://github.com/65tiankehan/SENTINEL-Min-Dist/releases/latest>
- 安装器 · 镜像：`https://gh-proxy.com/https://github.com/65tiankehan/SENTINEL-Min-Dist/releases/latest`
- Mod 包（Forge / 手动）：与 Release 同一页的 `SENTINEL-MIN-<版本>.zip`，根目录即游戏目录结构
- 交流 / 反馈：<https://kook.vip/nvTaEr>

配套文档：`docs/发布稿-0.1.25.md`（面向使用者）· `docs/Forge-上架-0.1.25.md`（上架字段与打包口径）· `docs/Forge-描述-0.1.25.md`（商店长文案原文）

## 安装

1. 运行 `SENTINEL-MIN-Setup.exe`：自动探测 `E:\EFT` → `D:\EFT` → `C:\EFT` → `E:\SPT` → `D:\SPT`，也可手动换目录；
2. 一个按钮同时装客户端面板与服务端模组，写卸载项，`BepInEx\config\SENTINEL-Min.json` 在重装与卸载时都保留；
3. 进图按 **F7** 开关面板（完整版 `SENTINEL` 用 F8，两者同装不抢键）。

手动安装：`SENTINEL.Min.dll` → `BepInEx\plugins\SENTINEL.Min\`，`SENTINEL.Min.Server.dll` → `user\mods\SENTINEL.Min.Server\`。

## 依赖

- **SPT 4.1.6**（客户端与服务端版本必须一致）
- **BepInEx 5.4.23.x**
- **DrakiaXYZ-BigBrain 1.5.0+** —— 保镖必需；缺了保镖能生成但不会动（安装器会检测并在装完后提示）

## 构建

```powershell
dotnet build -c Release -p:SptClientDir=E:\EFT
```

产物：`bin\Release\SENTINEL.Min.dll`（面板）与 `SENTINEL.Min.Server.dll`（服务端）。
版本号唯一真相源是 `Shared/BuildInfo.cs` 的 `const string Version`，csproj 用正则读取，其它地方不许出现版本字面量。

## 日志

全部写进 `BepInEx\LogOutput.log`，按前缀过滤：

- `[MIN]` 面板与发放动作
- `[BotSpawn]` 保镖生成链路与阶段
- `[perf]` 帧耗时摘要（每 5 秒一行）
- `[compat]` 启动时的插件清单与热点补丁冲突

诊断日志可在设置页关掉。

## 兼容与边界

- 只为 SPT 4.1.6 编译，其它版本不加载；
- 只用游戏自身接口（Harmony 补丁 + 官方 bot 管线 + 原版物品/附魔）；
- 只用于单人 / 离线 PvE，不连服务器、不改存档、不做联机补偿；
- 所有功能开关默认关闭，由玩家自己打开。

## 版本线

| 产品 | 版本线 | 说明 |
| --- | --- | --- |
| SENTINEL MIN（本仓库） | `0.x` | 对外主力，小体量 |
| SENTINEL（完整版） | `3.x` | 全功能 |
| SENTINEL Pro | `1.x` | 授权后单独下载，独立 `1.x` 线 |

## 更新日志

最新变更见 [CHANGELOG.md](CHANGELOG.md)。0.1.25 起：

- **0.1.25** —— 安装器支持 简体中文 / English / Русский：按系统语言自动判定，标题栏常驻「中 / EN / RU」可手切并记住选择；
- **0.1.24** —— 修冲击弹打不掉血：`DamageInfo` 只能由真实 `Shot` 构造，传 `null` 在构造器内 NRE；
- **0.1.23** —— 修冲击波永远 `hit=0`：重叠查询 64 槽缓冲被静态碰撞体填满，改 512 并在满载时回退全量查询；
- **0.1.20–0.1.22** —— 子弹模式（普通 / 冲击 / 吸血）、弹药与手雷子页签、面板细节修复。

## 许可

[MIT](LICENSE) © 2026 65tiankehan

## 声明

- 只用于单人 / 离线 PvE；
- 只使用游戏自身接口（Harmony 补丁 + 官方 bot 管线 + 原版物品）；
- 所有功能开关默认关闭，由玩家自己打开。

设计与取舍详见 `docs/MIN-功能范围.md`，面板稿见 `docs/design/`。
