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

