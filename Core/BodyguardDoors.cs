using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// 门感知：给「压上」找一个不直撞门槛的落点。只做三件事——找到挡在保镖与目标之间、
    /// 并且把人隔在两侧的那扇门，然后给出贴门框的过渡点（见 BodyguardDoorGeometry）。
    /// 不做战术状态机：战术仍在 BodyguardDecisionModel，这里只是几何查询。
    /// </summary>
    public static class BodyguardDoors
    {
        /// <summary>门中心到「保镖→目标」线段的容差；超过就不算挡路。</summary>
        public const float LineTolerance = 1.6f;

        /// <summary>只有门在这么近时才开始绕，太远没有意义。</summary>
        public const float MaxConsiderDistance = 12f;

        /// <summary>门缓存的有效期；EFT 的门是常驻对象，2 秒足够。</summary>
        private const float CacheSeconds = 2f;

        private static WorldInteractiveObject[] _cache;
        private static float _cacheTime = -999f;

        public static bool TryFindBlocking(
            Vector3 from,
            Vector3 to,
            out WorldInteractiveObject door,
            out Vector3 waypoint)
        {
            door = null;
            waypoint = to;

            Vector3 segment = to - from;
            segment.y = 0f;

            float length = segment.magnitude;

            if (length < 1f)
            {
                return false;
            }

            Vector3 direction = segment / length;
            WorldInteractiveObject[] doors = Snapshot();

            if (doors == null)
            {
                return false;
            }

            float bestAlong = float.MaxValue;

            for (int i = 0; i < doors.Length; i++)
            {
                WorldInteractiveObject candidate = doors[i];

                // 只认真门：WorldInteractiveObject 还包含集装箱盖、箱子盖这类
                // 互动物（上一局就在 container_Factory_Rework_DesignStuff_00088
                // 上转了 418 次）。EFT.Interactive.Door 及子类才是门。
                if (!(candidate is Door))
                {
                    continue;
                }

                Vector3 center = candidate.transform.position;
                Vector3 toCenter = center - from;
                toCenter.y = 0f;

                float along = Vector3.Dot(toCenter, direction);

                if (along <= 0.5f ||
                    along >= length - 0.5f ||
                    along > MaxConsiderDistance ||
                    along >= bestAlong)
                {
                    continue;
                }

                Vector3 lateral = toCenter - (direction * along);

                if (lateral.magnitude > LineTolerance)
                {
                    continue;
                }

                Vector3 normal = candidate.transform.forward;
                normal.y = 0f;

                if (normal.sqrMagnitude < 0.01f)
                {
                    continue;
                }

                normal.Normalize();

                float fromSide = Vector3.Dot(from - center, normal);
                float toSide = Vector3.Dot(to - center, normal);

                if (fromSide * toSide >= 0f)
                {
                    continue;
                }

                bestAlong = along;
                door = candidate;
                waypoint = BodyguardDoorGeometry.ComputeTransitionPoint(center, normal, fromSide);
            }

            return door != null;
        }

        private static WorldInteractiveObject[] Snapshot()
        {
            float now = Time.time;

            if (_cache != null && now - _cacheTime < CacheSeconds)
            {
                return _cache;
            }

            _cacheTime = now;

            try
            {
                _cache = Object.FindObjectsOfType<WorldInteractiveObject>();
            }
            catch
            {
                _cache = null;
            }

            return _cache;
        }

        /// <summary>退出战局时清缓存：门对象会随场景卸载而失效。</summary>
        public static void Reset()
        {
            _cache = null;
            _cacheTime = -999f;
        }
    }
}


