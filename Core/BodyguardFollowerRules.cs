using System;
using System.Collections.Generic;

namespace SentinelMin.Core
{
    public static class BodyguardFollowerRules
    {
        public static int RegisterFollower<T>(
            IList<T> followers,
            T follower,
            Func<T, T, bool> identityEquals)
        {
            if (followers == null)
                throw new ArgumentNullException(nameof(followers));
            if (identityEquals == null)
                throw new ArgumentNullException(nameof(identityEquals));

            for (int i = 0; i < followers.Count; i++)
            {
                if (identityEquals(
                        followers[i],
                        follower))
                {
                    return i;
                }
            }

            followers.Add(follower);
            return followers.Count - 1;
        }

        public static bool ShouldSynchronizeEnemy(
            bool hasGroupSettings,
            bool isLeader,
            bool isGroupMember,
            bool isAlly)
        {
            return hasGroupSettings &&
                   !isLeader &&
                   !isGroupMember &&
                   !isAlly;
        }

        public static bool CanInitializeNativeFollower(
            bool worldRegistrationCompleted,
            bool frameAdvanced,
            bool botActive,
            bool requiredComponentsReady)
        {
            return worldRegistrationCompleted &&
                   frameAdvanced &&
                   botActive &&
                   requiredComponentsReady;
        }
    }
}

