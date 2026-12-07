
## M1.5 面板音效（2026-11-14）

### 为什么第一版一声音都没有

第一版把 6 个 `AudioClip` 直接建好挂在常驻 `AudioSource` 上，问题有三层：

1. **AudioClip 活不过场景**：`AudioClip.Create` 出来的 clip 属于 Unity 资源系统，进出图 / `Resources.UnloadUnusedAssets` 之后 `samples` 归 0，常驻音源手里拿的是空壳。
2. **常驻音源的 GameObject 是 `HideFlags.HideAndDontSave`**：不进场景层级，某些状态下不参与音频更新。
3. **没关 `ignoreListenerVolume` / `ignoreListenerPause`**：战局里 AudioListener 的音量或暂停会把这个音整个吞掉。

### 现在的链路（照抄完整版跑了几十局的那套）

- 只缓存 **PCM（`float[]`）**，不缓存 clip。
- 每次播放：`AudioClip.Create` → `SetData` → **临时 GameObject**（位置贴 `Camera.main`）→ `AddComponent<AudioSource>` → 设
  `playOnAwake=false / loop=false / spatialBlend=0 / dopplerLevel=0 / bypassEffects / bypassListenerEffects / bypassReverbZones / ignoreListenerPause / ignoreListenerVolume / priority=0` → `PlayOneShot(clip, 1f)` → `Destroy(host, clip.length+0.4f)`、`Destroy(clip, clip.length+0.6f)`。
- 首次播放会在 BepInEx 日志打一行诊断：

```
[MinAudio] 首次播放 clip=min-Primary samples=3748 listeners=1 listenerVolume=1.00 outSampleRate=48000 isPlaying=True
```

### 音色表

| 音 | 频率 | 时长 | 用途 |
| --- | --- | --- | --- |
| Tap | 2450 Hz | 42 ms | 分段、药量、普通点击 |
| Toggle | 1780 Hz | 50 ms | 开关 |
| Tab | 1240 Hz | 62 ms | 页签切换 |
| Primary | 980 Hz | 85 ms | 生成 / 发放 / 立即应用 |
| Close | 720 Hz | 90 ms | 收起面板 |
| Error | 260 Hz | 130 ms | 操作失败提示 |

合成公式：主音正弦 + 0.32 倍二次谐波，软起音后指数衰减（无滑音、无噪声）。

## M2b 生成链路收口（2026-11-14）

- 「集结」：遍历已编入的保镖 → 把 `Leader` 重新指到玩家 → `Memory.GoalEnemy = null` → `StopMove()` → 下一拍模型按队形点重新带回。
- 「解散」：`BodyguardAiRegistry.Release(owner)` 解除编入，保镖留在场上交回原生 AI（不做销毁，避免动 EFT 的 BotOwner 生命周期）。
- 队伍行 meta 改成真实读数：`FollowerCount() / TeamSize 已就位`。
- `BodyguardAiRegistry` 新增 `Order` 顺序表 + `Snapshot()` / `Release()`（`ConditionalWeakTable` 本身不能枚举）。

### 修正：编队人数的档位映射（2026-11-14）

现象：选 3 人报「生成 0 名保镖」，选 2 人报 1，选 1 人报 2。

原因：`MinSettings.TeamSize` 存的是**档位索引**（0=3 人 / 1=2 人 / 2=1 人），而面板文案直接把它当人数用；`Pill` 又把索引和显示位置一一对应，所以整条链错位一格。

修法：`TeamSize` 改成真实人数 1..3，`Pill` 增加 `firstValue` 与 `reversed` 两个参数（`reversed` 表示显示顺序是 3→2→1，索引 0 对应最大值）；医疗数量同样改为 1..3 的真实值。旧配置里 `TeamSize=0` 会在 `Normalize` 里回落成 3。

## M3a 维修强化接上真实写入（2026-11-14）

- 新增 `Core\RepairEnhanceService.cs`：把原版 `BuffComponent` 直接写到身上已装备的武器 / 护甲 / 插板。
  - 只写真实生效的三项：`WeaponSpread`（散布）、`MalfunctionProtections`（卡壳）、`DamageReduction`（减伤）。
  - 写入顺序 `Value → ThresholdDurability → Rarity → BuffType`（`BuffType` 的 setter 触发 `UpdateModifiers`）。
  - 值没变直接 return，避免每 2 秒重建一次 ItemAttribute 导致物品 UI 闪。
  - `Enabled` 打开时每 2 秒自动补写一次，换枪换甲也吃得到；「清除强化」调 `DisableComponent()`。
- 面板维修页：`立即应用` / `清除强化` 接真实逻辑，meta 显示 `已应用 N 件`。
- `Plugin.Update` 里每帧 `RepairEnhanceService.Tick(MinSettings.Current)`（内部 2 秒节流）。
- csproj 补引用 `ItemComponent.Types`（`BuffComponent` / `RepairableComponent` 在 `ItemComponent.Types.dll` 里）。
- `MinSettings` 增加 `Current` 静态引用（服务类要读档位）。

## M3b 玩家页发医疗 + 面板透明度（2026-11-14）

### 医疗发放

`Core\MedGrantService.cs`：六样固定医疗，按 `MedCounts` 的 ×1/×2/×3 发到背包。

- **模板不写死**：启动时在 `ItemFactory.ItemTemplates` 里按名字找（`ifak / grizzly / propital / adrenaline / splint / mule`，命中多个取名字最短的），找不到再回落到硬编码 tpl。日志会打 `[Min] med-resolve ifak=…(name)`，能直接看出解析对不对。
- **先拉 bundle 再加物品**：`ObjectsFactory.LoadBundlesAndCreatePools(Raid, Local, keys, Immediate, null, DefaultCancellationToken)`，否则背包里是「无模型」物品（图标白块）。`GameWorld.ObjectsFactory` 是 protected 字段，走反射。
- **落位**：遍历 `Inventory.Equipment.GetAllItems()` 里的 `CompoundItem.Grids`，`grid.FindLocationForItem(item)` 找空位，再 `((ItemController)controller).AddAndRaiseEvents(item, grid)`。
- 同一模板重复取到同一个实例时用反射调 `ItemFactory.CreateItem(MongoID.Generate(), templateId, null)` 造独立副本。
- 面板：`发放到背包` 回「已受理，正在加载资源：N 种医疗」，完成时日志打 `[Min] med-grant granted=6/6`。

### 透明度

| 元素 | 原 alpha | 现 alpha | 说明 |
| --- | --- | --- | --- |
| 面板底 `PanelBg` | 236 (92.5%) | **249 (97.6%)** | 几乎不透明 |
| 卡片底 `CardBg` | 184 (72.2%) | **214 (83.9%)** | 行与行之间仍能看出层次 |
| 全屏遮罩 | 0.34 | 0.34 | 未动，压暗背景但保留游戏画面 |

### 医疗数量加 ×0 档（2026-11-14）

原来只有 ×1/×2/×3，点「发放到背包」等于六样全发。改成 ×0/×1/×2/×3：×0 的项直接跳过，不会造也不会占格。

- `CountLabels = { "×0", "×1", "×2", "×3" }`，`MedCounts` 语义改为 0..3（`Normalize` 夹取 0..3）
- 四档时分段宽度自适应收窄到 30px/段，行内文字宽度随之让位（`textW = width - pillsW - 90`），否则会压到分段控件
- `MedGrantService` 本来就跳过 `count <= 0`，无需改动

### 动作反馈可见性（2026-11-14）

玩家页与维修页的按钮点了以后「没反应」，真因是反馈文案只挂在保镖页的「队伍」meta 上：

- 新增 `PageMeta(string fallback)`：3.5 秒内优先显示刚才那次动作的结果，过期回落静态说明
- 玩家页 meta → `PageMeta("勾选数量后点上方「发放」")`
- 维修页 meta → `PageMeta(...)`
- 「还没进图」改成「还没进战局：医疗发放只在局内可用」，一眼看出为什么没发

### 发医疗「点了没反应」的真因（2026-11-14）

日志证据：`med-resolve` 六样全部解析成功，但**没有任何 `med-grant` 行** → 协程卡在中间。

卡点：`LoadBundlesAndCreatePools(...)` 返回的 Task 在局内偶发永不完成（资源已在池中时不会回调），`while (!loadTask.IsCompleted) yield return null;` 就是死等。

修法：给等待加 8 秒上限，超时也照样把物品塞进背包，并打 `[Min] med-load-start keys=N` / `[Min] med-load-timeout keys=N` 便于下次判断。

### 「BotSpawner 未就绪」的真因（2026-11-14）

MIN 的 `FindBotsController()` 只有一条路：`UnityEngine.Object.FindObjectsOfType(typeof(EFT.BotsController))`。
但 4.1.6 的 `EFT.BotsController` **不是 UnityEngine.Object**，这条永远返回 0 个 → 直接落到「BotSpawner 未就绪」。

照完整版（F8 能生成）的四级兜底重写：

| 策略 | 路径 | 日志标记 |
| --- | --- | --- |
| 1 | 若 BotsController 是 Unity 对象才 FindObjectsOfType | — |
| 2 | 任意 `BotOwner.BotsController` 属性 | `via=botowner` |
| 3 | GameWorld 实现 `IBotGame` → interface map 调返回 BotsController 的方法 | `via=ibotgame method=…` |
| 4 | GameWorld 的属性 / 字段里按类型精确匹配 | `via=gameworld-prop/field` |

`ResolveBotSpawner` 同样补齐：属性 → `GetSpawner()` 方法 → 按 `EFT.BotSpawner` 类型扫字段 → GameWorld 兜底，日志 `botspawner-resolve via=…`。

### 发医疗改同步（2026-11-14 第二轮）

日志里 `med-resolve` 之后**一条 `med-grant` 都没有**，说明协程根本没跑到「入包」那一步——`StartCoroutine` + 等 bundle 这条路不可靠。

改成完全同步：

1. `GrantNow(...)`：`BuildBatch` 造 → 逐件 `AddToInventory` → 立刻打 `[Min] med-grant granted=N`
2. `PreloadResources(...)`：只把资源加载 fire-and-forget 出去（`JobYieldPriority.Low`），不 await；日志 `med-load-start keys=N`
3. 入口补 `[Min] med-grant-attempt kinds=N counts=2/…`，一眼看出点的时候到底勾了几样
4. 失败文案改成「背包空间不足，没能放入」，不再有「已受理」这种中间态

副作用：物品图标可能晚一两秒出现（bundle 还没加载完），但物品已在背包里，可以正常使用。

### 医疗四样模板 id 是错的（2026-11-14 第三轮）

日志抓到了真异常：

```
[Min] med-grant-attempt kinds=2 counts=1/2
[Min] med-exception System.Exception: Cannot find template with id "5e84824ed6c9c6007c0d1e1f" for item "6af847f3…"
```

`5e84824ed6c9c6007c0d1e1f` 是我硬编码的 Propital 兜底 id，**这个版本里根本不存在**。造物品时抛异常 → 整次发放被外层 catch 吞成「发放失败」，看起来就是「点了没反应」；而有几次恰好只勾了别的药就成功，于是表现为「点一下 ×1 才管用」。

用 `SPT_Data/database/templates/items.json` 逐个核对真 id：

| 物品 | 内部名 | 正确 tpl |
| --- | --- | --- |
| IFAK | item_meds_medkit_ifak | `590c678286f77426c9660122` ✓（原本就对） |
| Grizzly | AMK_Grizzly | `590c657e86f77412b013051d` ✓ |
| Propital | Propital | `5c0e530286f7747fa1419862` ← 原 `5e8482…` 错 |
| 肾上腺素 | Adrenaline | `5c10c8fd86f7743d7d706df3` ← 原 `5e2aed…` 错 |
| 夹板 | item_meds_alusplint | `5af0454c86f7746bf20992e8` ✓ |
| MULE | 3-(b-TG) | `5ed515c8d380ab312177c0fa` ← 原 `5ed515f6…` 错 |

同时加了三层防护：

1. `AliasKeys` 多关键字匹配（`Name` + `ShortName` 一起搜），MULE 补 `m.u.l.e` / `b-tg`
2. `TemplateExists()` 校验兜底 id 真在 `ItemFactory.ItemTemplates` 里，不在就记 `med-resolve …=MISSING` 并跳过，而不是造物品时炸
3. `GrantNow` 逐样 try/catch：单样失败只跳过它，其余照发

### 维修强化的作用范围（2026-11-14）

结论：从第一版起就只写**本机玩家自己**的装备，NPC / 保镖从未被碰过。遍历源是
`MinGameState.LocalPlayer.InventoryController.Inventory.Equipment.GetAllItems()`，
不含任何 BotOwner / 其它 Player。

这轮把它写成硬约束，防止以后误改：

```csharp
if (MinGameState.GameWorld == null) return 0;                 // 不在局内不写
Player player = MinGameState.LocalPlayer;
if (player == null || player.IsAI || player.AIData != null) return 0;   // AI 一律拒绝
var equipment = player.InventoryController?.Inventory?.Equipment;
```

- `Player.IsAI` 的实现在反编译里是 `AIData != null && AIData.IsAI`，所以「保镖（Player 子类）」「Scav/PMC AI」都会被这一道挡住
- `Clear()` 同样加了这三道
- 新增一行范围自证日志：`[Min] enhance-scope profile=… isAi=False (只写本机玩家装备)`，换 profile 时才打一次

### 维修页新增两个耐久功能（2026-11-14）

- `MinSettings` 新增 `RepairWeapon` / `RepairArmor`（默认 true，已进 `Snapshot()`）
- `RepairEnhanceService.Apply` 在同一个装备遍历里、附魔之前先处理耐久：
  `RepairableComponent repairable = item.GetItemComponent<RepairableComponent>();`
  `if (repairable.Durability < repairable.MaxDurability - 0.01f) repairable.Durability = repairable.MaxDurability;`
  —— 直接写公开字段 `Durability` / `MaxDurability`，绕过原版修理算法（因此没有 `RepairDegradation` 损耗，也不需要修理工具）
- `Tick` 的闸门从「只看 `Enhance`」改为「`Enhance || RepairWeapon || RepairArmor`」，所以只修耐久、不开附魔也能用
- 维修页从 6 行变 8 行：新增 `武器 · 补满耐久`（Cyan/修）、`护甲 · 补满耐久`（Green/甲）
- `RepairEnhanceService.Repaired` 暴露上一拍的补满件数；`SummaryText` 改成「已强化 N 件 · 已修 M 件」

### 面板限高 + 内容区无滚动条滚动（2026-11-14）

内容高度超过屏幕时，面板不再跟着内容无限变高（那样会溢出到屏幕外、页脚被顶掉），改为：

- 面板高度 = `Mathf.Min(desired, virtualH - 96f)`
- 头部（标题 + 页签）、底部（SPT / F7 收起）固定不动，中间内容区变成滚动视口
- `GUI.BeginScrollView(view, scroll, content, false, false)` 两个 `false` 直接关掉横向/纵向滚动条
- 同时把 `GUI.skin.scrollView` 临时换成 `GUIStyle.none`，避免 ScrollView 自己那层皮肤底图透出来
- 切页签时滚动位置归零（`_scrollTab` 比对）

### 溢出真因：RowCount 与 Card 行数不同步（2026-11-14）

上一版把维修页从 6 行加到 8 行，但 `RowCount(2)` 还写着 6（早先那次字符串替换因换行符不匹配静默失败了），于是：

- `ContentHeight` 按 6 行算 → 面板高度少 116 px
- `Card(panel, y, 8, …)` 仍画 8 行 → 第 7、8 行盖到页脚下面、并溢出面板底边
- 因为 `bodyContent == bodyView`（都按 6 行算），滚动分支压根没触发，看起来"限高没生效"

修法：三页的 `Card(...)` 行数统一改成 `RowCount(0/1/2)`，高度与绘制从此同一个来源；`RowCount(2)` 改回 8。

### 面板位置对齐 F9（2026-11-14）

完整版菜单在 `Main.MenuImGui.cs:281-282` 定位：

```csharp
_menuWidth = 300f;
_menuX = Screen.width - _menuWidth - 30f;
_menuY = 30f;
```

MIN 面板改用同一套锚点：右上角、右/上各留 30px，不再居中。
高度上限随之改为 `virtualH - 60f`（上面 30 + 下面 30），超出则在内容区滚动且不显示滚动条。

### 顶栏改居中三段式（2026-11-16，0.1.4）

旧头部是「徽标+名字靠左、副标题吊在名字下、版本号贴最右」，重心偏左且版本号孤零零。

新头部（`UI\MinPanel.cs` 的 `DrawHeader`，高度 64 → 94）：

```
           ┌──┐
           │ S │  SENTINEL MIN        ← 徽标 32 + 名称 16 粗体，整组居中
           └──┘
      SPT 4.1.6 · 本地 PvE  ·  v0.1.4   ← 副标题 + 小圆点 + 版本胶囊，整行居中
      ─────────────────────────────   ← 0.5px 发丝线（两端各留 20）
```

- `UI\MinDraw.cs` 新增 `Measure(string, int, FontStyle)`：复用共享 `_style` 的 `CalcSize`，居中需要真实文字宽度
- 品牌行：`nameW = Measure(ProductName, 16, Bold).x`，`brandW = 32 + 9 + nameW`，`brandX = cx - brandW/2`
- 信息行：`subW + 8 + 3 + 8 + verW` 居中，版本胶囊 `Round(pill, FillTertiary, 7.5)`、内字 `LabelSecondary`
- 设计稿：`docs\design\panel-dark-board-v5.html` / `.png`

踩坑：按行号切片替换方法体会连签名一起切掉（`CS1031/CS1001`），补签名时又把局部变量插到方法外（`CS0103 panel`）。
正解＝花括号深度扫描定位起止、整块替换。

闸门：`dotnet build -c Release` 0 警告 / 0 错误；`SENTINEL.Min.dll` 176,640 B；
安装器 `dist\SENTINEL-MIN-Setup.exe` 3,071,488 B（`tauri.conf.json` 0.1.4、payload.zip 128,776 B）。
### 面板改右上角常驻，与免费版同坐标（2026-11-16，0.1.5）

用户要求：「F7 这个菜单在右上角，坐标，和免费一样」。

- `UI\MinTheme.cs` 新增 `public const float PanelMargin = 24f;`（对齐免费 `UiTheme.PanelMargin`）
- `UI\MinPanel.cs`：面板 rect 从「屏幕正中」改成 `(virtualW - PanelWidth - PanelMargin, PanelMargin)`；
  高度上限 `virtualH - 96` → `virtualH - MinTheme.PanelMargin * 2f`
- 去掉原来的全屏压暗 `Color(0,0,0,0.34f)`（免费版没有这层，只留面板自身三层投影 + 描边）

MIN 面板宽度仍 392（免费 420），右边缘同留 24 → 两块面板右边缘对齐。

版本 `0.1.4 → 0.1.5`；`dotnet build` 0 警告 / 0 错误；`SENTINEL.Min.dll` 176,640 B；
安装器 `dist\SENTINEL-MIN-Setup.exe` 3,071,488 B（`tauri.conf.json` 与 `ui/index.html` 同步 0.1.5，payload.zip 128,794 B）。

坑：先起了 `cargo build` 后台任务、中途才改 `tauri.conf.json`，第一次产物 Windows 版本资源仍是 0.1.4；
**改版本必须在 cargo 之前完成**，否则 exe 版本资源与内嵌 ui 会对不上。
### 顶栏细线伪影与页脚重叠修复（2026-11-16，0.1.6）

放大截图暴露两个问题：

1. 版本号前的 3px 圆点渲染成「双引号」，`v0.1.5` 胶囊上有十字细线
   → 两者都是 `MinDraw.Round` 的九宫格圆角贴图在极小尺寸下采样到透明边距，接缝透出；
   **改成纯文本绘制**：`"·"` 分隔 + 版本号用 `LabelSecondary`（更亮）与副标题 `LabelTertiary` 拉层级，不再要底衬。
2. 页脚 `SPT 4.1.6` / `F7 收起` 压在最后一张卡片上
   → `DrawHeader` 已从 64 涨到 94，但 `ContentHeight()` 里 `float header = 64f` 没跟着改，`desired` 少算 30px；
   **改成共用常量** `private const float HeaderHeight = 94f;`，`ContentHeight` 与 `DrawHeader` 都引用它。

版本 `0.1.5 → 0.1.6`；`dotnet build` 0 警告 / 0 错误；安装器 `dist\SENTINEL-MIN-Setup.exe`
3,071,488 B（`tauri.conf.json` / `ui/index.html` 同步 0.1.6，payload.zip 128,769 B）。
### 玩家页新增「贵重物品」（2026-11-16，0.1.7）

医疗那组下面再加一组硬通货，各 0~3 件：

| 面板名 | 兜底 tpl |
| --- | --- |
| 实体比特币 | `59faff1d86f7746c51718c9c` |
| 显卡 | `57347ca924597744596b4e71` |
| 劳力士（金表） | `59faf7ca86f7740dbe19f6c2` |
| LEDX 皮肤透照仪 | `5c0530ee86f774697952d952` |

第四样选 LEDX：单格价值最高，兼藏身处医疗站升级材料，跟纯换钱的三样不重叠。

工程上把发放链路抽成 `Core\ItemGrantEngine.cs`（造件 / 落格 / bundle fire-and-forget 预载），
`MedGrantService`（459 → 106 行）与新的 `ValuableGrantService`（91 行）都只声明「发哪几样」，
`tag` 决定日志前缀（`med-*` / `val-*`）。面板顶部「发放到背包」两组一起发，
提示写成「已发放 N 件（医疗 A · 贵重 B）」；「全选」两组都拉到 ×3；
`ContentHeight(1)` 单独按两组卡片算，避免页脚再被压住。
### 贵重物品发不出来：`_resolving` 没复位（2026-11-16，0.1.8）

点「发放到背包」时先跑医疗、再跑贵重，而 `ItemGrantEngine.ResolveTemplates` 的重入护栏
`_resolving` 只置 true、没有 finally 复位 → 贵重那一步整段被跳过，
日志里只有 `med-resolve` 和成串的 `val-missing`，一件也发不出来。

- `try/catch` 补 `finally { _resolving = false; }`；
- 一件没勾时落 `[Min] <tag>-skip reason=no-selection 勾选合计=N`；
- 两组合计为 0 时面板给红字「先在右边把数量选成 ×1 ~ ×3（现在全是 ×0）」——
  `×0` 就是最左那档 0 件，之前一路点最左边会攒出「十行全 0」。
### 安装器 0.1.8 与发布库（2026-11-16）

- 重打顺序：三处版本（`tauri.conf.json`、`ui\index.html`）→ `build-payload.ps1 -SptClientDir "E:\EFT"` → `cargo build --release --offline` → 拷 `target\release\sentinel-min-installer.exe` 成 `dist\SENTINEL-MIN-Setup.exe`。**版本要改在 cargo 之前**，否则内嵌 UI 与 Windows 版本资源会半新半旧。
- `dist\SENTINEL-MIN-Setup.exe` **3,073,536 B**，sha256 `3E12FC5CA3C249C47D29030371EC1E9DBE8057C3B827FBC920BEC830CB13CD0B`；UTF-16 与 ASCII 都含 `0.1.8`、无 `0.1.7`。
- `payload.zip` 131,032 B / 4 条目，其中 `SENTINEL.Min.dll` **180,224 B**（UTF-16 含 `0.1.8`）——即已含 `_resolving` 修复。
- 发布库 `D:\sptEdior\SENTINEL-Min-Dist`：新资产 `sm-3e12fc5c.exe`，README 版本表/资产表/下载地址同步（0.1.8 = 当前，0.1.7 标注已被取代），并修正 0.1.0 资产大小声明（3,064,832 → **3,065,856 B**）。
- 提交：`SENTINEL-Min` `fe336c6`、`SENTINEL-Min-Dist` `5f1b34e` / `f69ba59`。
- 待做：`git push` 发布库 + 在 GitHub 建 `min-0.1.8` release 上传该 exe（本地提交不代表已发布）。
### BigBrain 目录兼容性（2026-11-16）

用户侧可能把 BigBrain 平铺成 `BepInEx\plugins\DrakiaXYZ-BigBrain.dll`，也可能放进
`plugins\DrakiaXYZ-BigBrain\` 子目录 —— **两种都能认**，因为 `Core\BodyguardAiBridge.cs:14`
只按程序集名扫 `AppDomain.CurrentDomain.GetAssemblies()`，不看路径。

两点注意：

- 探测**不校验版本**，1.4.x 也会判成可用，随后在 `BodyguardAiBootstrap` 失败，日志表现为
  `behavior-ai=false`（与 `bigbrain_missing` 不是一回事，排查时别混）；
- MIN 安装器只往子目录放（`append-payload.ps1` 里 `plugins\DrakiaXYZ-BigBrain`），
  已有平铺件时会两份并存，BepInEx 跳过重复 GUID，功能正常但日志有 warning。
## 0.1.9（2026-11-16）

玩家实战反馈三条：BigBrain 提示误报、按钮"点不动"、保镖生成静默失败。

- **生成链路补 0.16 路径**：`BodyguardSpawnService` 新增策略 2b —— 扫 `IBotGame` 实现者（4.1.6 是 `EFT.LocalGame`，`GameWorld` 不实现该接口）经接口映射取 `BotsController`；日志 `botscontroller-resolve via=ibotgame <Type>`。
- **auto-spawn 重试**：失败后每 3 秒重试、最多 8 次；`_autoSpawnTries` 进图清零。
- **失败提示 3.5 秒 → 8 秒**：`MinPanel` 两处 `_statusBad ? 8f : 3.5f`。
- **安装器 BigBrain 检测放宽**：`has_bigbrain_anywhere()` 从 `BepInEx/plugins` 递归三层按文件名找 `DrakiaXYZ-BigBrain.dll`，不再写死 `DrakiaXYZ-BigBrain/` 子目录。
- 产物：dll 180,736 B；`installer\dist\SENTINEL-MIN-Setup.exe` 3,075,072 B，sha256 `A6EA78EC6CBC8ACB1E29C2FDCB7628ABF17B4C8F981080FEA4BC473AFC122208`。
## 0.1.10 / 0.1.12（2026-11-16）保镖生成卡在 bot_not_active

- 现象：`spawn-request` 发出去了，但等满 300 帧后 `spawn-result ok=False … bodyguard_follower_not_ready:bot_not_active`。
- 真因：`BotOwner.UpdateManual()` 要求 `BotState == PreActive && WeaponManager.IsReady` 才进入初始化（`method_10()` 里置 `Active`）；而 `IsReady` 由 `WeaponManager.PreActivate()` → `Selector.TakeMainWeapon()` → `OnWeaponTaken` 链置上。我们接管了 `botSpawner.ActivateBotCallback` 的 continuation，spawner 内部那条没走完，`PreActivate()` 没人调。
- 0.1.10：新增 `EnsureWeaponPreActivated()`（`PreActive && !IsReady` 时调 `WeaponManager.PreActivate()`；`NonActive` 时 `PostActivate()`）；失败日志扩到 9 项。用户本机 `waitFrames=20/18/2`、`spawn-result ok=True`、3 名保镖全部就位。
- 0.1.12：兜底改为最小动作 `WeaponManager.Selector.TakeMainWeapon()`（消除 `MainWeaponAuto` 重复键异常），`maxFrameWaits` 300 → 600，等待中每 60 次打 `follower-wait`；忙碌文案改「正在加载装备资源 N%，完成前请稍候」，新增 `IsBusy / LoadProgress / LoadStage`。
- 安装器与发布：payload 132,503 B；`SENTINEL-MIN-Setup.exe` 3,076,096 B / sha256 `ef3bcd9e…bb7b`；release `min-0.1.12`（id `447154484`）资产 `sm-ef3bcd9e.exe`。
### 0.1.13（2026-11-16 夜）

- `BotSpawnEngine`：`botSpawner.ActivateBotCallback(...)` 外包 `try/catch`，即便别人家 mod（实测 MoreBotsAPI 在 `HuntManager.OnBotCreated` 抛 NRE 14 次）在回调里炸了，也继续走 `MarkWorldRegistrationComplete()` 与 `EnsureWeaponPreActivated()`；日志补 `activateThrew=`。

### 0.1.14（2026-11-16 夜）

- 新增 `Core\CompatLedger.cs`：启动扫 `Chainloader.PluginInfos` 收录其它插件（GUID/名称/版本），并用 `Harmony.GetPatchInfo` 扫 6 个热点类型（`BotSpawner`/`BotOwner`/`BotWeaponManager`/`BotsController`/`GameWorld`/`BotCreator`）的 `ActivateBotCallback`/`UpdateManual`/`PreActivate`/`OnActivate`/`Start`/`OnGameStarted`，owner 不含 `sentinel` 即记为外部补丁。
- 干扰事件（`raid` / `spawn` / `ui`）去重后写事件日志，首条即落一份报告；`compat-latest.txt` 写 `%LOCALAPPDATA%\SkyShieldTrainer\logs\`，含插件清单、热点补丁、干扰事件、怎么读这份文件。

### 0.1.15（2026-11-16 夜）

- 修「面板点不动」：`MinDraw.Mouse` 增加 `ViewOrigin` / `ViewScroll`，滚动区命中坐标不再偏移；开关支持整行点击（`TapRow`）；点空时落 `[MIN] ui-click-miss`。
- 修日志口径：`RepairEnhanceService` 的 `Apply` 拆成 `ApplyInternal(settings, manual)`，自动 tick 不再被记成「第 N 次按下」。
- 性能：`MinPanel.Draw()` 只画 `Repaint` 一趟；新增 `Core\MinProfiler.cs`，每 300 样本写 `[perf] update/gui` 行。
- 安装器 `0.1.15`：`dist\SENTINEL-MIN-Setup.exe` 3,082,240 B / sha256 `b3af5665…f918`；release `min-0.1.15`（id `447239347`）资产 `sm-b3af5665.exe`。
### 0.1.16（2026-11-19）四页签 + 四语

- **新增设置页**：页签 3 个 → 4 个（保镖 / 玩家 / 维修 / 设置）。设置页承载「语言 / 面板音效 / 诊断日志」+「恢复默认 / 关闭」；
  `面板音效` 从保镖页挪过来（保镖页回到 4 行纯功能项）。`Tab` 持久化范围随之放宽到 0..3，`MinSettings.Normalize()` 同步夹取。
- **语言从 1 种到 4 种**：新增 `UI\MinText.cs`，`Lang` 取 0 中文 / 1 English / 2 日本語 / 3 Русский，随 `SENTINEL-Min.json` 的 `Lang` 落盘、切完立刻重绘。
  文案不从 key 表取，而是调用点写 `L(中, EN, 日, RU)` 四参：漏翻一眼能看见，也不会出现「key 拼错静默空串」；日/俄缺省回落英文。
  语言行显示各语言母语名（中文 / English / 日本語 / Русский），切错语言也找得回来。
- **语言行改布局**：两语时是「标题 + 行尾 pill」，四语塞进行尾只剩 20px 标题区，改成「标题一栏在上、四段分段铺满下一行」，
  设置页卡片因此比常规卡片高 14px（`ExtraRowsHeight()` 与 `ContentHeight()` 两处同步）。
- **按行宽上限压文案**：`MinDraw.Text` 是单行裁剪（`wordWrap=false`），而可用宽度只有三档 —— 开关行副标题 206px（≈40 西文/20 汉字）、
  分段行副标题 126~132px（≈25 西文/12 汉字）、保镖页主按钮副标题 208px。四语文案逐条按上限压过一遍，
  顺手把 v0.1.15 就存在的英文溢出（`Surgery for you or squad, blacked limbs`、`Stamina, pain relief, anti-fatigue` 等）一起收短了。
- **俄语页签取短词**：`Отряд / Предметы / Ремонт / Настройки`；`Телохранители` 在 86px 段宽会被裁。俄语主按钮标题只留 `Вызвать N`（整句会折行）。
- **诊断日志默认关闭**：`LogClickMiss` 加 `Diagnostics` 门控，只有设置页打开才写 `min.log`，普通玩家日志不再加噪。
- **设计稿**：`docs\design\panel-dark-board-v7.html` + `panel-dark-board-v7.png`（日语保镖页 / 俄语保镖页 / 日语设置页 / 俄语设置页）。
- 产物：`bin\Release\SENTINEL.Min.dll` 208,896 B / `SENTINEL.Min.pdb` 69,000 B / `SENTINEL.Min.Server.dll` 29,184 B（客户端与服务端均 0 警告 0 错误）。
- 部署（2026-11-19 14:57，`E:\EFT`）：插件装到 `BepInEx\plugins\SENTINEL.Min\`（dll sha8 `BC354DE0`、pdb sha8 `EA21FCEA`），
  服务端装到 `SPT_Runtime\user\mods\SENTINEL.Min.Server\`（dll sha8 `4C6C3F35`，`package.json` 版本 0.1.16），三份产物部署后与仓库产物逐字节一致。
- 安装器 0.1.16：`Cargo.toml` / `tauri.conf.json` 版本同步 `0.1.16`；`payload.zip` 145,513 B（内嵌 dll 与仓库产物 sha256 相同）；
  `dist\SENTINEL-MIN-Setup.exe` 3,089,408 B / sha256 `31B2E665B66C78AEBBB90D788DF2FA1D39AF3E3484AEDB355F03D77B74FBD973`（sha8 `31b2e665`）。
  exe 内 ASCII `0.1.16` 出现 1 次、`0.1.15` 出现 0 次 —— 版本字面量确实跟着换掉了。
- release 尚未上传（等真机按 F7 目检过四语面板再发）。
### 0.1.16 视觉微调：主按钮两行间隙 / 语言行分段高度（2026-11-19 15:05）

- 现象（用户真机截图）：设置页语言行「四段」扁扁的、高度不够；蓝色主按钮标题与副标题贴在一起，中间没有间隙。
- 根因①：`MinDraw.Primary` 用相对位置排版（`rect.height * 0.30f` 与 `0.58f`），`ActionHeight = 52` 时两行中心只差 14.6px，
  而标题框 18px、副标题框 14px —— 两行实际是压着的。改成绝对坐标：标题 `y + 8f`（框 20px，中心 18）、副标题 `y + 32f`（框 14px，中心 39），
  中心间距 21px，配合 `MinTheme.ActionHeight` 52 → **56**。
- 根因②：语言行分段用的是写死的 `22f` 高，比页签分段（34px）矮一大截，四段又只有 296px 宽，视觉上就成了一条扁线。改成 **28f**，
  语言行让位 `LanguageRowExtra` 14 → **18**（卡片高度与 `ContentHeight` 两处都吃这个常量）。
- 顺带修：`ContentHeight` 的动作区高度原来写死 `68f`，与绘制侧 `y += ActionHeight + 16f` 会随常量变化而错位，改成
  `MinTheme.ActionHeight + 16f`（56 + 16 = 72），否则内容比卡片高 4px、白白多出一个滚动区。
- 产物：`SENTINEL.Min.dll` 208,896 B / sha8 **BA2A75A0**，已重新部署到 `E:\EFT\BepInEx\plugins\SENTINEL.Min\`（与仓库产物一致）。
- 安装器重出：`payload.zip` 145,485 B，`dist\SENTINEL-MIN-Setup.exe` 3,089,408 B / sha256 `20F858B1…`（sha8 `20f858b1`）；
  exe 内嵌 zip 与 `payload.zip` 逐字节一致、内嵌 `SENTINEL.Min.dll` = BA2A75A0。
- 设计稿同步：`panel-dark-board-v7.html/.png`（主按钮副标题 `margin-top` 2 → 6px、语言分段 `padding` 5 → 8px、版本字面量 → 0.1.16）。
- 追加修：安装器首帧占位符 `installer\ui\index.html:90` 还写着 `v0.1.15`（JS 会用 `product_info.version` 覆盖，
  但首帧会闪一下旧号、右键看源码也是旧的），改成 0.1.16 后重出 exe：
  `dist\SENTINEL-MIN-Setup.exe` 3,089,408 B / sha256 `75F207DC21CCC9342B4A18EB529C0704BF322BA4BD2BCBDAB4EE7B271B2D6BE0`，
  内嵌 zip 与 `payload.zip`（145,485 B / sha8 `900F555F`）逐字节一致，exe 内 ASCII `0.1.16`×1 / `0.1.15`×0。
- 追加修：安装器文案 `installer\ui\index.html` 两处 —— ①引导 1 副标题补「四个页签，四种语言」；②引导 2 提示里「和 **F9** 菜单同一处」是错的（完整版菜单是 F8），改成「完整版 F8 菜单」。
  重出后 `dist\SENTINEL-MIN-Setup.exe` 3,089,408 B / sha256 `61023AC7E584EB8692EBD8EA52DBB1B30DEE10BE1DC2D20BEAF3968531758486`（release 资产名按惯例 `sm-61023ac7.exe`）。
- 同轮把对外文档全部对齐 0.1.16：`README.md`（当前版本行、设置页、F8 → **F7**、里程碑 M1–M5 全部 ✅）、
  `docs/MIN-功能范围.md`（顶部加「现状补充」说明多出来的设置页与四语，历史草案原样保留）、
  `docs/推广-短文.md`（四页签 + 新增「四、设置」节 + 下载块换 0.1.16）、
  `docs/design/installer-dark-board-v2.html/.png`（版本字面量 → v0.1.16、dll 体积 166 → 204 KB）。
### 0.1.17（待发）· 保镖 AI 的两处实测缺陷

这两处不是猜的，来自 2026-11-20 那局工厂的日志（`BepInEx\LogOutput.log` 3,610,232 B / 25,472 行）：

| 现象 | 证据 | 改法 |
| --- | --- | --- |
| 保镖被甩在 ~500 m 外一直 `sprint-follow` | `sprint-follow` 9,818 行，其中 7,770 行 `distance ≥ 400`；中位数 499.9、最大 502.0；第 7027 行从 `distance=8.3` 一跳变 `500.0`，此后全程不动 | 新增 `TryRecallIfLeftBehind()`：比队形点更靠前的兜底，离队长 **> 80 m 连续 4 秒** 就 `Mover.AllowTeleport()` + `Teleport(队长身后 2 m，先 NavMesh 采样 6 m 半径)`，并清掉路径与停滞计时 |
| 一局 9 分钟写 1.8 万行日志（占全文件 94%） | `follow-fallback` 8,640 + `sprint-follow` 9,818 = 18,458 行；原因是状态在这两者之间来回跳，`LogState` 的「状态变了就写」把 10 秒节流绕过了 | `BodyguardAiRegistration.MinimumLogInterval = 0.75f`，`LogState` 先过一道全局最小间隔再看状态是否变化 |

改完的两份文件：`Core\BodyguardAiLayers.cs`（+99 行）、`Core\BodyguardAiBridge.cs`（+13 行）。已随 0.1.16 面板部署到 `E:\EFT-Fika`（`SENTINEL.Min.dll` 209,408 B / sha8 `0E3019EA`），**尚未随版本发布**，留给 0.1.17。

验收口径（下一局真机）：`LogOutput.log` 行数应从 25,472 掉到 3,000 以内；`state=recall` 只在真掉队时出现，正常跟随时为 0。
### 0.1.17（2026-11-22）· 生成队友失效：IBotGame 的命名空间

**根因（元数据实测，不是推断）**：`E:\EFT\EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll`（15,088 个类型）里 `IBotGame` 的命名空间为空，**全名就是 `IBotGame`**；唯一实现者是 `EFT.LocalGame`（`EFT.BaseLocalGame<T>` → `EFT.AbstractGame` → MonoBehaviour），且含显式实现 `IBotGame.get_BotsController`；`EFT.BotsController` 是**普通类**（非 Unity 对象）。而 `Core\BodyguardSpawnService.cs` 里两条策略（策略 2b / 策略 3）写的是 `Type.GetType("EFT.IBotGame, Assembly-CSharp")` —— 全名字符串对不上，**恒返回 null，整段被跳过**；剩下只有「场上已有存活 `BotOwner`」那条路能走，于是进图早期点「生成」必然失败。

**改法（改源码，不写 IL 补丁、不改字节）**：新增 `ResolveBotGameType()` —— ① `Type.GetType("IBotGame, Assembly-CSharp")`；② 兜底按**接口简单名**在 `typeof(GameWorld).Assembly` 里扫（`FindInterfaceByName`，只挑 `IsInterface && Name=="IBotGame"`）；③ 再兜底扫全 AppDomain。成功记 `[Min] ibotgame-resolve via=scan|appdomain`，失败记 `[Min] ibotgame-resolve failed`；结果静态缓存（`_botGameType` / `_botGameTypeResolved`）。两处调用点改为 `ResolveBotGameType()`。

**版本**：`Shared\BuildInfo.cs:17`、`installer\src-tauri\tauri.conf.json:4`、`installer\src-tauri\Cargo.toml:3`、`installer\ui\index.html:90` 全部 → 0.1.17（逐条字面量替换 + 命中数断言）。

**产物与校验**：

| 文件 | 体积 | sha8 | 版本串 |
| --- | --- | --- | --- |
| `bin\Release\SENTINEL.Min.dll` | 210,432 B | `DB44CF22` | UTF-16 `0.1.17` ×12 / `0.1.16` ×0 |
| `installer\src-tauri\payload\payload.zip` | 146,288 B | — | 内嵌 dll 与仓库产物 sha8 一致（`db44cf22`）；服务端 `package.json` = 0.1.17 |
| `installer\dist\SENTINEL-MIN-Setup.exe` | 3,089,920 B | `B811EE35` | ASCII `0.1.17` ×1 / `0.1.16` ×0 |

dll 内 `IBotGame, Assembly-CSharp` 出现 2 次；`EFT.IBotGame` 仍出现 1 次，那是第 ① 步的兼容 fallback 字面量（不是坏字符串）。

**验收口径（下一局）**：点「生成」后日志应顺序出现 `[Min] botscontroller-resolve via=ibotgame EFT.LocalGame` → `[Min] botspawner-resolve via=property` → `[BotSpawn] === 开始生成 ===` → `[BotSpawn] === 生成流程完成 count=N ===`。若停在 `ibotgame-resolve failed` 或 `botspawner-resolve` 之后，把这几个行贴回来。
### 0.1.17（2026-11-22 续）· 局内面板点不动：指针被锁在屏幕中央

**症状**：局内按开关开面板，面板画得出来（`gui 0.28ms` 一直在跑），但鼠标点不到任何按钮；菜单/藏身处里却正常。

**根因（代码侧事实，不是猜）**：Min 的 DLL 里**完全没有光标记账** —— 全仓 `.cs` 搜 `Cursor|lockState|CursorLockMode` 命中 **0 处**。而 EFT 局内由 `CursorSwitcher.SetCursorLockMode` 把指针设成 `CursorLockMode.Locked`（`Cursor.visible=false`），此时 `Input.mousePosition` 恒在屏幕中心，IMGUI 的 `Event.current.mousePosition` 也就恒在中心 —— 右侧面板的按钮永远够不到。菜单/藏身处指针本来就自由，所以之前测不出来。
免费版没这个病，因为 `UI\MenuRenderer.cs` 有一套 `CaptureCursor()`(`:196-207`) / `ReleaseCursor()`(`:209-215`) / `KeepCursor()`(`:218-223`)，且 `:68` 在每一帧 Update 里都调 `KeepCursor()`。

**改法（只改 `Plugin.cs`，104 行 → 约 145 行）**：
- 新增 `_cursorCaptured` / `_savedCursorVisible` / `_savedCursorLockMode` 与 `ApplyCursor()` / `ReleaseCursor()`：面板可见时首次记下原状态并强制 `Cursor.visible=true` + `lockState=None`，**每帧都强制**（EFT 的 CursorSwitcher 会重新锁回去）；面板关闭时精确还原。
- 开关与 Esc 统一走新的 `SetPanelVisible(bool)`，日志追加 `cursor=free|restored`。
- 顺手修掉一个既存缺陷：原来开关分支里 `return;` 会把 `MinProfiler.EndUpdate()` 跳过，导致 Begin/End 不成对；现在改成 `if / else if` 顺序执行，EndUpdate 一定跑到。
- `OnDestroy` 里补 `ReleaseCursor()`，退出/卸载不留「指针是自由的」这种脏状态。
- 没有做输入屏蔽：免费版同样只接管指针、不拦射击，实测局内没有误开火，保持与免费版一致的行为。

**产物（同一版本号 0.1.17，未发版，直接覆盖）**：

| 文件 | 体积 | sha8 |
| --- | --- | --- |
| `bin\Release\SENTINEL.Min.dll` | **210,944 B** | **`ACAFE68B`** |
| `installer\src-tauri\payload\payload.zip` | 146,669 B | 内嵌 dll 与仓库产物一致（`acafe68b`），服务端 `package.json` = 0.1.17 |
| `installer\dist\SENTINEL-MIN-Setup.exe` | **3,090,432 B** | **`11F34C8E`**（ASCII `0.1.17` ×1 / `0.1.16` ×0） |

dll 元数据里已出现 `lockState`（get+set）、`set_visible`、`CursorLockMode`、`ApplyCursor`、`ReleaseCursor` —— 说明接管代码确实编进去了（上一版这些串一个都没有）。

**验收口径**：局内开面板 → 指针要能自由移动并点中按钮；关面板 → 指针恢复成「隐形且锁中心」的原状，能正常转视角开火。日志里应出现 `[MIN] panel shown cursor=free` 与 `[MIN] panel hidden cursor=restored`。
## 0.1.17 续 · 安装器误报「未检测到 BigBrain」

**现象（用户真机，2026-11-22 22:30）**：`E:\EFT\BepInEx\plugins\DrakiaXYZ-BigBrain\DrakiaXYZ-BigBrain.dll` 明明在（43 KB，2026-08-02），安装器第二页仍显示「未检测到 BigBrain（保镖能生成但不会动）」。

**根因**：`installer\src-tauri\src\main.rs` 的 `has_bigbrain_anywhere` 用深度受限遍历，但把「剩余层数」写成了**剩余目录数**：

```rust
let mut depth_left = 3;
while let Some(dir) = stack.pop() {
    if depth_left == 0 { continue; }   // 弹出第 4 个目录起，后面全部 continue
    ...
    depth_left -= 1;                    // 每弹一个目录就减一，不是每下一层减一
}
```

`plugins` 下有 4 个子目录（`DrakiaXYZ-BigBrain`、`SkyShieldTrainer`、`SkyShieldTrainer.Pro`、`spt`），栈是后进先出：先处理 `plugins` 本身，然后把 4 个子目录压栈，接着只够处理 3 个就归零，`DrakiaXYZ-BigBrain` 通常排在最前压栈、最后弹出 —— **根本没被翻开**，于是恒报「未检测到」。

**改法**：换成显式的 `(目录, 层深)` 栈，层深按父目录 +1，上限 4 层、最多扫 4096 个目录（防目录风暴），其余逻辑不变。

**验证（真机跑测试，不靠肉眼）**：在 `main.rs` 末尾加 `#[cfg(test)] mod tests`，其中 `detects_bigbrain_in_real_spt_tree` 直接对 `E:\EFT` 这个真实目录调用被修的函数（目录不存在时跳过，换机器也能跑）；`missing_bigbrain_is_false` 保证空树仍返回 false。

```
cargo test --release --offline
running 2 tests
test tests::missing_bigbrain_is_false ... ok
test tests::detects_bigbrain_in_real_spt_tree ... ok
test result: ok. 2 passed; 0 failed
```

**产物（版本号仍 0.1.17，安装器外壳单独重出；唯一编译警告是既有的 `server_mod_dir` 未使用）**：

| 文件 | 体积 | sha8 |
| --- | --- | --- |
| `installer\dist\SENTINEL-MIN-Setup.exe` | **3,090,432 B** | **`99C42058`**（ASCII `0.1.17` ×1 / `0.1.16` ×0） |
| `installer\dist\SENTINEL-MIN-Setup.zip` | 1,432,685 B | **`4CEB9659`** |

**验收口径**：打开新安装器、目录选 `E:\EFT` → 第二页该项应为绿色「已就绪」，不再出现「未检测到 BigBrain」。面板与 dll 未改动，无需重装 mod。

---

## 0.1.17 续 · 图标重制（2026-11-25，未发版，等下一次打包）

**背景**：用户否掉第一版（盾牌+M+青线，Pillow 画的），要求与 `D:\TengriQaghan` 同族、按 iOS 26 / Liquid Glass 语言。

**做法**：图标源改为 SVG（`docs/design/brand/sentinel-min-icon.svg`），要素全部对齐参考工程 `build\icon.svg`：
squircle 连续曲率（贝塞尔控制点 235/1024 = 22.95%）、多层渐变叠在同一 path（不套 clipPath，否则 ≤32px 四角出白伪影）、
手绘几何字形（非字体字形）、单一光源、投影。渲染走 `installer/scripts/build-icons.mjs`（复用
`D:\TengriQaghan\tengriqaghan\node_modules` 的 sharp + png-to-ico，**Min 不新增依赖**），
≤24px 出「提亮补偿版」（投影减轻、笔画 96→108、字形外扩），与参考工程同一套小尺寸策略。

**踩到并修掉的三个渐变 bug**（都是"看起来像调色失败，其实是坐标单位错"）：
1. `base` 线性渐变在 `gradientUnits="userSpaceOnUse"` 下写成 `y2="1"` —— 用户单位是像素，等于渐变只跨 1 个像素，整片被最后一个 stop `#d95600` 填成死褐色。
2. `vign` 用径向渐变 `r="72%"`：百分比按视口对角线换算，半径够不到角落，而**径向在半径外取最后一个 stop**，结果 0.28 的暗色把上半区整片压暗（越靠上越脏）。改成线性渐变（y 690→1024）。
3. `diag`/`topglow` 用偏白的色叠在琥珀上会去饱和（参考工程用同色系浅蓝所以不脏）；改成同色系 `#ffc266` 0.32 + 白 0.14，并去掉字形第二层镜面（平涂＋柔影，小尺寸才不糊）。

**产物**（均已覆盖）：
- `installer/src-tauri/icons/`：`icon.png`(512, 67.0KB)、`icon-512.png`、`128x128@2x.png`(256)、`128x128.png`、`icon-64.png`、`32x32.png`、`icon.ico`(**16/24/32/48/64/128/256 七帧**，363.8KB)
- `docs/design/brand/sentinel-min-icon-{1024,512,256}.png`（1024 140.3KB）
- 源与脚本：`docs/design/brand/sentinel-min-icon.svg`、`installer/scripts/build-icons.mjs`；旧 Pillow 脚本 `_diag/make_min_icon_v3.py` 仅留作对照，不再是源。

**待办**：重出 `SENTINEL-MIN-Setup.exe`（exe 图标是 cargo 编译时嵌入的，必须重新构建才换得掉）；
安装器收尾页与 F7 面板加「加入 KOOK 频道 https://kook.vip/nvTaEr」入口。
---

## 0.1.17 续 · 官方频道入口（安装器 + 面板）+ 安装器重出（2026-11-25）

**目标（用户原话）**：安装器更新、新图标、新引导，游戏内菜单也要引导；只动 Min，F8/F9 不碰。

### 安装器（`installer/`）
- 标题栏与引导页的品牌标记从「字母 S 方块」换成新图标本体：`installer/ui/icon.png`（68798B，来自 `src-tauri/icons/icon.png`），`.mark`/`.logo` 改为 `<img>` + `object-fit:contain`。
- 新命令 `open_url(url)`（`src-tauri/src/main.rs`）：只放行白名单前缀 `https://kook.vip/`、`https://sentinelspt.top/`，并拒绝空格与引号（避免拼进 `cmd /C start` 被拆参数）；Windows 走 `cmd /C start "" <url>`，非 Windows 走 `xdg-open`。已注册进 `invoke_handler`。
- 引导第 2 页加一行 `有问题、想看更新公告：SENTINEL MIN 频道 · kook.vip/nvTaEr`；完成页加「加入 KOOK」按钮 + 上方一行同款提示。所有入口共用一个 JS 常量 `COMMUNITY_URL = "https://kook.vip/nvTaEr"`，点 `.kook` 类或按钮都调 `open_url`。
- 三视图离屏渲染已验证排版（Edge `--headless=new --window-size=520,448`）：完成页三按钮「打开游戏目录 / 加入 KOOK / 完成」在 520 宽内不换行、不裁切。

### 面板（`UI/MinPanel.cs`）
- 头部品牌角标：沙色方块 + 黑 `S` → **琥珀 `#FF9A0A` 圆角块 + 白色 `M`**（与新图标同一口径）。
- 页脚改成三段：`SPT 4.1.6` / **`社区 KOOK`（可点）** / `F7 收起`；点中间那段走 `OpenCommunity()`（`Application.OpenURL` + 状态条提示 + 点击音）。
- 设置页底部新增「社区」分组 + 单行卡片：`K` 图标 + 「加入 KOOK 频道」+ `kook.vip/nvTaEr` + 右侧「打开」按钮，整行也可点（只留整行热区时玩家会当成纯文字）。
- 高度：`ContentHeight` 在 `tab == 3` 时额外加 `26 + RowHeight + 18`（组标题 + 一行卡片）；面板本来就有「超屏自动限高 + 内容区滚动」兜底，不会溢出到屏幕外。
- 常量 `CommunityUrl = "https://kook.vip/nvTaEr"` 放在 `MinPanel` 类顶部，安装器与面板共用同一地址。

### 产物与自检
- `bin/Release/SENTINEL.Min.dll` **211,968B / sha8 `20B500A3`**（UTF-16 内含 `KOOK`×6、`kook.vip`×3、`社区`×2、`加入`×2）。
- `installer/src-tauri/payload/payload.zip` 147,392B（内含同一份 dll，211,968B）。
- `installer/dist/SENTINEL-MIN-Setup.exe` **3,157,504B / sha8 `A9F37328` / 20:59:45**；`SENTINEL-MIN-Setup.zip` 1,499,976B / `F5F3BD6C`。版本仍 0.1.17（本机覆盖式更新，未发新版号）。
- `cargo build --release --offline` 唯一警告是既有的 `server_mod_dir` 未使用；`dotnet build` 0 警告 0 错误。

### 待办
- 用户装一次验证：完成页「加入 KOOK」应打开浏览器到频道；局内 F7 → 页脚 `社区 KOOK` 与 设置页「加入 KOOK 频道」都同址。
- 若确认无问题，下一次发版把版本号抬到 0.1.18 再出一份（避免同一版本号两种内容并存）。

---

## 0.1.18（2026-11-25）· 玩家页收成五个子页签：医疗 / 食品 / 弹药 / 手雷 / 贵重

**为什么改**：玩家页原来是「医疗 6 行 + 贵重 4 行」全铺在一个页面里，往下滚才能看到贵重；食品这一类干脆没有入口。改成子页签后，一次只看一类，面板高度不随物品数增长，还能继续加分类。

**目标（用户原话）**：「玩家这个页面底部不是有医疗、贵重物品两个？能不能用一个子 tab 收拢，我们再新增一个食品，新的 4 个（水、食物）」「可以了，就这样，准备 0.1.18」。

### 面板结构
- 子页签顺序按进图优先级：**医疗 → 食品 → 弹药 → 手雷 → 贵重**。
- 五格 `flex` 均分铺满内容宽（右侧不留空），高度 30px（比顶部主页签矮 10px）、字号 11px，层级一眼能分。
- 医疗仍是 6 行（内容不动），其余四类各 4 行；切换时面板高度只在「医疗 ↔ 其它」之间变一次。
- 「全选」只作用于**当前子页签**：看不见的清单被一起勾上，玩家会以为漏发或发多了。
- 发放按钮一次照顾五个页签：谁被勾了就发谁，结果行只列非零类别（`医疗 2 · 弹药 1 叠`）。

### 新增两类真实物品（模板 id 均在 `items.json` 里核对过 `_name`）
- 食品：瓶装水（0.6L）、Aquamari 净水瓶、军用干粮、炖牛肉罐头。
- 弹药：5.45×39 BS、5.56×45 M855A1、7.62×39 BP、9×19 AP 6.3；**一个「×1」= 120 发**，发放时按 `StackMaxSize` 自动拆叠（通常 60/叠 → 两叠）。
- 手雷：F-1、M67、VOG-25、RDG-2B 烟雾弹。

### 代码
- `Core/ItemGrantEngine.cs`：`GrantRow` 增 `UnitsPerStep`（面板一个「×1」代表多少实物，弹药 120），`Grant()` 里 `units = count * UnitsPerStep`。
- `Core/MinSettings.cs`：新增 `FoodCounts` / `AmmoCounts` / `GrenadeCounts` 三组计数与 `ItemTab`，`Normalize()` 补长度兜底，`Snapshot()` 落盘 ⇒ 重启记得住子页签与每类数量。
- 新建 `Core/FoodGrantService.cs`、`Core/AmmoGrantService.cs`（`RoundsPerStep = 120`）、`Core/GrenadeGrantService.cs`，结构照 `Core/ValuableGrantService.cs`（`Labels`/`AliasKeys`/`FallbackTpl` + `Rows()` + `Grant()` + `LastGranted`/`ResetRaidState()`）。
- `UI/MinPanel.cs`：`ContentHeight(tab, itemTab)` + `RowCount(tab, itemTab)`（`itemTab == 0 ? 6 : 4`）；`DrawPlayer` 整段重写（子页签 + 五分支卡片 + `ItemTabs()`/`GrantHint()`/`CurrentCounts()`/`DetailLine()` 辅助方法）。四语文案全在行内 `L(zh, en, ja, ru)`。

### 产物与自检
- `bin/Release/SENTINEL.Min.dll` **222,720B / sha8 `1386A15A`**（UTF-16 `0.1.18` ×11、`0.1.17` ×0；元数据含 `FoodGrantService`/`AmmoGrantService`/`GrenadeGrantService`/`UnitsPerStep`/`ItemTab`）。
- `installer/src-tauri/payload/payload.zip` **153,151B / sha8 `55CFE559`**（内嵌同一份 dll 222,720B + `SENTINEL.Min.pdb` 72,300B + 服务端 `0.1.18`）。
- `installer/dist/SENTINEL-MIN-Setup.exe` **3,522,560B / sha8 `207B1A85` / 21:44:21**（ASCII `0.1.18` ×1、`0.1.17` ×0）；`SENTINEL-MIN-Setup.zip` 1,563,314B / `1DAAEBBF`。
- `dotnet build -c Release` **0 警告 0 错误**；`cargo build --release --offline` 1m39s，唯一警告是既有的 `server_mod_dir` 未使用。
- 版本文档四处同步到 0.1.18：`Shared/BuildInfo.cs:17`、`installer/src-tauri/tauri.conf.json:4`、`installer/src-tauri/Cargo.toml:3`、`installer/ui/index.html:90`。

### 待办（真机验收）
- 五子页签可切换，食品/弹药/手雷能真发放（弹药一次 120 发、拆两叠）。
- 「全选」只改当前页签，切走再回来数量还在。
- 退游戏重进：子页签与五类计数都还在（`MinSettings` 落盘）。

---

## 0.1.18 续 · 频道文案与视频封面（2026-11-26）

**背景**：0.1.18 打包完成后，需要把 KOOK 频道的两条帖子更新到新版本，并给录制的使用视频配一张封面。两条都不改代码，只产出「给人看的东西」，所以单独立一节，避免和功能改动混在 0.1.18 那一节里。

### 一、频道文案（可直接整段粘贴）

| 文件 | 用途 | 大小 |
|---|---|---|
| `docs/kook/公告-0.1.18.md` | #公告 频道正文 | 4,552 B |
| `docs/kook/下载与安装-0.1.18.md` | #下载与安装 频道正文（安装器作为附件一起发） | 4,853 B |

写法沿用 0.1.17 的三语混排（中文正文 + 英文/俄文小字），但补了三处以前漏掉的：
- 公告里明确「安装器在本帖下方附件」，0.1.17 只写「见 #下载与安装」，玩家找不到附件。
- 下载帖新增「从 0.1.17 升级」一节：覆盖安装、配置 `BepInEx\config\SENTINEL-Min.json` 保留、面板右下角应显示 `v0.1.18`。
- 下载帖写明「弹药 ×1 = 120 发，进包自动拆两叠」——不写清楚会被当成漏发。

### 二、视频封面（纯 HTML 排版，三版）

封面不用画图软件，全部 HTML/CSS/SVG 排出来再截图，改字改色只改一个文件：

| 产物 | 尺寸/大小 | 源 | 出图脚本 |
|---|---|---|---|
| `docs/design/video-cover-fuse.png` **推荐** | 1920×1080 / 549,940 B / `7FA05E2B` | `video-cover-fuse.html`（13,855 B） | `shoot-cover-fuse.mjs` |
| `docs/design/video-cover-min.png` | 1920×1080 / 635,108 B / `F68A3389` | `video-cover.html`（19,670 B） | `shoot-cover.mjs` |
| `docs/design/video-cover-family.png` | 1920×1080 / 510,585 B / `B54A269B` | 同上（`?p=family`） | 同上 |

- **融合版**照 `E:\WorldModelGeneraor\Phoenix-DRX\docs\images\cover-a.png` 的节奏重排：两行超大中文标题（第二行换色）、中圆点副标题、三个圆点胶囊卖点、语言列表、左下版本条。首屏最大位置给中文卖点（132px「F7 一按 / 全都在里面」），品牌降级为左上徽标——缩到 320px 缩略图也能读。
- **面板仿真**是照真实 UI 排的（五个子页签、「1 组 = 120 发」、每行只亮一档）。融合版去掉了「红黄绿灯 + 路径」的假窗口条，改成面板右上角悬浮一枚 **F7 键帽**（写「局内呼出」）——MIN 是局内浮层，不是桌面程序，套窗口条反而露怯。
- **三产品线版**用卡片列 SENTINEL / MIN / SENTINELLink，不画假面板。

重新出图（复用 Tengri 工程的 `node_modules`，Min 不新增依赖）：

```
cd D:\sptEdior\SENTINEL-Min\docs\design
$env:NODE_PATH='D:\TengriQaghan\tengriqaghan\node_modules'
node shoot-cover-fuse.mjs        # 融合版
node shoot-cover.mjs             # min + family 两张
```

**教训（踩过一次，记下来）**：Edge 158 在本机用 `msedge --headless=new --screenshot=... <url>` 会报
`Multiple targets are not supported in headless mode`（exit 13）且不产图；之前偶尔能出图是因为命令行被**已在运行的 Edge 进程**接管了，杀掉所有 msedge 后必现。现在统一走 Playwright（CDP）驱动，稳定。

### 三、真机落盘佐证（0.1.18 装到 `E:\EFT` 后实测）

用户在 `E:\EFT` 装过 0.1.18 并运行，配置里有：
`"ItemTab": 4`、`"FoodCounts"/"AmmoCounts"/"GrenadeCounts"` 三组数组各 4 项、长度与 `Normalize()` 兜底一致 ⇒ 新字段的**写盘格式与读回路径都通了**。卸载时该文件已备份到 `D:\sptEdior\_diag\min-config-0.1.18-run.json`，要复盘字段结构不必重装。

卸干净的四处（顺带记坑）：`BepInEx\plugins\SENTINEL.Min\`、`SPT_Runtime\user\mods\SENTINEL.Min.Server\`、`BepInEx\config\SENTINEL-Min.json`、`BepInEx\config\com.sentinel.min.cfg`，另加一个容易漏的 `SPT_Runtime\user\mods\SENTINEL.Min.Server.zip`——**这个不清，SPT 启动时仍会加载一遍服务端 mod**。

### 四、待办

- 视频封面上真机图替换：现在右侧是排出来的面板；若拿到原分辨率、只含面板的截图，替换 `.win` 内层即可，版式不动。
- `docs/kook/*0.1.18.md` 已就绪但**尚未发到频道**（等用户贴）。
## 0.1.19（2026-12-02）· 修局内面板点不动：鼠标坐标被换算了两次

### 现象
0.1.17 已经接管了指针（`panel shown cursor=free`），但 2560×1440 的玩家仍然「面板看得见、点哪儿都没反应」，一整天 20 多次点击全部落空。1080p 下同一个 dll 点得动。

### 根因（坐标被换算两次）
`UI\MinDraw.cs` 的画法是「整块 GUI 用 `GUI.matrix` 放大 `scale = Screen.height / 1080f`（1440 下 = 1.33），然后所有 rect 都按虚拟坐标算」。问题出在命中路径把这些 rect 和鼠标直接比较：

```csharp
// 0.1.18 及以前
Vector2 p = Event.current.mousePosition;
if (Scale > 0.001f) p /= Scale;      // ← 多除了一次
```

Unity 在处理事件时**已经**用 `GUI.matrix` 的逆矩阵把 `Event.current.mousePosition` 变换过一遍，它本身就在虚拟坐标里。再除一次就等于换算了两次。

用玩家自己的诊断日志验算（`[MIN] ui-click-miss raw=1640,518 scale=1.33 panel=1504,…`）：

| 量 | 值 | 判断 |
|---|---|---|
| 面板矩形（虚拟坐标） | x ∈ 1504 … 1896 | — |
| 事件报的 `raw.x` | **1640** | 落在面板内 ⇒ 事件坐标是虚拟坐标 |
| 面板矩形（屏幕像素） | 1504×1.33 … 1896×1.33 = 2000 … 2522 | 玩家确实点在面板上（屏幕 x≈2186） |
| 代码里 `raw / 1.33` | **1233** | 跑到面板左侧 271 px，必然落空 |

⇒ 1080p 下 `scale = 1`，除以 1 是空操作，所以作者自测永远正常；只要不是 1080p 高度，整块面板都点不中。

### 改法
1. `UI\MinDraw.cs` 的 `Mouse` 属性去掉 `p /= Scale`，改为直接用事件坐标（`- ViewOrigin + ViewScroll` 保留，滚动区仍然要对齐视图原点）。
2. `Scale` 字段保留但注明**只用于绘制与自检**，命中路径不许再读。
3. `UI\MinPanel.cs` 加坐标系自检（每局一次，非 1 倍缩放才打）：同时报「原值」和「除以 scale 后」哪个落在面板内，下次再有类似怀疑，一行日志就能定性。

```
[MIN] ui-space-check scale=1.33 screen=2560x1440 raw=2186,522 inPanel=yes raw/scale=1640,392 inPanel=no panel=1504,12 392x708
```

验收判据：日志出现上面这行（`raw … inPanel=yes`、`raw/scale … inPanel=no`），且面板所有按钮、页签、子页签、行内 ×0–×3 都能点。

### 产物
| 文件 | 字节 | sha256 前 8 |
|---|---:|---|
| `bin\Release\SENTINEL.Min.dll` | 223,744 | `FEC53844` |
| `installer\src-tauri\payload\payload.zip` | 153,541 | `4B9AA361` |
| `installer\dist\SENTINEL-MIN-Setup.exe` | 3,522,560 | `6E6CF36B` |
| `installer\dist\SENTINEL-MIN-Setup.zip` | 1,563,335 | `727A6F83` |

- 版本串核对：dll 内 UTF-16 `0.1.19` ×11、`0.1.18` ×0；exe 内 ASCII `0.1.19` ×1、`0.1.18` ×0。
- 构建：`dotnet build -c Release` 0 警告 0 错误；`cargo build --release` 通过（唯一警告是既有 `server_mod_dir` 未使用）。
- 坑：首次 `cargo build --offline` 报 `failed to download brotli v9.1.1`，去掉 `--offline` 联网补齐后正常（这台机的 registry 缓存里少了这个 crate）。

### 教训
凡是「用 `GUI.matrix` 缩放 + 自己算命中」的 IMGUI 面板，都必须留一条「非 1 倍缩放」的验证路径；只在 1080p 自测等于没测。
---

## 0.1.20（2026-12-02）· 玩家页新增「子弹模式」（普通 / 冲击 / 吸血）

三档，从免费版 SPT SENTINEL 移植两档效果；位置在**玩家 → 弹药**子页签顶部，弹药列表之上。

### 为什么放在弹药页
子弹模式只影响打出去的子弹，和弹药同屏最省一次跳转；弹药页只有 4 行，留白最多，加一张 92px 的卡不会把面板撑高到要滚动。医疗/食品/手雷/贵重四个子页签完全不出现这张卡。

### 三档语义
| 档位 | 行为 | 参数 |
|---|---|---|
| 普通（默认） | 原版弹道与伤害，不附加任何效果 | — |
| 冲击 | 命中点 7 米内**敌人**受钝击伤害并被推开 | 伤害 18–70（`max - (max-min)·(d/r)²`）、推离 `Lerp(1.5, 5.5, falloff)`、`MovementPause Lerp(0.2, 0.6, falloff)`、刚体冲量 450 |
| 吸血 | 每发**有效命中**回复生命，上限 18/发 | 七部位按「缺失比例降序」补，满血或未造成伤害不触发 |

铁律：只作用于敌人。自己与登记在案的保镖既不挨伤害也不被推。

### 代码结构
| 文件 | 作用 |
|---|---|
| `Features\BulletMode.cs` | 三档枚举，取值与 `MinSettings.BulletMode` 的 int 一一对应（顺序不可改，改了老存档会读错档） |
| `Features\BulletEffectRuntime.cs` | 状态机：登记 → 预处理 → 生效；池化 Shot 的旧记录清理；档位同步；过期登记清理 |
| `Features\ShockwaveService.cs` | 冲击波：`OverlapSphereNonAlloc` 找敌人 → 视线过滤 → 推离 + 钝击伤害；松散刚体冲量 |
| `Features\VampiricHealService.cs` | 吸血：`ActiveHealthController.Heal` 按部位缺口分配，返回实际回复量 |
| `Features\BulletEffectPatches.cs` | 三个 Harmony 挂点（Min 里第一次真正打补丁） |
| `UI\MinPanel.cs` | `DrawBulletMode` 卡片 + `ContentHeight` 加高；说明文字随档位变 |
| `Core\MinSettings.cs` | `int BulletMode` + `Normalize` 夹取 + 进 `Snapshot()`（否则切档不落盘） |
| `Plugin.cs` | Awake 装补丁 + 同步档位；Update 每帧对齐档位并 Tick；进出图 `ResetRaidState()` |

### 挂点
1. `BallisticsCalculator.CreateShot` → Postfix：登记这一发（`Parent != null` 的破片放过；`PlayerProfileID` 必须等于本地玩家，抢别人的子弹会让敌人的枪触发我们的效果）
2. `GameWorld.ShotDelegate(Shot)` → Prefix 判定 / Postfix 生效
3. `EFT.ClientGameWorld.ShotDelegate(Shot)` → 同上（局内实际走这条）

装不上只记一行日志，面板与发放功能照常：`[MIN] bullet-effect patches=3 (CreateShot, GameWorld.ShotDelegate, ClientGameWorld.ShotDelegate)`

### 产物
| 文件 | 字节 | sha256 前 8 |
|---|---:|---|
| `bin\Release\SENTINEL.Min.dll` | 237,568 | `F284FB14` |
| `installer\src-tauri\payload\payload.zip` | 163,516 | `71F478B8` |
| `installer\dist\SENTINEL-MIN-Setup.exe` | 3,532,800 | `321574B6` |
| `installer\dist\SENTINEL-MIN-Setup.zip` | 1,573,012 | `CAD35E77` |

- 版本串：dll 内 UTF-16 `0.1.20` ×10、`0.1.19` ×0。
- 构建：`dotnet build -c Release` 0 警告 0 错误；`cargo build --release --offline` 通过（唯一警告仍是既有 `server_mod_dir` 未使用）。

### 踩坑
1. `Item` 在 `EFT.InventoryLogic`，不在 `EFT`；`ActiveHealthController` 在 `EFT.HealthSystem`。
2. `EBulletState` 是 `Shot` 的嵌套枚举（`Shot.EBulletState`），不是顶层类型。
3. `BodyPartCollider.Player` 是 `IPlayer`，要 `as Player` 才能进我们的判定。
4. `PlayerBones` 没有 `Chest` 字段（0.16 里是 `Neck`/`Shoulders`），冲击波距离改取 `BodyPartCollider.Center`。
5. `Harmony.UnpatchAll(string)` 已过时，改用实例 `UnpatchSelf()`。
6. 用 PowerShell 解码整个 dll 找中文字面量会漏（元数据堆不对齐，UTF-16 解码错位）；要按字节比对 `Encoding.Unicode.GetBytes`。
### 0.1.20 补丁：分段控件选中态不再「带竖线边框」
- 现象：玩家页「子弹模式」三档里，选中的那一格右缘多出一条竖线，像给方块描了边。
- 根因：`MinDraw.Segment` 的每个单元格内缩 2px，缝隙里透出轨道底色；而选中块用的是**半透明** `FillPrimary`（120,120,128,0.36）叠在同样半透明的轨道（0.24）上，两层叠出来的边界就是那条线。
- 改法：`MinTheme` 新增不透明 `FillSelected = (74,74,78,255)`；`MinDraw.Segment` 与 `MinDraw.Pill` 的单元格改为**同宽同高、左右不留缝**，选中块只在外侧画圆角、内侧用直角补齐（首格外圆角保留、末格右外圆角保留），文字左右各留 3px/2px 内边距。
- 对照图：`docs\design\segment-fix.html` → `segment-fix.png`（旧/新/首末格三种状态并排）。
- 影响面：主页签、子页签、子弹模式三档、行内 ×0–×3 全部走同一套控件，这次一起变干净。
- 重新打包后产物：`SENTINEL.Min.dll` 237,568 B / `48D5F652`；`payload.zip` 163,716 B / `5DF828F7`；`SENTINEL-MIN-Setup.exe` 3,532,800 B / `079EC36A`；`SENTINEL-MIN-Setup.zip` 1,572,952 B / `4A19F006`。
### 0.1.20 补丁：子弹模式三档加音效
- 需求：用户反馈「子弹模式的选项没有音效」。
- 做法：`UI\MinAudio.cs` 的 `MinSound` 增两档专音，均为运行时合成、不引音频文件——
  - `Shock = 6`：`MakeImpact(150Hz, 0.16s, gain 0.45, decay 1.9)`，低频正弦按 1→0.6 下滑 + 半个八度次低频 + 头 20% 确定性噪声（固定种子 `0x9E3779B9`，每次一致），听感是一声闷「咚」。
  - `Drain = 7`：`MakeSweep(760→1750Hz, 0.13s, decay 3.2, gain 0.40)`，相位累加的线性上滑 + 二次谐波 0.22，听感是「吸」一下。
- 接线：`UI\MinPanel.cs` 新增 `private static MinSound BulletModeSound(int mode)`（0→`Toggle`、1→`Shock`、2→`Drain`）；`DrawBulletMode` 里档位变化时在 `SyncFromSettings` 之后 `MinAudio.Play(BulletModeSound(picked))`，只在**真的换了档**才响，不动滑块不响。
- 尊重设置页的「音效」总开关：`MinAudio.Play` 在 `_enabled == false` 时直接返回。
- 产物（0.1.20 重打）：`SENTINEL.Min.dll` 238,592 B / `51A16929`；`payload.zip` 164,430 B / `00F79254`；`SENTINEL-MIN-Setup.exe` 3,533,824 B / `7BCA2ACF`；`SENTINEL-MIN-Setup.zip` 1,573,897 B / `E8423E66`。
- 验证教训：成员名在 .NET 元数据的 **UTF-8** 字符串堆里，用户字符串字面量才是 UTF-16；用 UTF-16 扫 dll 查方法名会假阴性（本次 `MakeImpact`/`Drain` 一度判成 MISSING）。
### 0.1.20 补丁二：竖线仍未修好 —— 真因是 `Round()` 的九宫格切片
- 反馈：用户装 0.1.20 后发来截图，选中格左右仍有竖线。
- 复核：第一次只改了「半透明叠加 + 2px 内缩」，方向不对。实测几何：面板 392 px → 卡片内宽 364 → 分段宽 340 → **每格 340/3 = 113.333 px**，格边界落在 113.333 / 226.667，都不是整数像素。
- 真因：`MinDraw.Round()` 用 9 块贴图拼圆角（TL/T/TR + L/C/R + BL/B/BR），每块边界落在半像素上，采样时相邻块各让出 ≈1 px，露出轨道底色 ⇒ 视觉上就是选中块左右各一条竖线。与颜色、内缩无关。
- 改法：新增 `MinDraw.FillCell(Rect cell, int index, int count, float radius)`——
  - 中间格：一次实心 `Rect()`（单次 DrawTexture，无切片缝）；
  - 首/末格：先 `Round()` 出外侧圆角，再用实心矩形盖住内侧 `radius-1` 起的部分，压掉缝；
  - 全部坐标先过新 `MinDraw.Snap(Rect)`（左上 `Mathf.Floor`、右下 `Mathf.Ceil`），相邻格严丝合缝。
  `Segment`（9f）与 `Pill`（7f）都改调 `FillCell`，一套控件全覆盖。
- 几何账与三种选中形态：`docs\design\segment-fix-2.html` → `segment-fix-2.png`（1 px 缝在 1:1 缩放几乎不可见，所以稿子里只给数字与形态，实际以游戏内为准）。
- 产物（0.1.20 第三次重打）：`SENTINEL.Min.dll` 238,592 B / `C5755A38`；`payload.zip` 164,603 B / `BB608E1D`；`SENTINEL-MIN-Setup.exe` 3,533,824 B / `4404FE4E`；`SENTINEL-MIN-Setup.zip` 1,574,141 B / `92D4E90E`。
- 教训：改视觉问题要先确认「绘制方式」再改参数；`Round()`/`Outlined()` 这类九宫格在非整数尺寸下必然出缝，凡是要「无缝相邻」的地方都该用单次 `Rect`。
## 0.1.21（2026-12-02）· 子弹模式不生效：先修「看不见」，再加计数

### 现象与第一手证据
- 用户装 0.1.20 后反馈「子弹模式不起作用」。
- 查 `E:\EFT\BepInEx\LogOutput.log`：全文 **29 行、全是 Warning**，没有任何 `[MIN] bullet-effect patches=…` 这类 Info 行。
- 根因（观测层）：`E:\EFT\BepInEx\config\BepInEx.cfg:99` 仍是 2026-11-23 做「日志量假设」实验时压下去的 `LogLevels = Fatal, Error, Warning`，**实验结束后一直没还原** ⇒ 所有 `LogInfo` 诊断（补丁安装结果、音效首播、坐标系自检、子弹链路）从来没进过文件。
- 已还原为 `Fatal, Error, Warning, Message, Info`（第 75 行 Console 段本来就含 Info，替换时被误改成重复项，已修回单份）。

### 本轮代码改动（`Features\BulletEffectRuntime.cs`）
- 新增 10 秒一次的统计行（**走 Warning，绕开日志级别**）：
  `[MIN][子弹] mode=… track=N(parent n, noLocal n, pidMiss n, ok n) prep=N(worth n) shock=n vamp=n(skip n) ex=n shotPid=xxxxxxxx localPid=xxxxxxxx tracked=n`
  —— 一次就能判定卡在「没登记 / 登记了没判定 / 判定了没生效」哪一步。
- `TrackShot`：加 `_nTrack/_nParent/_nNoLocal/_nProfileMiss/_nTrackOk`，并记录首个样本 `shot.PlayerProfileID` 与本地 `ProfileId` 前 8 位（profile 比对是最可疑的一环）。
- `PrepareImpact`：加 `_nPrep/_nPrepWorth`；`CompleteImpact`：加 `_nShock/_nVamp/_nExcept`；`ApplyVampiric` 三个早退分支计入 `_nVampSkip`。
- `Plugin.Update` 里挂 `Features.BulletEffectRuntime.LogStatsIfDue();`。
- 版本 0.1.21（`Shared\BuildInfo.cs`、`tauri.conf.json`、`Cargo.toml`、`ui\index.html`）。

### 产物
- `SENTINEL.Min.dll` 240,128 B / `89E3B00E`（已直接覆盖到 `E:\EFT\BepInEx\plugins\SENTINEL.Min\`，游戏当时未运行）
- `payload.zip` 165,382 B / `DAA88DF6`
- `SENTINEL-MIN-Setup.exe` 3,534,336 B / `8F700C5A`

### 下一步（等真机数据）
进图 → 玩家 → 弹药 → 选冲击 → 打几枪 → 看 `LogOutput.log` 里的 `[MIN][子弹]`：
- `track=0` ⇒ `CreateShot` 补丁没命中（挂点问题）；
- `track>0 但 pidMiss=track` ⇒ profile id 比对挡掉了（`shotPid` 与 `localPid` 会直接给出答案）；
- `prep=0` 但 `ok>0` ⇒ 命中没走到 `ShotDelegate`；
- `prep>0 worth=0` ⇒ `HitCollider` / `BulletState` 判定太严；
- `shock>0` 但仍没有推人 ⇒ 效果层（`ShockwaveService` 的敌人筛选 / 距离）问题。

### 教训
`[System.IO.File]` 只认绝对路径，`cd` 对 .NET API 无效 —— 这条之前记过，这次又踩了一次，导致第一次提交少了文档。
## 0.1.22（2026-12-02）· 冲击波「调用了但没效果」：先把观测补到目标数

### 0.1.21 真机日志给出的结论（`E:\EFT\BepInEx\LogOutput.log`，887 行）
补丁与链路**都是通的**，之前「看不见」纯属日志级别被我关掉：

```
[MIN] bullet-effect patches=3 (CreateShot, GameWorld.ShotDelegate, ClientGameWorld.ShotDelegate)
[MIN][子弹] mode=Shockwave track=14(parent 0, noLocal 0, pidMiss 0, ok 14) prep=14(worth 14) shock=14 …
[MIN][子弹] mode=Shockwave track=11(parent 0, noLocal 0, pidMiss 4, ok 7)  prep=6(worth 6)  shock=6  …
[MIN][子弹] mode=Shockwave track=18(parent 0, noLocal 0, pidMiss 7, ok 11) prep=12(worth 12) shock=12 …
```
- `track>0` ⇒ `BallisticsCalculator.CreateShot` 命中；`ok>0` ⇒ 我方弹丸被正确识别（`shotPid` 与 `localPid` 都是 `6af696c6`）；`prep=worth` ⇒ `ShotDelegate` 也命中；`shock=6~14` ⇒ `ShockwaveService.Apply` 真被调用了。
- `pidMiss`（4/11、7/18）是霰弹/破片那些 `PlayerProfileID` 为空的弹丸，主弹不受影响。
- ⇒ 卡点不在挂点、不在登记、不在判定，而在**效果层内部**（找目标 / 视线 / 伤害落地）。而上一版只统计「调用次数」，看不出「推到了几个人」——这是我自己的观测缺口。

### 本轮改动
1. `Features\ShockwaveService.cs`：加 `LastColliders / LastPlayers / LastEnemies / LastAffected` 四段诊断；`CollectEnemies` 里逐段计数（碰撞体 → 含玩家的 → 关系判定为敌人的 → 过视线判定的）。
2. **修一个真实隐患**：`IsOccluded` 的射线原来从 `origin`（就是刚命中的那个点，贴在墙面/敌人身上）出发，射线会立刻打回这面墙 ⇒ 整片目标全被判定「被墙挡住」。现在起点沿方向前移 6 cm（`start = origin + unit * 0.06f`），长度同步减 6 cm。
3. `Features\BulletEffectRuntime.cs`：新增 `_nShockHit` 与 `col/ply/ene` 快照，日志行变成
   `shock=N(hit X, col Y, ply Z, ene W)`。
4. 版本 0.1.22。

### 产物（0.1.22）
- `SENTINEL.Min.dll` 241,152 B / `53246C36`（已覆盖到 `E:\EFT\BepInEx\plugins\SENTINEL.Min\`）
- `payload.zip` 165,974 B / `B1A68C04`
- `SENTINEL-MIN-Setup.exe` 3,535,360 B / `0C302491`；zip 1,575,834 B / `7F90BE5B`

### 下一轮判读表
| 看到的 | 结论 |
|---|---|
| `col` 很小（<3） | 命中点附近真的没有碰撞体（打在空中/远处） |
| `col` 大、`ply=0` | 半径内没有 `BodyPartCollider`（打得离人太远） |
| `ply>0`、`ene=0` | 关系判定把敌人当成了自己人（要查 `GetRelation`） |
| `ene>0`、`hit=0` | 视线判定仍在误杀（继续放宽/或直接对 2 m 内免检） |
| `hit>0` 却无感 | 伤害被护甲吃（blunt、穿透 0）或 `ApplyHit` 被游戏丢弃 |
## 0.1.23（2026-12-03）· 冲击波「永远 hit=0」的真因：物理查询数组被填满

### 0.1.22 真机日志（关键片段）
```
[MIN][子弹] mode=Shockwave track=57(parent 0, noLocal 0, pidMiss 34, ok 23)
            prep=23(worth 23) shock=23(hit 0, col 64 ply 0 ene 0)
[MIN][子弹] mode=Shockwave track=108(... ok 31) prep=31(worth 31) shock=31(hit 0, col 64 ply 0 ene 0)
[MIN][子弹] mode=Shockwave track=11(... ok 11) prep=11(worth 11) shock=11(hit 0, col 64 ply 0 ene 0)
```
- `col` **恒为 64**，而 `Hits = new Collider[64]` —— 这不是巧合，是 `Physics.OverlapSphereNonAlloc` **把数组填满了**。
- 7 米半径内先被物理引擎塞进来的是地面、墙、箱子、尸体这些静态/无关碰撞体；`BodyPartCollider` 排在后面 ⇒ 循环从没看到任何一个玩家 ⇒ `ply=0 / ene=0 / hit=0`。
- 这次是我改出来的回归：免费版用的是**分配版** `Physics.OverlapSphere`（结果不截断），我为了「避免每发分配」换成了 `NonAlloc + 64`，把功能换没了。典型的「优化出 bug」。
- 也顺带解释了 0.1.22 为什么「补了视线修正仍然 hit=0」：根本走不到视线那一步。

### 本轮改动（提交 `c16b1dc`）
1. `Features\ShockwaveService.cs`：`Hits` 64 → **512**；新增 `LastTruncated` 累计计数；`OverlapSphereNonAlloc` 返回 `count >= Hits.Length` 时**改走分配版** `Physics.OverlapSphere(origin, radius, ~0, QueryTriggerInteraction.Ignore)` 拿全量（冲击是低频事件，每发一次分配可以接受，正确性优先）。
2. 日志行加 `trunc N`，以后再截断能立刻看见。
3. 版本 0.1.23。

### 产物（0.1.23）
- `SENTINEL.Min.dll` **241,664 B / `0A458673`**
- `payload.zip` 166,135 B / `0CAE47D1`
- `SENTINEL-MIN-Setup.exe` 3,535,360 B / `C46705C2`；zip 1,576,054 B / `FC4AB13F`
- 游戏运行中（进程占用 dll）⇒ 本轮**未覆盖部署**，需退出游戏后装 `installer\dist\SENTINEL-MIN-Setup.exe` 或让我直接覆盖。

### 教训
- `OverlapSphereNonAlloc` 的返回值 == 数组长度时**必须当成截断**，不能当成「正好装满」。所有物理查询都要留这个判断。
- 物理查询结果顺序不可依赖：静态几何体先来，角色可能在最后。
- 上一版把「观测」和「调用」分开了，才让这个问题在 0.1.21/0.1.22 连续两轮里看起来像「链路正常」。
## 0.1.24（2026-12-03）· 冲击弹「推得动、打不掉血」：DamageInfo 只能用真实 Shot 构造

### 关键证据
0.1.23 的日志里出现了上一版没抓到的告警：
```
[MIN] 冲击弹目标失败 NullReferenceException: Object reference not set to an instance of an object
[MIN] 冲击弹部分目标失败 affected=0 failed=1
```
用户同时反馈「bot 有明显位移」——位移与伤害在同一次调用里，位移成功、伤害 NRE，正好对上这两行。

### 根因
`TryApplyToTarget` 里写的是 `new DamageInfo(EDamageType.Blunt, null)`。反编译确认：`DamageInfo` 是 **struct，且只有一个构造器** `DamageInfo(EDamageType damageType, Shot shot)`，构造器内部直接解引用 shot：

```
Damage = shot.AvoidAdditionalDamage ? 0f : shot.Damage;
…
HittedBallisticCollider = shot.HittedBallisticCollider;
Player = shot.Player;
SourceId = shot.Ammo.TemplateId;
```

传 `null` ⇒ 构造器里 NRE ⇒ 每次冲击波都在「推离已执行、伤害未构造」处失败：`hit` 恒 0，人却被推得动。免费版能跑，是因为它从真实命中弹上取的 `Shot`。

顺带一个会静默吞伤害的坑：`BodyPartCollider.ApplyHit` 的内部条件是 `if (playerBridge != null && damageInfo.IsForwardHit) return playerBridge.ApplyShot(...); return null;` —— `IsForwardHit` 默认 false 时不施加也不报错。

### 改法
1. `BulletEffectRuntime.ImpactState` 增加 `public Shot Source;`，在 `PrepareImpact` 里存 `Source = shot`；`ApplyShockwave` 透传给 `ShockwaveService.Apply(..., Shot sourceShot)`。
2. `TryApplyToTarget` 改用 `new DamageInfo(EDamageType.Blunt, sourceShot)` 构造后覆盖各字段（伤害、方向、命中点、`Weapon`、`SourceId`），并显式 `IsForwardHit = true`。
3. `sourceShot == null` 时记一条 `shockwave:noshot` 并跳过伤害（推离仍生效），不再抛异常。
4. `ApplyHit` 返回 null 时记 `shockwave:nullhit`，把「没施加」变成可见事件。

### 产物（0.1.24）
- `SENTINEL.Min.dll` **241,664 B / `029A399B`**（已覆盖到 `E:\EFT\BepInEx\plugins\SENTINEL.Min\`）
- `payload.zip` 166,342 B / `F7FF8F27`
- `SENTINEL-MIN-Setup.exe` 3,535,360 B / `9A688673`；zip 1,576,401 B / `DF007667`

### 验收判据
进图选冲击，对 bot 脚下开一枪：
- 日志出现 `shock=N(hit ≥1 …)`；
- bot 掉血（无甲时更直观）；
- 若出现 `shockwave:nullhit`，说明 `playerBridge` 侧还有问题，把该行发我。

### 教训
- **struct 的唯一构造器如果解引用参数，就不能「先传 null 再赋值字段」**；C# 里 `default(DamageInfo)` + 逐字段赋值也是合法路径，但必须确认没有依赖构造器副作用（本例 `SourceId`、`StaminaBurnRate` 都来自 shot）。
- 效果类代码先做「位移」再做「伤害」时，异常会伪装成「部分生效」，比完全失效更难查；要么先算完所有参数再统一施加，要么各自 try 并分别计数。
---

## 0.1.25 · 安装器三语（2026-12-07）

### 做了什么

安装器原本只有中文硬编码。现在整套支持 **简体中文 / English / Русский**，并且两种方式都能选：

1. **自动**：启动时 `invoke("system_lang")` → Rust 读注册表 `HKCU\Control Panel\International\LocaleName`（`zh-CN` / `ru-RU` …），
   `ru*` → 俄语、`zh*` → 中文、其余 → 英语。读不到注册表才退回 `navigator.language`（WebView2 会受浏览器语言偏好影响，可靠性次一档）。
2. **手动**：标题栏常驻「中 / EN / RU」三格分段控件，点哪个整套换哪个，写进 `localStorage["sentinel-min.lang"]`；
   下次启动**优先用你上次手选的**，不被系统语言覆盖。

### 两个容易漏的地方

- **后端文案也得翻**。界面翻了、弹出来的却是「未检测到 BigBrain」会显得半成品。所以 Rust 侧加了
  `enum Lang { Zh, En, Ru }` + `fn t(lang, zh, en, ru)`，`detect_path` / `install` / `uninstall` 全部收 `lang: Option<String>`，
  检测缺失项、安装/卸载结果、载荷损坏这类异常文案都跟当前语言走。
- **俄语比中文长 40%**。卡片描述原来是单行 `ellipsis`，俄语会被截成「Шесть фиксированных медикаментов — …」。
  改成 `-webkit-line-clamp:2`（最多两行），按钮加 `white-space:nowrap` 保证 `Переустановить` / `Всё равно удалить` 不折行。

### 验证（都是实测，不是目测）

| 项 | 结果 |
|---|---|
| 自动判定 | 假 `system_lang` 返回 `ru-RU` → 首屏标题为 `Телохранители рядом с тобой` |
| 手动切中文 | 点「中」→ `保镖，跟在你身边` |
| 手动切英文 | 点「EN」→ `Bodyguards that stay with you`，`localStorage=en`，`<html lang="en">` |
| 布局 | 520×448 下逐页截图：zh/en/ru 的 ready、uninstall、intro1、intro2 共 10 张，无折行/截断/溢出 |
| 真机窗口 | `PrintWindow` 抓到运行中的安装器：标题栏三格控件在、版本 `v0.1.25`、系统中文 → 首屏中文 |
| Rust 单测 | `cargo test --release` → **4 passed / 0 failed**（新增 `maps_language_tags`、`translates_by_language`） |

### 产物（0.1.25）

- `SENTINEL.Min.dll` **241,664 B / `148DCDFE`**
- `payload.zip` **166,346 B / `8F0B2491`**
- `SENTINEL-MIN-Setup.exe` **3,545,088 B / `DF4DDB1E`**

### 踩的坑

- PowerShell 里 `cd` 之后用 `[System.IO.File]::ReadAllText('相对路径')` 仍然按**进程工作目录**解析，会报「找不到路径」——
  所有 .NET 文件 API 一律传绝对路径。
- 全屏游戏在前台时 `SetForegroundWindow` + 模拟点击打不到安装器窗口（点空了，界面没变），
  但 `PrintWindow(hwnd, hdc, 2)` 仍能拍到被遮挡的窗口内容 —— 以后验 GUI 用这个，别用屏幕截图。

---

## 2026-12-07 · Forge 上架准备（0.1.25）

### 做了什么

| 项 | 结果 |
|---|---|
| 仓库转公开 | 原 private、无 LICENSE。补 `LICENSE`(MIT) + 重写 `README.md` 到 0.1.25，经 REST API 提交（`42843f9f` README / `7e7ad58b` LICENSE），`gh api PATCH -f private=false` 转公开，GitHub 识别 `license=MIT`，匿名 raw `200 OK` |
| 密钥扫描 | 公开前扫 `ghp_` / `github_pat_` / `sk-` / `AKIA` / `BEGIN ... PRIVATE KEY` / `password=`，0 命中；仓库 139 文件 / 734 KiB |
| Forge 字段 | 全部值落到 `docs/Forge-上架-0.1.25.md`：GUID 用代码真值 `com.sentinel.min`（表单里曾误填 `com.65tiankehan.sentinelmin`）、License MIT、Category Bots、SPT `~4.1.6`、Fika = Unknown、依赖 BigBrain `~1.5.0`、Cheat Warning 必勾 |
| 长文案 | Teaser（≤255）与 Description 全文落到 `docs/Forge-描述-0.1.25.md`，英文主 + 中文速览 |
| Forge 用 mod 包 | 从**已发布安装器内嵌 payload** 原样抠出，改名 `SENTINEL-MIN-0.1.25.zip`：166,346 B / `8F0B2491…60793`，内含 4 文件（dll 241,664 · pdb 78,988 · server dll 29,184 · package.json 187） |
| 三处可下载 | Release 资产、Dist 仓库树（`b69ed1e`，`*.zip` 被 `.gitignore` 挡，需 `git add -f`）、`gh-proxy.com` 镜像——`HEAD` 全 `200` / `166,346` |
| Dist README | 资产表、下载段（exe 与 zip 的区别）、校验示例、发布记录表四处同步 |

### 关键决策：为什么不重新编译一份给 Forge

本项目构建**非确定性**：同一源码连编两次，dll 尺寸不变（241,664 / 29,184）但字节不同。
若给 Forge 的是「新编译产物」，用户从 Forge 装的与我们 exe 装的就不是同一份字节，报错、版本、哈希永远对不上账。
所以 Forge 包一律从**已发布 exe 内嵌 payload** 抠，二者逐字节一致，只有打包层级不同。

### 待办

- VirusTotal 链接需本人在站点上传 zip 后回填（本地哈希已给，供核对上传的是同一份）。
- 服务端元数据 `License` 已改 MIT 但未替换已发布安装器，0.1.26 打包自然带上。
