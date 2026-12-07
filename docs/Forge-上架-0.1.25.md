# Forge 上架手册 · 0.1.25

给「在 forge.sp-tarkov.com 填表」这一件事留下的可复执行记录：填什么、为什么这么填、包怎么来、怎么验。
下次发新版只改版本号与哈希，其余照抄。

- 记录日期：2026-12-07
- 源码仓库：<https://github.com/65tiankehan/SENTINEL-Min>（MIT，已公开）
- 产物仓库：<https://github.com/65tiankehan/SENTINEL-Min-Dist>
- 上游约定：<https://forge.sp-tarkov.com/mod-guides> · <https://forge.sp-tarkov.com/api-docs>

---

## 一、先对齐「代码里的真值」

Forge 有两条字段会跟代码对账，填错会被拒或以后升级对不上：

| 字段 | 取值 | 来源（唯一真值） |
|---|---|---|
| Mod GUID | `com.sentinel.min` | `Shared/BuildInfo.cs` → `PluginGuid` |
| Version Number | `0.1.25` | 同文件 → `Version` |
| 适配 SPT | `~4.1.6` | 同文件 → `SptVersion` = 4.1.6 |

> 不要在表单里自创 GUID。第一次填表时我曾填成 `com.65tiankehan.sentinelmin`，与代码不一致——Forge 要求「与 mod 文件里的 GUID 一致，忽略大小写」，必须用 `com.sentinel.min`。

---

## 二、Create Mod 页（元信息）

| 字段 | 填法 |
|---|---|
| Name | `SENTINEL MIN` |
| Teaser | 见下「Teaser 原文」（≤255 字符） |
| Description | 见 `docs/Forge-描述-0.1.25.md`（英文主，中文速览副） |
| License | **MIT** |
| Category | **Bots**（保镖是主卖点）；次选 `Items`。18 个可选值为 Audio / Bots / Clothing / Equipment / Hideout / Items / Locales / Locations / Models / Other / Overhauls / Quests / Retextures / Scripting / Tools / Traders / UI / Weapons |
| Source Code Links | `https://github.com/65tiankehan/SENTINEL-Min`（仓库已转 public，匿名 raw 返回 200） |
| Thumbnail | 512×512 PNG，来自 `build/icons/icon-512.png`（深色圆角方块 + 橙色 M） |
| Contains Ads | 不勾 |
| Show Cheat Warning | **必须勾**——本 mod 提供保镖、一键发物资、原版维修附魔，属于 Forge 定义的「cheat-like」功能 |
| Disable Comments | 不勾 |
| Enable Issues | 不勾（问题走 KOOK 频道，Issues 留给仓库本身） |
| Comment Version Tags | 默认（Major Red / Minor Amber / Patch Amber） |
| Disable Add-ons / Mod Lists / Subscribe | 都不勾 |

### Teaser 原文（英文，≤255）

```
Spawn guard teammates who follow, take cover, fight and patch themselves up — plus one-click meds, food, ammo, grenades and valuables, three bullet effects, and vanilla buffs for your gun and armor. Small, offline PvE only.
```

---

## 三、Create Mod Version 页

| 字段 | 填法 |
|---|---|
| Version Number | `0.1.25` |
| Description | 见下「版本说明原文」 |
| Download Link | `https://github.com/65tiankehan/SENTINEL-Min-Dist/releases/download/min-0.1.25/SENTINEL-MIN-0.1.25.zip` |
| SPT Version Constraint | `~4.1.6`（若被拒，退 `>=4.1.6 <4.2.0`） |
| VirusTotal Links | 自己上传后回填 —— 见「五、VirusTotal」 |
| Fika Compatibility | **Compatibility Unknown**（纯单人 / 离线 PvE，未在 Fika 下测试） |
| Mod Dependencies | `DrakiaXYZ-BigBrain`，约束 `~1.5.0` |
| Publish Date | 留空（立即发布） |

### 版本说明原文（Markdown，可直接粘）

```markdown
## SENTINEL MIN 0.1.25

**New:** the installer now speaks 简体中文 / English / Русский — it detects your system locale on first launch (`ru*` → Russian, `zh*` → Chinese, everything else → English) and the title bar keeps a 中 / EN / RU switch. Your manual choice is remembered and wins next time.

### Fixed since 0.1.16

- **Shockwave never damaged anything.** The overlap query used a 64-slot buffer that static colliders filled up, so the target list was silently truncated (`col` was always 64). Raised to 512 with a full-query fallback when it fills up.
- **Shockwave still dealt no damage after that.** `DamageInfo` can only be built from a real `Shot`; passing `null` threw inside the constructor. Now built from the actual shot with `IsForwardHit` set explicitly.
- **1px vertical seams in the segmented controls.** The 9-slice rounding left sub-pixel gaps on non-integer widths (`340 / 3 = 113.333`). Middle cells are now solid rectangles; only the outer edges keep rounding.
- **Double-click single-select maths** and two-line card descriptions.

### Added since 0.1.16

- Player tab split into five sub-tabs: **Medical (6) / Food (4) / Ammo (4) / Grenades (4) / Valuables (4)** — one screen per tab, no scrolling.
- Ammo grouped by weapon family (5.45 / 5.56 / 7.62 / 9x19), 1 stack = 120 rounds. Grenades: F-1, M67, VOG-25, RDG-2B.
- **Bullet effect** card: Normal / Shockwave / Lifesteal, applies only to rounds you fire.

### Notes

- SPT **4.1.6** only. Client and server must match.
- Requires **BigBrain 1.5.0+** for guards.
- Press **F7** in raid (the full SENTINEL build uses F8).
- Fully offline / single-player PvE. Source: https://github.com/65tiankehan/SENTINEL-Min (MIT)
```

---

## 四、包从哪来（不要现编）

Forge 要的不是 exe，是**根目录即游戏目录结构**的 zip。本工程的安装器内嵌了一份 payload（`installer/src-tauri/payload/payload.zip`），结构与要求一致：

```
BepInEx/plugins/SENTINEL.Min/SENTINEL.Min.dll
BepInEx/plugins/SENTINEL.Min/SENTINEL.Min.pdb
SPT_Runtime/user/mods/SENTINEL.Min.Server/SENTINEL.Min.Server.dll
SPT_Runtime/user/mods/SENTINEL.Min.Server/package.json
```

**关键决策：Forge 包直接取「已发布安装器里那一份」，不重新编译。**
本项目构建非确定性（同一源码连编两次，dll 同尺寸但字节不同：`241,664` / `29,184` 不变，哈希变），若重新编一次再发给 Forge，就会出现「安装器装的和 Forge 下的字节不一致」，两边报错永远对不上。

取包方法（免解压安装器主程序，直接从内嵌资源抠）：

```powershell
# 1) 找 payload.zip 在 Setup.exe 里的偏移（ZIP 结束记录 + 中央目录）
#    实践上最省事的是用 7-Zip 直接打开 Setup.exe 取 payload\payload.zip：
& 'C:\Program Files\7-Zip\7z.exe' e .\installer\dist\SENTINEL-MIN-Setup.exe payload\payload.zip -o.\installer\dist\_tmp -y

# 2) 改名成 Forge 用的名字，直接就是可上传的包
Move-Item .\installer\dist\_tmp\payload.zip .\installer\dist\SENTINEL-MIN-0.1.25.zip -Force
Remove-Item .\installer\dist\_tmp -Recurse -Force

# 3) 记账：大小 + 哈希 + 内容清单
$f = Get-Item .\installer\dist\SENTINEL-MIN-0.1.25.zip
$f.Length
(Get-FileHash $f.FullName -Algorithm SHA256).Hash
& 'C:\Program Files\7-Zip\7z.exe' l $f.FullName
```

本次结果（0.1.25）：

| 项 | 值 |
|---|---|
| 大小 | **166,346 B** |
| sha256 | `8f0b2491465d13955f176bf05a2b168267eded6681fdaebf28e19f26bff60793` |
| 内含 | `SENTINEL.Min.dll` 241,664 · `SENTINEL.Min.pdb` 78,988 · `SENTINEL.Min.Server.dll` 29,184 · `package.json` 187 |

> 注意：若下一个版本改了 `BuildInfo.cs`，先跑一次安装器打包（`installer/scripts/build-package.ps1` 或 `build-package-local.ps1`）再抠，别拿旧 exe 里的 payload 发新版。

---

## 五、VirusTotal（每次发版必做）

1. 打开 <https://www.virustotal.com>，用账号登入；
2. 上传 `SENTINEL-MIN-0.1.25.zip`（**别传 exe**，Forge 校验的是 zip）；
3. 拿到形如 `https://www.virustotal.com/gui/file/8f0b2491…60793/detection` 的链接；
4. 回到 Forge 版本页 → VirusTotal Links → **Add Link** → 粘贴，Label 填 `VirusTotal`。

上传前核一次本地哈希，确保传的就是这一份：

```powershell
(Get-FileHash .\installer\dist\SENTINEL-MIN-0.1.25.zip -Algorithm SHA256).Hash
# 8F0B2491465D13955F176BF05A2B168267EDED6681FDAEBF28E19F26BFF60793
```

> Forge 说明：至少一个 VT 链接必填。若报告里出现 1–2 家误报（BepInEx 插件常见），在版本说明末尾补一句 `False positives: BepInEx plugin, see source`，不要为了洗白去重新打包改哈希。

---

## 六、发布后自检（三条命令）

```powershell
# 1) 直连可达 + 尺寸对
curl.exe -sIL --max-time 30 https://github.com/65tiankehan/SENTINEL-Min-Dist/releases/download/min-0.1.25/SENTINEL-MIN-0.1.25.zip |
  Select-String 'HTTP/|content-length'

# 2) 国内镜像可达
curl.exe -sIL --max-time 30 https://gh-proxy.com/https://github.com/65tiankehan/SENTINEL-Min-Dist/releases/download/min-0.1.25/SENTINEL-MIN-0.1.25.zip |
  Select-String 'HTTP/|content-length'

# 3) Forge 侧读回来的版本页（公开 API，无需登录）
curl.exe -s "https://forge.sp-tarkov.com/api/v0/mods?filter[name]=SENTINEL"
```

期望：两次都 `200` 且 `content-length: 166346`；API 返回里 `version` 为 `0.1.25`、`spt_version` 为 `~4.1.6`。

---

## 七、已知待办（下一个版本自然带上）

- **服务端元数据许可字符串**：`Server/ModMetadata.cs` 里 `License` 原为 `"Proprietary"`，已改 `"MIT"`，但**没有**替换已发布安装器里那份（换了就和用户手上 exe 字节不同）。0.1.26 打包时会自然带 MIT。
- **Fika**：未测。若以后要标 Compatible，需要真开一局 Fika 联机验证保镖与物资发放不串号。
- **VirusTotal 链接**：本次待用户上传后回填。
