using System;
using System.Reflection;

namespace SentinelMin.Core
{
    public static class BotSpawnStageGuard
    {
        public static T Require<T>(
            T value,
            string errorCode)
            where T : class
        {
            if (value == null)
                throw new InvalidOperationException(errorCode);

            return value;
        }

        public static bool CanUseUnityObjectSearch(
            Type candidateType,
            Type unityObjectType)
        {
            return candidateType != null &&
                unityObjectType != null &&
                unityObjectType.IsAssignableFrom(candidateType);
        }

        public static bool TrySetPublicMember(
            object target,
            string memberName,
            object value)
        {
            if (target == null ||
                string.IsNullOrEmpty(memberName))
            {
                return false;
            }

            FieldInfo field = target.GetType().GetField(
                memberName,
                BindingFlags.Public |
                BindingFlags.Instance);
            if (field != null && !field.IsInitOnly)
            {
                field.SetValue(target, value);
                return true;
            }

            PropertyInfo property = target.GetType().GetProperty(
                memberName,
                BindingFlags.Public |
                BindingFlags.Instance);
            if (property == null ||
                property.GetSetMethod() == null)
            {
                return false;
            }

            property.SetValue(target, value);
            return true;
        }

        public static bool ShouldInitializeSpawnGroup(
            bool roleIsBossOrFollower,
            bool roleIsPmc)
        {
            // Alliance is handled by groupAction. EFT uses shallBeGroup
            // to run BotBoss.SetBoss, and classifies PMCs as bosses.
            return roleIsBossOrFollower && !roleIsPmc;
        }
    }
}

