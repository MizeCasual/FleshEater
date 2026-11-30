using System;
using EFT;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 互动注入：尸体原本只有「搜刮」等动作，这里追加一条「食尸」。
    /// </summary>
    [HarmonyPatch(typeof(InteractionContextHelper), "GetAvailableActions",
        new[] { typeof(GamePlayerOwner), typeof(LootItem) })]
    internal static class Patch_GetAvailableActions
    {
        private static Corpse _cachedCorpse;
        private static GamePlayerOwner _cachedOwner;
        private static InteractionAction _cachedAction;

        [HarmonyPostfix]
        private static void Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)
        {
            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
            {
                return;
            }

            if (!Compat.CanInteract)
            {
                return;
            }

            var corpse = lootItem as Corpse;
            if (corpse == null)
            {
                return;
            }

            if (corpse.IsZombieCorpse && !Plugin.AllowZombieCorpse.Value)
            {
                return;
            }

            // 已经被吃掉的尸体（服务端还没清、偶尔会被重建出来）：绝不再给它「食尸」选项。
            if (EatenRegistry.IsEaten(corpse))
            {
                return;
            }

            if (EatRunner.IsBusy)
            {
                return;
            }

            if (owner == null || GamePlayerOwner.MyPlayer == null)
            {
                return;
            }

            // 游戏对丧尸尸体直接返回 null，这里补一个状态对象，让互动面板仍能渲染我们的按钮。
            var state = __result;
            var createdState = false;
            if (state == null)
            {
                state = new AvailableInteractionState();
                createdState = true;
                __result = state;
            }

            if (state.Actions == null)
            {
                return;
            }

            var action = GetOrCreateAction(owner, corpse);
            if (!state.Actions.Contains(action))
            {
                if (Plugin.PreferEatFirst.Value)
                {
                    // 排到第一位：InitSelected 取的是 Actions 里第一个 !Disabled 的项。
                    state.Actions.Insert(0, action);
                }
                else
                {
                    // 默认排最后：尸体还有东西可搜时，交互键仍然走搜刮，避免误删战利品。
                    // 尸体被搜空后游戏不会再给别的动作，这里就自然成为唯一可选项 + 默认选中。
                    state.Actions.Add(action);
                }
            }

            if (createdState)
            {
                // 游戏对丧尸尸体直接返回 null、没有走过 InitSelected，这里先兜一个默认值；
                // 其余情况调用方随后会跑 InitSelected()，它会用「第一个 !Disabled」覆盖本字段。
                state.SelectedAction = state.Actions[0];
            }
        }

        private static InteractionAction GetOrCreateAction(GamePlayerOwner owner, Corpse corpse)
        {
            if (_cachedAction != null && _cachedCorpse == corpse && _cachedOwner == owner)
            {
                return _cachedAction;
            }

            var action = new InteractionAction
            {
                Name = Plugin.ActionText,
                Disabled = false,
                TargetName = null,
            };

            action.Action = () => EatRunner.Begin(owner, corpse);

            _cachedCorpse = corpse;
            _cachedOwner = owner;
            _cachedAction = action;
            return action;
        }
    }

    /// <summary>
    /// 尸体创建时抓取来源单位的 AI 标签（WildSpawnType），供食尸结算使用。
    /// </summary>
    internal static class Patch_CorpseCreation
    {
        [HarmonyPatch(typeof(Player), "CreateCorpse", new Type[0])]
        [HarmonyPostfix]
        private static void PlayerCorpsePostfix(Player __instance, Corpse __result)
        {
            if (!Compat.CanClassify || __instance == null || __result == null)
            {
                return;
            }

            CorpseTierMap.Record(__result, TryRole(__instance.Profile));

            // 已经吃掉的尸体又被创建出来了：排进清理队列，下一帧再清。
            if (EatenRegistry.IsEaten(__result))
            {
                EatRunner.ScheduleRemoval(__result);
            }
        }

        [HarmonyPatch(typeof(ObservedPlayerHealthController), "CreateCorpse",
            new[] { typeof(Vector3), typeof(bool) })]
        [HarmonyPostfix]
        private static void ObservedCorpsePostfix(ObservedPlayerHealthController __instance, ObservedCorpse __result)
        {
            if (__instance == null || __result == null)
            {
                return;
            }

            try
            {
                var view = ObservedPlayerRef(__instance);
                CorpseTierMap.Record(__result, TryRole(view != null ? view.Profile : null));

                // bot 摸尸体 / 服务端同步时，客户端会把已吃掉的尸体重建到它脚下，这里拦下来。
                if (EatenRegistry.IsEaten(__result))
                {
                    EatRunner.ScheduleRemoval(__result);
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[tier] reading the ObservedPlayer role failed: " + ex.Message);
            }
        }

        private static readonly AccessTools.FieldRef<ObservedPlayerHealthController, EFT.NextObservedPlayer.ObservedPlayerView>
            ObservedPlayerRef =
                AccessTools.FieldRefAccess<ObservedPlayerHealthController, EFT.NextObservedPlayer.ObservedPlayerView>("__player");

        private static WildSpawnType? TryRole(Profile profile)
        {
            var settings = profile != null && profile.Info != null ? profile.Info.Settings : null;
            if (settings == null)
            {
                return null;
            }

            return settings.Role;
        }
    }
}
