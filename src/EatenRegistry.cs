using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Interactive;

namespace FleshEater
{
    /// <summary>
    /// 记住「已经被吃掉」的尸体，防止它被重新变出来。
    ///
    /// 实测现象：吃完后客户端把尸体清了，但服务端那具尸体还在。一旦有 bot 去摸它
    /// （ORBIT 那套 loot 逻辑就会摸），客户端会按网络包把这具尸体重新创建出来，
    /// 而位置往往就落在 bot 脚下——看起来像「尸体跟着 scav 走」。
    ///
    /// 这里按 PlayerProfileID / ItemId 记名（同一具尸体这两项稳定），
    /// 之后任何一次尸体重建如果命中名单，就立刻再清一次，并且不再给它「食尸」选项。
    /// 名单按战局重置，不跨局泄漏。
    /// </summary>
    internal static class EatenRegistry
    {
        private static readonly HashSet<string> Keys = new HashSet<string>();

        private static GameWorld _world;
        private static int _seq;

        internal static void Mark(Corpse corpse)
        {
            Touch();
            if (corpse == null)
            {
                return;
            }

            foreach (var key in KeysOf(corpse))
            {
                if (Keys.Add(key))
                {
                    _seq++;
                }
            }
        }

        internal static bool IsEaten(Corpse corpse)
        {
            Touch();
            if (corpse == null)
            {
                return false;
            }

            foreach (var key in KeysOf(corpse))
            {
                if (Keys.Contains(key))
                {
                    return true;
                }
            }

            return false;
        }

        internal static int Count => _seq;

        private static IEnumerable<string> KeysOf(Corpse corpse)
        {
            string profileId = null;
            string itemId = null;

            try
            {
                profileId = corpse.PlayerProfileID;
            }
            catch
            {
                // 字段可能因为改动取不到，忽略
            }

            try
            {
                itemId = corpse.ItemId;
            }
            catch
            {
                // 同上
            }

            if (!string.IsNullOrEmpty(profileId))
            {
                yield return "p:" + profileId;
            }

            if (!string.IsNullOrEmpty(itemId))
            {
                yield return "i:" + itemId;
            }
        }

        /// <summary>换局就清空。GameWorld 实例变了说明已经不是同一场。</summary>
        private static void Touch()
        {
            GameWorld world = null;
            try
            {
                world = Singleton<GameWorld>.Instance;
            }
            catch
            {
                // 主菜单/加载中拿不到，保持原状
            }

            if (!ReferenceEquals(world, _world))
            {
                _world = world;
                Keys.Clear();
                _seq = 0;
            }
        }
    }
}
