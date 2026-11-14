using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// 门过渡点的纯几何：不碰 EFT 类型，可单测。
    /// 「不直撞门槛」的落点 = 人这一侧、门前 <see cref="StandoffDistance"/> 米、
    /// 横向偏 <see cref="FrameOffset"/> 米（贴门框侧身，而不是站在门洞正中）。
    /// </summary>
    public static class BodyguardDoorGeometry
    {
        /// <summary>过渡点在门中心前多少米（人这一侧）。</summary>
        public const float StandoffDistance = 1.1f;

        /// <summary>过渡点偏向门框一侧的横向距离；0 = 门洞正中。</summary>
        public const float FrameOffset = 0.9f;

        public static Vector3 ComputeTransitionPoint(
            Vector3 center,
            Vector3 normal,
            float fromSide)
        {
            float sign = fromSide >= 0f ? 1f : -1f;
            Vector3 right = Vector3.Cross(Vector3.up, normal).normalized;
            Vector3 point = center +
                            (normal * (sign * StandoffDistance)) +
                            (right * FrameOffset);

            point.y = center.y;
            return point;
        }
    }
}

