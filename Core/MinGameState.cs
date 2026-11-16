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

        private static Player _loosePlayer;
        private static float _nextLooseScan;
        private static string _loggedPlayerSource;

        /// <summary>
        /// 本机玩家。`GameWorld.MainPlayer` 在两种情况下拿不到：①还没进图 ②退出战局后
        /// world 残留但 MainPlayer 已被清空；藏身处/仓库里 MainPlayer 也可能是空的。
        /// 所以再加一层兜底：扫场景里的 Player 并挑 `IsYourPlayer`，结果缓存 1 秒，
        /// 顺手把「这次是从哪来的」记一次日志 —— 以后面板说「读不到」时能直接看出卡在哪。
        /// </summary>
        public static Player LocalPlayer
        {
            get
            {
                GameWorld world = GameWorld;

                if (world != null && world.MainPlayer != null)
                {
                    _loosePlayer = world.MainPlayer;
                    LogSourceOnce("GameWorld.MainPlayer");
                    return _loosePlayer;
                }

                if (_loosePlayer != null && _loosePlayer.gameObject != null)
                {
                    return _loosePlayer;
                }

                _loosePlayer = null;

                float now = Time.realtimeSinceStartup;
                if (now < _nextLooseScan)
                {
                    return null;
                }

                _nextLooseScan = now + 1f;

                try
                {
                    Player[] players = UnityEngine.Object.FindObjectsOfType<Player>();

                    for (int i = 0; i < players.Length; i++)
                    {
                        Player candidate = players[i];

                        if (candidate != null && candidate.IsYourPlayer)
                        {
                            _loosePlayer = candidate;
                            LogSourceOnce(players.Length > 1 ? "FindObjectsOfType(multi=" + players.Length + ")" : "FindObjectsOfType");
                            return _loosePlayer;
                        }
                    }
                }
                catch
                {
                }

                return null;
            }
        }

        /// <summary>
        /// 作废 1 秒缓存并立刻重扫一次。面板按下瞬间用：进图那一两秒 MainPlayer 还没赋值，
        /// 玩家其实已经在战局里，不能让他等 1 秒才能点。
        /// </summary>
        public static Player RefreshLocalPlayer()
        {
            _nextLooseScan = 0f;
            _loosePlayer = null;
            return LocalPlayer;
        }

        private static void LogSourceOnce(string source)
        {
            if (string.Equals(source, _loggedPlayerSource))
            {
                return;
            }

            _loggedPlayerSource = source;

            try
            {
                SentinelMinPlugin.Log?.LogInfo("[Min] player-source=" + source);
                MinEventLog.Once("INFO", "player", "player-source=" + source);
            }
            catch
            {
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



