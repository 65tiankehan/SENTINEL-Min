# Forge Description 原文 · 0.1.25

粘到 Forge「Create Mod → Description」字段的整段 Markdown。英文为主（Forge 是英文站），末尾给一段中文速览。

---

## 原文（从这里开始复制）

```markdown
SENTINEL MIN is a compact, offline PvE panel for SPT 4.1.6. Press **F7** in raid: guards, one-click supplies, vanilla-only repair buffs, three bullet effects. No injection, no memory editing, no network. Everything runs inside your own BepInEx plugin and SPT server module.

## Guards that actually shoot back

Not static bodyguards — a decision loop that re-reads the situation every second: own HP and ammo, your position, visible enemies and their firing lines.

- **Follow** — V formation, three slots, closes gaps, sprints to catch up.
- **Fight** — fires on sight, re-aims when the line crosses you.
- **Self-care** — bandages bleeds, splints blacked limbs, injects when hurt.
- **Take cover** — suppressed guards move to cover instead of standing still.
- **No friendly fire** — alliance checks use the game's own squad relations.

Panel switches: enable, count (1–4), follow distance, combat aggression. Requires **DrakiaXYZ-BigBrain 1.5.0+** — without it guards spawn but stand still.

## Items: five sub-tabs, one screen each

| Sub-tab | Contents |
|---|---|
| Medical (6) | IFAC, Grizzly, Propital, Adrenaline, Splint, MULE |
| Food (4) | Bottled water 0.6L, Aquamari, Ration crackers, Tushonka |
| Ammo (4) | 5.45×39 BS, 5.56×45 M855A1, 7.62×39 BP, 9×19 AP 6.3 — grouped by weapon family, **1 stack = 120 rounds** |
| Grenades (4) | F-1, M67, VOG-25, RDG-2B |
| Valuables (4) | Physical bitcoin, Graphics card, Rolers, LEDX |

Pick ×1/×2/×3 per row, press **Grant to inventory** once. Only checked items are granted and existing items are never overwritten.

## Bullet effect: three exclusive modes

| Mode | Effect |
|---|---|
| Normal (default) | Nothing changes, vanilla ballistics |
| Shockwave | Within 7 m on hit: knockback plus 18–70 blunt damage scaled by distance; never hurts you or your squad |
| Lifesteal | Heals per effective hit, **capped at 18 HP per shot**, skipped at full HP |

Only rounds **you** fire are affected. Enemies, grenades and the environment are untouched.

## Repair: the game's own buffs, pre-filled

Three intensities (8% / 12% / 15%) where the value comes from the game's own repair logic, not a new number:

- weapon spread or jam protection (pick one)
- armor damage reduction (vest and plates)
- optional fill-to-100% durability for gun and armor
- **Apply** writes it to what you are wearing; **Clear** removes it

Raid only: hideout and stash are untouched, the panel says so.

## Settings

Language (中文 / English / 日本語 / Русский), click SFX toggle (panel clicks and bullet-mode switches), and an optional local-only diagnostic log for "clicked but nothing happened" — writes `min.log` on your disk, uploads nothing.

## Requirements

- EFT 0.16.9.x
- SPT **4.1.6** (client and server must match)
- BepInEx 5.4.23.x
- DrakiaXYZ-BigBrain 1.5.0+ (guards)
- Windows x64, offline PvE

## Install

Run `SENTINEL-MIN-Setup.exe`, or drop the archive into your game root. Two paths only:

```
BepInEx/plugins/SENTINEL.Min/SENTINEL.Min.dll
SPT_Runtime/user/mods/SENTINEL.Min.Server/SENTINEL.Min.Server.dll
```

Uninstall removes those two folders and leaves `BepInEx/config/SENTINEL-Min.json` intact.

## Compatibility

- Full **SENTINEL** (F8) can be installed alongside — different hotkeys, different config files.
- **Fika: unknown** — designed for solo/offline PvE, not tested under Fika.
- Everything is client-side plus a server module that only answers "grant this to my inventory". No economy, spawn or quest tables are modified.

## Changelog

### 0.1.25
- Installer in 简体中文 / English / Русский with auto-detect and a title-bar switch
- Fixed shockwave damage (truncated overlap buffer, then a null `Shot` in `DamageInfo`)
- Fixed 1px seams in segmented controls (non-integer 9-slice widths)
- SFX for the bullet-mode switch

### 0.1.24
- Player tab split into five sub-tabs (Medical / Food / Ammo / Grenades / Valuables)
- Food and grenade categories added
- Bullet effect card added

### 0.1.16
- First public release

## Languages

Panel UI: 中文 / English / 日本語 / Русский. Installer: 简体中文 / English / Русский. Community and update channel: KOOK (Chinese), see the release page.

## Credits

SPT team for the server, DrakiaXYZ for BigBrain, BepInEx for the loader.

Source (MIT): https://github.com/65tiankehan/SENTINEL-Min

---

**中文速览**：F7 打开的单机面板。保镖会跟随、开火、躲掩体、自己包扎；玩家页五个子页签一键发物资（医疗/食品/弹药/手雷/贵重）；子弹模式三档只作用于你打的子弹；维修写的是游戏原版附魔。需要 SPT 4.1.6、BepInEx 5.4.23.x、BigBrain 1.5.0+。纯本地离线，不改存档与经济。
```

## 结束

填表时注意两点：

1. Description 里出现的版本号与哈希要跟版本页一致；
2. 别把「Fika: unknown」删掉——填 Compatible 属于替别人担保，测试过再改。
