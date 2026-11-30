using System;
using System.Runtime.CompilerServices;
using EFT;
using EFT.Interactive;

namespace FleshEater
{
    internal enum CorpseTier
    {
        Scav,
        Pmc,
        Boss,
    }

    /// <summary>
    /// 尸体 -> AI 标签 的映射。
    /// 尸体对象本身不携带 Role，所以在「尸体创建」瞬间把标签抓下来，用弱表挂在 Corpse 实例上。
    /// </summary>
    internal static class CorpseTierMap
    {
        private sealed class Box
        {
            internal WildSpawnType Role;
            internal bool HasRole;
        }

        private static readonly ConditionalWeakTable<Corpse, Box> Map = new ConditionalWeakTable<Corpse, Box>();

        internal static void Record(Corpse corpse, WildSpawnType? role)
        {
            if (corpse == null)
            {
                return;
            }

            // 无条件覆盖：Corpse 走 AssetPoolObject 池化复用，同一个实例可能被下一具尸体拿到，
            // 只在「有标签」时写会让新尸体沿用上一具的等级（按错误的档位结算）。
            var box = Map.GetOrCreateValue(corpse);
            box.HasRole = role.HasValue;
            box.Role = role.GetValueOrDefault();

            if (role.HasValue)
            {
                Plugin.Debug($"[tier] corpse role {corpse.PlayerProfileID} -> {role.Value} ({TierOf(role.Value)})");
            }
            else
            {
                Plugin.Debug($"[tier] corpse {corpse.PlayerProfileID} has no role, will fall back to side at payout.");
            }
        }

        internal static WildSpawnType? TryGetRole(Corpse corpse)
        {
            if (corpse == null)
            {
                return null;
            }

            return Map.TryGetValue(corpse, out var box) && box.HasRole ? box.Role : (WildSpawnType?)null;
        }

        internal static CorpseTier Resolve(Corpse corpse)
        {
            var role = TryGetRole(corpse);
            if (role.HasValue)
            {
                return TierOf(role.Value);
            }

            // 兜底：没有标签就按阵营估。Usec/Bear 视为 PMC，其余按 Scav。
            var side = SafeSide(corpse);
            if (side == EPlayerSide.Usec || side == EPlayerSide.Bear)
            {
                return CorpseTier.Pmc;
            }

            return CorpseTier.Scav;
        }

        internal static CorpseTier TierOf(WildSpawnType role)
        {
            // WildSpawnTypeExtension 是本 build 的扩展类，未来 EFT 改名/删除会 TypeLoadException；
            // 这里包一层 try/catch，失败就按阵营兜底，绝不让「分类」把尸体创建或进食结算打断。
            try
            {
                if (WildSpawnTypeExtension.IsBoss(role))
                {
                    return CorpseTier.Boss;
                }

                if (WildSpawnTypeExtension.IsPmcBot(role))
                {
                    return CorpseTier.Pmc;
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[tier] WildSpawnTypeExtension call failed, falling back to side: " + ex.Message);
            }

            return CorpseTier.Scav;
        }

        private static EPlayerSide SafeSide(Corpse corpse)
        {
            try
            {
                return corpse.Side;
            }
            catch
            {
                return EPlayerSide.Savage;
            }
        }
    }
}
