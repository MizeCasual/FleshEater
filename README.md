# FleshEater · v1.0.2

**塔科夫食尸鬼**

**Casual — 1471508731@qq.com**

---

## English

You killed a bot. The body is right there. Search it, then eat it.

Corpses gain one extra interaction: **Eat (hold)**. Six seconds on the interact key and the body is gone — a pool of blood, and your energy bar going up.

### Play

1. Aim at a corpse, scroll to **Eat (hold)** — it becomes the default once the corpse is empty, no search needed.
2. Hold the interact key. The game's own progress bar and countdown appear.
3. Four bites over six seconds. Then: body gone, blood bursts, particles fly, camera shakes, quest-complete sting.

Release early and nothing happens — the corpse stays.

### Values

| Corpse | Energy | Hydration |
| --- | --- | --- |
| Scav | +30 | +15 |
| PMC (Usec / Bear) | +40 | +25 |
| Boss | +50 | +40 |

Boss is detected through `WildSpawnType.IsBoss`; if the tag is missing it falls back to the corpse's side. Channel time is 6 seconds.

### Install

- **Mod manager**: drop the zip in.
- **Manual**: extract into the game root — `BepInEx/plugins/FleshEater/`.
- Requires BepInEx 5.4.x (bundled with SPT).

### Config

`BepInEx/config/com.casual.flesheater.cfg`

| Key | Default | |
| --- | --- | --- |
| `1.General/EatSeconds` | 6 | channel time (1–30) |
| `1.General/RequireHold` | true | false = single press |
| `1.General/MaxDistance` | 2.5 | interrupt distance (m) |
| `1.General/AllowZombieCorpse` | false | allow eating infected |
| `2.Balance/*` | 30/15, 40/25, 50/40 | table above |
| `3.Visual/BloodScale` | 1 | blood pool scale |
| `3.Visual/Juice` | true | particles, shake, vignette, accelerating bites |
| `3.Visual/HudMode` | Native | use the game's own progress bar |

### Environment

EFT 1.0 / SPT 4.1.x / BepInEx 5.4.23.5. Every EFT API used is probed at startup; a missing one degrades gracefully and is reported in the `[compat]` lines of `BepInEx/LogOutput.log`, so a minor game update won't brick the mod.

Audio ships inside the DLL (taken from the game, no external files). Blood defaults to the game's own decal textures, falling back to an embedded procedural spatter. Force procedural with `3.Visual/UseGameBloodTexture = false`.

---

## 中文

被 AI 打死，尸体就躺在脚边——搜完枪，顺手把它吃掉。

尸体上多一条「**食尸（长按）**」：按住交互键 6 秒，人没了，原地炸开一摊血，能量和水分跟着涨。蹲点阴你的 Scav 尤其解气：不用埋不用烧，吃干净，地上也不留人形。

### 玩

1. 准心对着尸体，滚轮切到「食尸（长按）」（搜空了它就是默认项，不用先搜）
2. **按住交互键**，底部出现游戏原生进度条 + 剩余秒数
3. 6 秒内 4 口咀嚼（原版干粮/瓶装/果汁音，越吃越急），第 6 秒：尸体消失 → 炸血 + 喷血粒子 + 震屏红晕 → 任务完成音
4. 松手就断，尸体留着，什么也不给

### 数值

| 尸体 | 能量 | 水分 |
| --- | --- | --- |
| Scav | +30 | +15 |
| PMC（Usec / Bear） | +40 | +25 |
| Boss | +50 | +40 |

Boss 判定走 `WildSpawnType`（`IsBoss`），读不到标签按阵营兜底。硬直 6 秒。

### 装

- **Mod 管理器**：把 zip 拖进去，直接装（包结构 `BepInEx/plugins/FleshEater/`）
- **手动**：解压覆盖到游戏根目录
- 需要 BepInEx 5.4.x（SPT 自带）

### 调

`BepInEx/config/com.casual.flesheater.cfg`

| 键 | 默认 | |
| --- | --- | --- |
| `1.General/EatSeconds` | 6 | 硬直秒数（1–30） |
| `1.General/RequireHold` | true | false = 按一下自动吃完 |
| `1.General/MaxDistance` | 2.5 | 走远就中断（米） |
| `1.General/AllowZombieCorpse` | false | 允许吃丧尸 |
| `2.Balance/*` | 30/15、40/25、50/40 | 上面那张表 |
| `3.Visual/BloodScale` | 1 | 血泊倍率（主池基准 3 米） |
| `3.Visual/Juice` | true | 爽感包：喷血粒子 + 震屏 + 红晕 + 咀嚼渐强 |
| `3.Visual/HudMode` | Native | Native 用游戏原生进度条 |

### 环境

EFT 1.0 / SPT 4.1.6 / BepInEx 5.4.23.5。启动时自动探测用到的 EFT API，缺项降级并写进 `BepInEx/LogOutput.log` 的 `[compat]` 行，不会因为换了小版本就起不来。

音效已内置（取自游戏本体、随 mod 打包，不吃外部文件）；血泊默认用**游戏原版血贴图**，拿不到时退回内置程序化血斑。想强制用程序化就把 `3.Visual/UseGameBloodTexture` 改成 `false`。

### 更新日志 / Changelog

- **1.0.2** — fixed sound disappearing after a raid: clips and the audio bus are re-created per raid, with retry. / 修「打完一局后没有音效」：换局重建被回收的音频与总线，失败自动重试。
- **1.0.1** — full bilingual UI and logs (`1.General/Language`). / 界面与日志全量中英双语。
- **1.0.0** — first release. / 首发。
