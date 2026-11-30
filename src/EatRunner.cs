using System;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using HarmonyLib;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 食尸引导的执行器：按住交互键 -> 锁动作 + 进度条 -> 结算 -> 销毁尸体 -> 留血泊。
    ///
    /// 用 Update 驱动而不是协程：长按是「每帧检查还按着吗」，协程里每帧 yield null 也能做，
    /// 但取消分支多（松手/死亡/走远/尸体消失/Esc），Update + 显式 Stop() 更好保证解锁一定被执行。
    /// </summary>
    internal sealed class EatRunner : MonoBehaviour
    {
        private static EatRunner _host;

        /// <summary>上一次 Update 看到的 GameWorld；host 常驻后用它发现「换局」。</summary>
        private static object _lastWorld;

        /// <summary>进食前 MovementContext.RotationAction 的原值，解锁时必须还原。</summary>
        private static readonly AccessTools.FieldRef<MovementContext, Action<Player>> RotationActionRef =
            AccessTools.FieldRefAccess<MovementContext, Action<Player>>("RotationAction");

        private static Action<Player> _savedRotationAction;
        private static bool _rotationSaved;

        private Corpse _corpse;
        private GamePlayerOwner _owner;
        private Player _player;
        private ActiveHealthController _health;
        private MovementContext _mc;
        private Vector3 _corpsePosition;
        private Vector3 _playerAnchor;
        private Quaternion _corpseRotation;
        private float _elapsed;
        private float _duration;
        private int _chewIndex;
        private bool _channeling;

        /// <summary>4 口在硬直内的比例位置（0~1，前松后紧 = 越吃越急）。</summary>
        private static readonly float[] ChewPhases = { 0f, 0.285f, 0.545f, 0.785f };

        /// <summary>是否已经把动作交给了游戏原生的 PlantPlayerState（放置动作）。</summary>
        private bool _planted;

        /// <summary>Plant 的回调引用要自己握着，方便取消时对得上。</summary>
        private Action<bool> _plantCallback;

        /// <summary>
        /// 等待清理的「被重新变出来的已吃尸体」。尸体重建发生在 CreateCorpse 的 postfix 里，
        /// 那里不适合直接 Destroy（还在游戏自己的构造流程里），所以排队到下一帧由 Update 处理。
        /// </summary>
        private static readonly System.Collections.Generic.List<Corpse> PendingRemoval =
            new System.Collections.Generic.List<Corpse>();

        internal static bool IsBusy { get; private set; }

        /// <summary>把一具「已吃掉却又被重建」的尸体排进清理队列。</summary>
        internal static void ScheduleRemoval(Corpse corpse)
        {
            if (corpse == null)
            {
                return;
            }

            if (PendingRemoval.Count > 64)
            {
                PendingRemoval.RemoveAt(0);
            }

            PendingRemoval.Add(corpse);
        }

        private static void DrainPendingRemoval()
        {
            if (PendingRemoval.Count == 0)
            {
                return;
            }

            for (var i = 0; i < PendingRemoval.Count; i++)
            {
                var corpse = PendingRemoval[i];
                if (corpse == null)
                {
                    continue;
                }

                try
                {
                    Plugin.Print("[eat] an already-eaten corpse was recreated (a bot probably touched it), removing it again.");
                    RemoveCorpse(corpse);
                }
                catch (Exception ex)
                {
                    Plugin.Debug("[eat] removing the recreated corpse failed: " + ex.Message);
                }
            }

            PendingRemoval.Clear();
        }


        /// <summary>按下交互键时进入引导；松手即取消（尸体保留、无收益）。</summary>
        internal static void Begin(GamePlayerOwner owner, Corpse corpse)
        {
            if (IsBusy || corpse == null)
            {
                return;
            }

            var player = GamePlayerOwner.MyPlayer;
            if (player == null)
            {
                return;
            }

            EnsureHost();

            // 清掉上一次可能残留的输入锁，避免异常退出后把玩家冻在原地。
            try
            {
                GamePlayerOwner.SetIgnoreInputWithKeepResetLook(false);
            }
            catch
            {
                // ignore
            }

            try
            {
                _host.StartChannel(owner, corpse, player);
            }
            catch (Exception ex)
            {
                // 引导没能起起来时必须回滚，否则 IsBusy 永久 true 会让整个 mod 再也不出手。
                IsBusy = false;
                Plugin.Print("[eat] starting the eat channel failed: " + ex.Message);
            }
        }

        /// <summary>换局 / 退出时硬收尾：不管当前状态，一定把输入锁和 HUD 复位。</summary>
        internal static void ForceStop()
        {
            try
            {
                if (_host != null)
                {
                    if (_host._channeling)
                    {
                        _host.Stop(null);
                        Plugin.Debug("[eat] raid changed, channel closed.");
                    }

                    _host._channeling = false;
                }
            }
            catch
            {
                // ignore
            }

            IsBusy = false;

            try
            {
                GamePlayerOwner.SetIgnoreInputWithKeepResetLook(false);
            }
            catch
            {
                // ignore
            }
        }

        internal static void EnsureHost()
        {
            if (_host != null)
            {
                return;
            }

            var go = new GameObject("FleshEater_Runner");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            _host = go.AddComponent<EatRunner>();
        }

        private void StartChannel(GamePlayerOwner owner, Corpse corpse, Player player)
        {
            var mc = player.MovementContext;
            var health = player.ActiveHealthController;
            if (mc == null || health == null || !health.IsAlive)
            {
                return;
            }

            _corpse = corpse;
            _owner = owner;
            _player = player;
            _mc = mc;
            _health = health;
            _playerAnchor = player.Transform != null ? player.Transform.position : Vector3.zero;

            // 尸体的 transform 不一定等于「尸体在地上那一块」（池化对象可能挂在池根下），
            // 所以距离判定不用尸体坐标，只判玩家自己有没有走开（见 Step 里的 _playerAnchor）。
            _corpsePosition = corpse.transform.position;
            if (float.IsNaN(_corpsePosition.x) || _corpsePosition.sqrMagnitude < 0.0001f)
            {
                _corpsePosition = _playerAnchor;
            }

            _corpseRotation = corpse.transform.rotation;
            _elapsed = 0f;
            _duration = Mathf.Max(1f, Plugin.EatSeconds.Value);
            _chewIndex = 0;
            _channeling = true;
            IsBusy = true;

            try
            {
                Lock(mc, true);
                TryStartPlant(player);
                EatHud.Show(_owner, _duration);
                EatHud.Update(0f, _duration);
            }
            catch (Exception ex)
            {
                // Lock 之后只有 EatHud 是「可能抛」的：一旦它在这一步抛了，玩家已经被锁住、
                // 却看不到进度条。这里显式收尾，避免「冻住 + 无反馈」的最坏体验。
                Plugin.Print("[eat] eat channel failed during start, rolled back: " + ex.Message);
                Stop(null);
                return;
            }

            var hold = Plugin.RequireHold == null || Plugin.RequireHold.Value;
            Plugin.Debug(Loc.Format(hold ? "log.start.hold" : "log.start.tap", _duration) +
                         $" [{DescribeTier(corpse)} {corpse.PlayerProfileID}]");
        }

        private void Update()
        {
            // host 常驻（Plugin.Awake 里 EnsureHost 建的），任何时刻都能发现换局。
            // 换局时把可能残留的输入锁 / 保存的旋转委托清掉，不依赖「第一次暴血后才有的 watcher」。
            object world = null;
            try
            {
                world = Singleton<GameWorld>.Instance;
            }
            catch
            {
                // 主菜单没有 GameWorld
            }

            if (!ReferenceEquals(world, _lastWorld))
            {
                _lastWorld = world;

                if (_channeling)
                {
                    ForceStop();
                }
                else
                {
                    // 没在进食，也要清掉上一局可能残留的静态状态。
                    _savedRotationAction = null;
                    _rotationSaved = false;
                }
            }

            if (!_channeling)
            {
                // 不在进食时也要跑一遍「被重新变出来的尸体」清理队列：
                // bot 去摸已吃掉的尸体时，客户端会把它重建到 bot 脚下，这里立刻再清一次。
                DrainPendingRemoval();
                return;
            }

            try
            {
                Step();
            }
            catch (Exception ex)
            {
                Plugin.Print("[eat] eating threw, aborted: " + ex);
                Stop("error");
            }
        }

        private void Step()
        {
            if (_corpse == null || _player == null)
            {
                Stop("log.cancel.gone");
                return;
            }

            if (_health == null || !_health.IsAlive)
            {
                Stop("log.cancel.dead");
                return;
            }

            // 只判「玩家自己有没有走开」：尸体坐标来自骨架/池化对象，不能当可靠锚点。
            if (Vector3.Distance(_player.Transform.position, _playerAnchor) > Plugin.MaxDistance.Value)
            {
                Stop("log.cancel.move");
                return;
            }

            if (Plugin.AllowManualCancel.Value && Input.GetKeyDown(KeyCode.Escape))
            {
                Stop("log.cancel.escape");
                return;
            }

            // 按住才继续：留 0.25s 宽容期，避免刚按下时按键状态还没稳定就被判成松手。
            if (Plugin.RequireHold.Value && _elapsed > 0.25f && !HoldInput.IsHeld())
            {
                Stop("log.cancel.hold");
                return;
            }

            // 每帧重申锁，防止被其他状态机清掉。
            Lock(_mc, true);

            // 6 秒硬直要听见 4 口（用户 2026-11-25 定：3 口太少）。
            // 爽感包开着时逐口渐强、节奏前松后紧；关掉就固定音量、按比例时间点均匀落 4 口。
            if (_chewIndex < ChewPhases.Length && _elapsed >= ChewPhases[_chewIndex] * _duration)
            {
                var juice = Plugin.Juice == null || Plugin.Juice.Value;
                var volume = juice
                    ? Mathf.Lerp(0.55f, 0.9f, _chewIndex / (float)(ChewPhases.Length - 1))
                    : 0.75f;
                ChewAudio.PlayChew(_corpsePosition, volume);
                _chewIndex++;
            }

            _elapsed += Time.deltaTime;
            EatHud.Update(_elapsed, _duration);

            // 交给了原生 PlantPlayerState 时，以它的回调为准（它用 realtimeSinceStartup 计时）；
            // 这里只留 0.6s 兜底，防止回调被别的东西吞掉后永远不结算。
            var finishAt = _planted ? _duration + 0.6f : _duration;
            if (_elapsed >= finishAt)
            {
                Finish();
            }
        }

        private void Finish()
        {
            var corpse = _corpse;
            var tier = CorpseTierMap.Resolve(corpse);

            // 先记名：这一具从此算「已吃掉」，之后服务端/bot 让它重新出现时会被立刻再清掉，
            // 否则会看到尸体在摸它的 scav 脚底下冒出来。
            EatenRegistry.Mark(corpse);

            // 顺序有意为之：尸体先没、血先喷出来，玩家看到的是「一口下去人没了、地上炸开一摊血」，
            // 结算数值随后加（同一帧内完成，不会有延迟感）。
            RemoveCorpse(corpse);
            BloodPool.Burst(_corpsePosition, _corpseRotation, tier);

            // 爽感包：喷血粒子 + 镜头震一下 + 屏幕边缘闪红。瞬时特效，无内存累积。
            if (Plugin.Juice == null || Plugin.Juice.Value)
            {
                BloodPool.BurstParticles(_corpsePosition, tier);
                Juice.Shake(tier == CorpseTier.Boss ? 0.7f : 0.45f);
                Juice.RedFlash(tier == CorpseTier.Boss ? 0.5f : 0.35f);
            }

            ChewAudio.PlayGulp(_corpsePosition);
            Apply(_health, tier);

            Plugin.Print(Loc.Format("log.done", TierName(tier), EnergyOf(tier), HydrationOf(tier)));

            Stop(null);
        }

        /// <summary>收尾：无论走到哪条分支，解锁/HUD/IsBusy 都必须复位。</summary>
        private void Stop(string reason)
        {
            _channeling = false;
            IsBusy = false;

            CancelPlant();
            EatHud.Hide();

            // 静态输入开关无条件复位：玩家对象中途被销毁时 MovementContext 会是 Unity 假 null，
            // 不能把这个复位一起跳过，否则整局输入都被吃掉。
            try
            {
                GamePlayerOwner.SetIgnoreInputWithKeepResetLook(false);
            }
            catch
            {
                // ignore
            }

            if (_mc != null)
            {
                Lock(_mc, false);
            }

            _corpse = null;
            _owner = null;
            _player = null;
            _health = null;
            _mc = null;
            _elapsed = 0f;

            if (reason != null)
            {
                // 取消原因走字典（log.* 键），其它内部原因保持原文方便排查。
                Plugin.Print(reason.StartsWith("log.") ? Loc.Get(reason) : "[eat] cancelled: " + reason + ", corpse kept.");
            }
        }

        private void OnDestroy()
        {
            _channeling = false;
            IsBusy = false;
            CancelPlant();
            EatHud.Hide();

            try
            {
                GamePlayerOwner.SetIgnoreInputWithKeepResetLook(false);
            }
            catch
            {
                // ignore
            }

            // 即使 _mc 已被销毁（Unity 假 null），Lock 也会清掉静态保存的旋转委托，
            // 避免把上一局的委托还原到下一局的新玩家身上。
            Lock(_mc, false);
        }

        /// <summary>
        /// 借用游戏自己的「放置」动作：EFT.MovementState.Plant 会 OverrideState 到 PlantPlayerState，
        /// 角色因此做出塔科夫放东西/埋包时的蹲下动作，计时到点后回调 PlantAction(true)。
        /// 原生调用点见 InteractionContextHelper/CG_GetAvailableActions3（埋包）与 ClientRunddansController.Repair。
        /// 本方法失败不影响进食本身，只是少了动画。
        /// </summary>
        private void TryStartPlant(Player player)
        {
            try
            {
                if (!(player.CurrentState is IdlePlayerState))
                {
                    Plugin.Debug("[eat] not idle right now, skipping the native plant animation (harmless).");
                    return;
                }

                var state = player.CurrentManagedState;
                if (state == null)
                {
                    return;
                }

                _plantCallback = OnPlantFinished;
                state.Plant(true, false, _duration, _plantCallback);
                _planted = true;
                Plugin.Debug("[eat] took over the native PlantPlayerState (crouch/plant animation).");
            }
            catch (Exception ex)
            {
                _planted = false;
                _plantCallback = null;
                Plugin.Debug("[eat] native plant animation failed to start (harmless): " + ex.Message);
            }
        }

        private void OnPlantFinished(bool success)
        {
            _planted = false;
            _plantCallback = null;

            // PlantPlayerState 的计时到点会先回调、再由它自己 ExitOverridenState。
            if (!_channeling)
            {
                return;
            }

            if (success)
            {
                Finish();
            }
            else
            {
                Stop("log.cancel.swap");
            }
        }

        /// <summary>取消原生放置状态：PlantPlayerState.Cancel() 会回调 PlantAction(false) 并退出覆写状态。</summary>
        private void CancelPlant()
        {
            if (!_planted)
            {
                return;
            }

            _planted = false;
            _plantCallback = null;

            var mc = _mc;
            if (mc == null)
            {
                return;
            }

            try
            {
                var plantField = AccessTools.Field(typeof(MovementContext), "PlantState");
                var plantState = plantField?.GetValue(mc) as PlantPlayerState;
                if (plantState != null)
                {
                    var cancel = AccessTools.Method(typeof(PlantPlayerState), "Cancel");
                    if (cancel != null)
                    {
                        cancel.Invoke(plantState, null);
                        return;
                    }
                }

                // 兜底：手动清掉回调再退出覆写状态，避免残留的 PlantAction 在之后被触发。
                var actionField = AccessTools.Field(typeof(MovementContext), "PlantAction");
                if (actionField != null)
                {
                    actionField.SetValue(mc, null);
                }

                mc.ExitOverridenState();
            }
            catch (Exception ex)
            {
                Plugin.Debug("[eat] cancelling the plant animation failed: " + ex.Message);
            }
        }

        private static void Lock(MovementContext mc, bool locked)
        {
            if (mc == null)
            {
                // mc 已销毁（Unity 假 null）：解锁时没法把委托写回去，但必须清掉保存的引用，
                // 否则下一局 Lock(mc,true) 会看到 _rotationSaved 仍为 true，把上一局的委托
                // 还原到新玩家身上 → 视角/动作错乱。
                if (!locked)
                {
                    _savedRotationAction = null;
                    _rotationSaved = false;
                }

                return;
            }

            try
            {
                if (locked)
                {
                    if (!_rotationSaved)
                    {
                        _savedRotationAction = RotationActionRef(mc);
                        _rotationSaved = true;
                    }

                    // 主锁：GamePlayerOwner 的忽略输入开关会同时掐掉 TranslateAxes（移动）
                    // 与 CanTranslateCommand（开火/换弹/用药等）。全程序集只有 cutscene 与
                    // EState.Stop 会改回 false，进食窗口内不会被反制；每帧重申只是保险。
                    GamePlayerOwner.SetIgnoreInputWithKeepResetLook(true);

                    // MoveInputTranslator.TranslateAxes 会读这个字段，停得动移动（视角仍可转）。
                    mc.IsAxesIgnored = true;

                    // 下面两项本版并非有效锁（BlockFirearms 无人读取、EnableSprint 会被
                    // IdlePlayerState 每帧重写），只作为未来版本变化的保险。
                    mc.BlockFirearms = true;
                    mc.ToggleBlockInputPlayerRotation(true);
                    mc.EnableSprint(false);
                    return;
                }

                GamePlayerOwner.SetIgnoreInputWithKeepResetLook(false);
                mc.IsAxesIgnored = false;
                mc.BlockFirearms = false;

                // 还原进食前的旋转委托：直接写 DefaultRotationFunction 会踩到
                // ClimbState/VaultState/StationaryPlayerState 对同一字段的写入。
                if (_rotationSaved)
                {
                    RotationActionRef(mc) = _savedRotationAction;
                    _savedRotationAction = null;
                    _rotationSaved = false;
                }
                else
                {
                    mc.ToggleBlockInputPlayerRotation(false);
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[eat] locking the action failed: " + ex.Message);
            }
        }

        private static bool _warnedRestore;

        private static void Apply(ActiveHealthController health, CorpseTier tier)
        {
            if (!Compat.CanRestore)
            {
                if (!_warnedRestore)
                {
                    _warnedRestore = true;
                    Plugin.Print("[eat] ChangeEnergy/ChangeHydration unavailable on this EFT build; eating restores nothing.");
                }

                return;
            }

            try
            {
                health.ChangeEnergy(EnergyOf(tier));
                health.ChangeHydration(HydrationOf(tier));
            }
            catch (Exception ex)
            {
                Plugin.Print("[eat] payout failed: " + ex);
            }
        }

        private static float EnergyOf(CorpseTier tier)
        {
            switch (tier)
            {
                case CorpseTier.Boss:
                    return Plugin.BossEnergy.Value;
                case CorpseTier.Pmc:
                    return Plugin.PmcEnergy.Value;
                default:
                    return Plugin.ScavEnergy.Value;
            }
        }

        private static float HydrationOf(CorpseTier tier)
        {
            switch (tier)
            {
                case CorpseTier.Boss:
                    return Plugin.BossHydration.Value;
                case CorpseTier.Pmc:
                    return Plugin.PmcHydration.Value;
                default:
                    return Plugin.ScavHydration.Value;
            }
        }

        private static string TierName(CorpseTier tier)
        {
            switch (tier)
            {
                case CorpseTier.Boss:
                    return Loc.Get("tier.boss");
                case CorpseTier.Pmc:
                    return Loc.Get("tier.pmc");
                default:
                    return Loc.Get("tier.scav");
            }
        }

        private static string DescribeTier(Corpse corpse)
        {
            var role = CorpseTierMap.TryGetRole(corpse);
            return role.HasValue ? role.Value.ToString() : "unknown";
        }

        private static void RemoveCorpse(Corpse corpse)
        {
            if (corpse == null)
            {
                return;
            }

            // 先把布娃娃停住、再回收。少了这一步，别的 mod（比如 Smoothie 的动画更新、
            // ORBIT 的搜刮流程）还握着这具尸体的骨架引用，回收时就会抛
            // KeyNotFoundException: 'Body' —— 实测在日志里出现过。
            try
            {
                var observed = corpse as ObservedCorpse;
                if (observed != null)
                {
                    observed.ForceStill();
                }

                if (corpse.Ragdoll != null)
                {
                    corpse.Ragdoll.ForceStopRigidBody();
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[eat] freezing the ragdoll failed (continuing cleanup): " + ex.Message);
            }

            var gameWorld = Singleton<GameWorld>.Instance;
            try
            {
                if (gameWorld != null)
                {
                    var observed = corpse as ObservedCorpse;
                    if (observed != null)
                    {
                        // 字典键是 Equipment.Id.GetHashCode()（ApplyDeath 与 LootItem.GetNetId
                        // 同源），GetNetId() 正好是同一个 hash，别「优化」成别的 id。
                        gameWorld.ObservedPlayersCorpses.Remove(observed.GetNetId());
                    }

                    gameWorld.DestroyLoot(corpse);

                    // 关键：DestroyLoot 末尾的 Kill() 只是把尸体 GameObject 收回 AssetPool，
                    // 并不销毁子物体——布娃娃骨骼、战利品容器(ContainerCollectionView)还挂在上面。
                    // 池化对象下次被「新尸体」复用时，旧战利品/旧身体就会串到新尸体上（"搜 A 的尸体
                    // 结果出 B 的物资"），bot 也还能搜到那个没清干净的旧容器（"尸体还搜得到"）。
                    // 这是 SPTCorpseCleaner 验证过的做法：Kill 之后必须 SetActive(false) + 销毁全部子物体。
                    try { corpse.gameObject.SetActive(false); } catch { }
                    try
                    {
                        var t = corpse.transform;
                        for (var i = t.childCount - 1; i >= 0; i--)
                        {
                            UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
                        }
                    }
                    catch { }

                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Print("[eat] GameWorld.DestroyLoot failed, falling back to Destroy: " + ex.Message);
            }

            Destroy(corpse.gameObject);
        }
    }
}
