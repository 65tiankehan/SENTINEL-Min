using System;

namespace SentinelMin.Core
{
    public static class BodyguardAllianceRules
    {
        public static bool ShouldRejectEnemy(
            bool groupRegistered,
            string leaderProfileId,
            string candidateProfileId)
        {
            return groupRegistered &&
                !string.IsNullOrEmpty(leaderProfileId) &&
                string.Equals(
                    leaderProfileId,
                    candidateProfileId,
                    StringComparison.Ordinal);
        }
    }
}

