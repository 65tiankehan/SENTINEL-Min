namespace SentinelMin.Core
{
    public enum BodyguardProtectionMode
    {
        RegistrationOnly,
        BehaviorAi,
    }

    public static class BodyguardProtectionRules
    {
        public static BodyguardProtectionMode Resolve(
            bool bigBrainAvailable,
            bool adapterIntegrated)
        {
            return bigBrainAvailable &&
                   adapterIntegrated
                ? BodyguardProtectionMode.BehaviorAi
                : BodyguardProtectionMode.RegistrationOnly;
        }
    }
}

