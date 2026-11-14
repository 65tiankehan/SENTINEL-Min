using Comfort.Common;
using EFT;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>MIN 版最小世界查询：只暴露生成流程需要的 GameWorld / 本机玩家。</summary>
    public static class MinGameState
    {
        public static GameWorld GameWorld
        {
            get
            {
                try
                {
                    return Singleton<GameWorld>.Instantiated
                        ? Singleton<GameWorld>.Instance
                        : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        private static readonly System.Reflection.FieldInfo ObjectsFactoryField =
            typeof(GameWorld).GetField("ObjectsFactory",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public);

        /// <summary>资源池管理器（物品/战利品 bundle 都从它加载）。字段是 protected，只能反射取。</summary>
        public static EFT.ObjectsFactory PoolManager
        {
            get
            {
                try
                {
                    GameWorld world = GameWorld;
                    return world == null ? null : ObjectsFactoryField?.GetValue(world) as EFT.ObjectsFactory;
                }
                catch { return null; }
            }
        }

        public static Player LocalPlayer
        {
            get
            {
                GameWorld world = GameWorld;
                return world != null ? world.MainPlayer : null;
            }
        }

        public static Vector3 LocalPosition
        {
            get
            {
                Player player = LocalPlayer;
                return player != null ? player.Position : Vector3.zero;
            }
        }
    }
}



