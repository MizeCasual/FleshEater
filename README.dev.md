# FleshEater —— SPT 食尸 Mod v1.0

在尸体上增加「食尸」互动：锁住动作进食数秒，按死者阵营（Scav / PMC / Boss）回复不同能量与水分，
吃完后尸体彻底消失（走 `GameWorld.DestroyLoot`，比直接 Destroy 干净、真正释放内存），原地炸开一大摊血泊（主池直径约 3 米，周围再洒 4~6 滩散点血）。

适配：SPT 4.1.6 / EFT 1.0 客户端（BepInEx 5.4.23.5）。

## 安装

```bash
bash tools/deploy.sh                 # 默认装到 C:/baidunetdiskdownload/TAKEFU
bash tools/deploy.sh "D:/其它/EFT"    # 或指定游戏根目录
```

产物：`<游戏根>/BepInEx/plugins/FleshEater/FleshEater.dll`。启动游戏后看
`BepInEx/LogOutput.log` 里是否出现 `FleshEater 1.0.0 已加载`。

## 玩法

1. 打死一个 AI（Scav 即可）。
2. 准星对准尸体 —— 互动列表里除了「搜刮」会多出「食尸（长按）」。
3. 用鼠标滚轮把选中项切到「食尸（长按）」，**按住**交互键（默认 `F`）不放。
   （尸体搜空后「食尸」会自动成为唯一可选项；想让交互键直接吃，打开 `1.General/PreferEatFirst`。）
4. 角色进入 6 秒引导（设计稿由 9s 调优而来）：不能移动、不能开火，镜头仍可转；
   屏幕下方出现进度条 + 剩余秒数，伴随咀嚼音。
5. 进度走满：**尸体瞬间消失**，原地（尸体 x/z，射线贴地）平铺一大摊**溅射形状**的血（绕 y 轴随机转），
   同时能量/水分上涨 + 吞咽声。

进度条按「游戏原生优先」三级回退，模板都取自塔科夫自己的放置/使用动作：

1. `EFT.UI.EventStatePanel`（战局 HUD 上那条动作进度条 + 剩余 `MM:SS.d`）。原生用法见
   `EFT.ClientRunddansController.Repair`：`GameUI.Instance.EventStatePanel.StartAction("Repairing generator {0:F1}", duration)`。
   `StartAction` 只驱动 `_actionImage.fillAmount`，秒数由面板自己的 `Co_Countdown`
   用 `"{0} {1:D2}:{2:D2}.{3:D1} "` 格式化 `_text` 得到 —— 所以 mod 先把 `dateTime` 设成
   「现在 + 时长」，再 `Show(label, true)`，最后 `StartAction(label, duration)`。
2. `GamePlayerOwner.ShowObjectivesPanel(text, duration)` → `EFT.UI.BattleUIPanelExtraction.Show`：
   塔科夫「放置/安装」目标（绊线、信标）用的那条倒计时文本，模板带 `{0:F1}`，
   原生调用点见 `InteractionContextHelper/CG_GetAvailableActions7`。
   同一条链里游戏还会调 `Player.CurrentManagedState.Plant(...)` 播放放置动作。
3. 前两条都拿不到时才退回自建 UGUI 进度条。

**默认 `HudMode=Own`：自己造一份 `EventStatePanel`**，完全不读 `GameUI.EventStatePanel`，也不 Instantiate 游戏 prefab
（已确证该 prefab 只内嵌在 `Assets/Scenes/UI/GameUIScene.unity`，没有运行时 resource key 可取）。
做法是 `AddComponent<EventStatePanel>()` + 手工填序列化引用（`_baseImage/_actionImage/_glowImage/_label/_infoPanel/UI`，
`_label` 必须是 `CustomTextMeshProUGUI`，`UI` 塞 `new UIParent()`），层级与锚点照原生实测值搭。
完整证据见 [notes/panel_selfbuild.md](notes/panel_selfbuild.md)；构建或调用失败会自动退化到 `Native`，再退化到自建条。

`EventStatePanel` 的 `Native` 路径并且**不是只探一次**：换局（`GameWorld` 实例变化）会重置缓存，
HUD 还没建好时按 1s→2s→4s→8s→10s 退避重试，面板被销毁（Unity 假 null）也会自动重新获取，
所以正常战局里日志应当是 `[hud] 使用游戏原生动作进度条 EventStatePanel（进度条 + 剩余 MM:SS.d）`。

进食同时会借用游戏自己的放置动作：`Player.CurrentManagedState.Plant(true, false, duration, cb)`
→ `MovementContext.OverrideState(PlantState)`，角色蹲下做出塔科夫埋包/放东西的动画，
计时到点由 `PlantPlayerState` 回调；中途松手走 `PlantPlayerState.Cancel()`
（内部 `PlantAction(false)` + `ExitOverridenState()`），状态不会被卡住。

引导中**松开交互键即中断**（尸体保留、不结算）；按 `Esc` 也能取消；被打死则直接中断。
不想按住就把 `1.General/RequireHold` 关掉：按一下自动吃完，进度条照旧显示。

## 结算（可在 BepInEx 配置里改）

| 死者 | 能量 | 水分 | 判定依据 |
| --- | --- | --- | --- |
| Scav | +40 | +15 | 非 PMC、非 Boss 的 `WildSpawnType` |
| PMC | +60 | +25 | `WildSpawnTypeExtension.IsPmcBot` |
| Boss | +80 | +40 | `WildSpawnTypeExtension.IsBoss` |

尸体对象本身不携带 AI 标签，mod 在「尸体生成」的两个入口
（`Player.CreateCorpse()` 与 `ObservedPlayerHealthController.CreateCorpse`）Postfix 抓取
`Profile.Info.Settings.Role`，用 `ConditionalWeakTable` 挂在 Corpse 实例上。
抓不到标签时按阵营兜底：Usec/Bear → PMC，其余 → Scav。

## 文案与语言（i18n）

界面文字全部走字典表 `src/Loc.cs`（`Dictionary<string,string>`，中文/英文两份），
加一门语言只需要再塞一份表 + 一个 `UiLang` 成员：

- `1.General/Language` = `Auto`（默认，跟系统语言：中文系统→中文，其它→英文）/ `Chinese` / `English`。
- 互动按钮：中文 `食尸（长按）`、英文 `Eat (hold)`；关掉 `RequireHold` 后变成 `食尸` / `Eat`。
- 进度条文字、完成/中断日志都取自同一份表（键名 `action.*` / `hud.*` / `log.*` / `tier.*`）。
- `1.General/ActionLabel` 留空 = 用字典；填了就用填的（玩家想叫「啃尸体」也行）。

## 配置项（`BepInEx/config/com.casual.flesheater.cfg`）

| 段 | 键 | 默认 | 说明 |
| --- | --- | --- | --- |
| 1.General | Enabled | true | 总开关 |
| 1.General | ActionLabel | 食尸 | 按钮文本；字体缺字时改成 `Devour` |
| 1.General | EatSeconds | 6 | 引导秒数（按住交互键多久才算吃完） |
| 1.General | MaxDistance | 2.5 | 进食中允许的位移上限（米） |
| 1.General | AllowZombieCorpse | false | 是否允许吃丧尸尸体 |
| 1.General | RequireHold | true | 按住式引导：松手即中断；false = 按一下自动吃完 |
| 1.General | AllowManualCancel | true | 是否允许 Esc 取消 |
| 1.General | PreferEatFirst | false | 把「食尸」排到互动列表第一位（按交互键直接吃） |
| 2.Balance | Scav/Pmc/Boss Energy/Hydration | 40/15、60/25、80/40 | 结算数值 |
| 3.Visual | BloodScale | 1 | 血泊尺寸倍率（基准主池直径 3 米，散点血按 0.18~0.42 倍铺开） |
| 3.Visual | BloodLifetime | 0 | 血泊存活秒数，0 = 整局保留 |
| 3.Visual | UseGameBloodTexture | true | 优先用游戏原版血贴图绘制血泊 |
| 3.Visual | BloodTextureName | （空） | 强制指定血贴图资源名，留空=自动挑 |
| 3.Visual | BloodTint | 白 | 血泊颜色乘算 |
| 3.Visual | BloodUvMode | Auto | 血贴图取 UV：`Auto` 自动找整块血斑 / `Random` 图集随机切格 / `Full` 整图铺 |
| 3.Visual | HudMode | Native | 进度条来源：`Native` 直接用战局 HUD 的 EventStatePanel（推荐）；`Own` 自造一份（实验，需原版 sprite）；`Self` 自建简易条 |
| 4.Debug | VerboseLog | false | 输出标签映射等调试日志 |
| 4.Debug | SynthFallback | false | 拿不到原版咀嚼/完成音时是否退回程序合成音。默认关：宁可安静，也不要听感不对的声音 |

## 实现要点

- **互动注入**：Postfix `EFT.InteractionContextHelper.GetAvailableActions(GamePlayerOwner, LootItem)`，
  给 `AvailableInteractionState.Actions` 追加一个 `InteractionAction`；游戏对丧尸尸体直接返回 null，
  这种情况下 mod 自建 state 保证面板仍渲染。
- **动作锁**：`GamePlayerOwner.SetIgnoreInputWithKeepResetLook(true)` 同时掐掉 `TranslateAxes`（移动）
  与 `CanTranslateCommand`（开火/换弹/用药），再叠加 `MovementContext.BlockFirearms` +
  `ToggleBlockInputPlayerRotation(true)`；协程每帧重申，防止被状态机复位。
- **尸体清理**：`GameWorld.DestroyLoot(corpse)` → `LootItem.Kill()` → `AssetPoolObject.ReturnToPool`，
  尸体回到对象池并从 `LootItems` / `LootList` / `AllLoot` / `ObservedPlayersCorpses` 摘除。
- **血泊贴图**：优先用**游戏原版血贴图**，取值优先级：
  1. 场景里已加载的 `StaticDeferredDecal`（`Blood_Decal_D` / `Blood_decal_*_LOD0` / `decal_Blood_*` 这类图集），
     取其 `Tex` + `GetUVStartEnd()` 的图集格子，把格子映射到网格 UV 上采样（不裁图、不产生新贴图）；
     取不到合法格子（整图当一张用）的贴花直接跳过，避免把整张图集铺到地上变成网格。
  2. `TextureDecalsPainter.GetTextureByType(EDecalTextureType.Blood)`（游戏自己的血迹画笔血图）。
  3. 名字含 `blood` 的已加载 `Texture2D` → 名字含 `blood` 的 `Material` 主贴图。
  4. 都没有 → 进程内程序化血斑贴图（256²，带 mipmap）。
  血贴花是**战局运行时才注册**的，所以取图带退避重试（1.5s → 4.5s → … → 60s），换局自动重置；
  贴图被 `UnloadUnusedAssets` 回收后会自动重新找。
- **血泊规模**：主池基准直径 **3 米**（`BloodScale` 是倍率），另有 4~6 滩随机角度、半径 1.05~2.45 米的散点血
  （尺寸 0.18~0.42 倍、随机拉伸 0.9~1.5），把「一整具人被吃掉」的量感铺开。Boss 全部 ×1.3。
- **血泊形状（方案 A）**：网格 = 不规则血核（64 段轮廓）+ 10–15 根放射尖刺 + 14–21 颗飞溅小血滴，
  全铺在 XZ 平面、法线朝上，`Quaternion.FromToRotation(up, hit.normal)` 贴地后再乘随机 yaw；
  共 6 种随机变体（`SplatterVariants`），同一个 (UV 格子, 变体) 只建一份网格。
- **血泊开销**：贴图/材质全局共享，网格按「图集格子 + 贴图尺寸 + 变体」缓存并内缩半纹素防渗色；
  每具尸体只多一个 `MeshRenderer`（约 400 顶点，能进动态合批），不占额外贴图内存、不参与物理、不放光源。
  血泊挂在 `FleshEater_BloodRoot` 下，`BloodLifetime=0` 时由看护组件在**换局/退回主菜单**时统一清理。

## 已知边界（v1.0 不含）

- 食物中毒概率、耐力/力量/抗压 buff（设计稿 v0.4 的「猎手饱足」）尚未接入。
- 解剖/肉块分支、屠夫商人、任务线属于 M2/M3。
- 中文按钮文本依赖 TMP 字体回退；若显示方块，把 `ActionLabel` 改成英文。
- **音效来源**：优先用**游戏原版音频片段**——EFT 1.0 没有 `PlayEat()` 这种 API，进食音和走路/装备音同一套机制：
  `BaseSoundPlayer.MainSounds` / `AdditionalSounds` 里的 `SoundElement{ EventName, SoundClips[] }`，
  动画事件发 `SoundEventHandler("SndXxx")` 时按 `EventName` 找元素再播。我们在进局后扫一次已加载的
  `BaseSoundPlayer` 音表 + `AudioClip` 名字，按 `chew/eat/drink/gulp/swallow/bite/crunch/slurp/sip`
  挑出吃喝类片段自己播；一条都没挑到才退回合成音。日志会打印用了哪些片段，或打印音表名字样本供调关键词。
- 原版血贴图是从「当前场景已加载」的资源里挑的：不同地图加载的血图不同，血泊外观可能有差异；
  打开 `4.Debug/VerboseLog` 可看到候选列表，用 `3.Visual/BloodTextureName` 固定某一张。

## 版本适配（SPT 4.x）

当前适配坐标：

| 层 | 版本 |
|---|---|
| 游戏 | EFT 1.0（`Assembly-CSharp.dll` 为唯一真源） |
| 服务端 | SPT 4.1.6 |
| 加载器 | BepInEx 5.4.23.5（Mono） |
| 目标框架 | netstandard2.1 |

做法跟 PEAK 系列（`EftCompat` / `ApiCompat`）一致：**不靠版本号猜，靠启动探测 + 降级**。

`src/Compat.cs` 在 `Awake` 里（`harmony.PatchAll` 之前）只读反射点一遍关键 API，把结果写进
`BepInEx/LogOutput.log`：

```
[compat] ===== FleshEater API 探测 =====
[compat] game build   : 1.0.x (6000.x.x) / spt client: 4.1.6.0
[compat] interact     : ok
[compat] classify     : ok
[compat] restore      : ok
[compat] corpse-away  : ok
[compat] progress-bar : ok
[compat] blood        : ok
[compat] sound        : ok
```

缺项时的降级行为（绝不抛异常、绝不阻断加载）：

| 探测项 | 缺了会怎样 |
|---|---|
| `interact`（`InteractionContextHelper.GetAvailableActions(GamePlayerOwner, LootItem)`） | 食尸选项不出现，日志打「严重：…」 |
| `classify`（`Player.CreateCorpse` / `ProfileSettings.Role`） | 按阵营兜底：Usec/Bear=PMC，其余=Scav |
| `restore`（`ChangeEnergy`/`ChangeHydration`） | 吃下去不回能量，日志打警告 |
| `corpse-away`（`GameWorld.DestroyLoot(IKillable)`） | 尸体不消失，其余照常 |
| `progress-bar`（`GameUI.EventStatePanel` + `StartAction`） | 进度条退回自建 UGUI 条 |
| `blood` / `sound` | 不出血 / 不出声（不报错） |

换新 SPT 时的检查顺序：先看日志里 `[compat]` 表有没有 MISSING；有就按上表定位到具体 API，
再用 `tools/DumpTypes` 对新版 `Assembly-CSharp.dll` 重新核对签名（例：
`DumpTypes.dll <asm> il "EFT.InteractionContextHelper" GetAvailableActions`）。

服务端侧的 mod（带 `SPTarkov.*` 引用的）另有一步：编译产物会把引用写死成
`SPTarkov.Server.Core, Version=4.1.6.0`，换 4.1.5 之类的小版本会被模组加载器整包拒绝。
用 `Loosen-RefVersion.ps1` 把引用版本改成 `0.0.0.0`（.NET 里表示「任何版本」），
缺失的方法交给运行时探测降级——这是 PEAK Loadout 已经在用的做法。

## 开发

```bash
C:/Users/Obito/dotnet-sdk/dotnet.exe build -c Release      # 编译
C:/Users/Obito/dotnet-sdk/dotnet.exe build -c Release -p:GameDir="D:/EFT"   # 换游戏目录
```

反射/IL 侦察工具在 `tools/DumpTypes`（Mono.Cecil），用来核对游戏侧签名：

```bash
dotnet tools/DumpTypes/bin/Release/net10.0/DumpTypes.dll \
  "C:/baidunetdiskdownload/TAKEFU/EscapeFromTarkov_Data/Managed/Assembly-CSharp.dll" \
  dump "EFT.Interactive.Corpse"
```
