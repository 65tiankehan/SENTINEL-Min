using System;

namespace SentinelMin.Core
{
    public sealed class BotProfileSnapshot
    {
        public string ProfileId { get; set; }
        public string Side { get; set; }
        public string Role { get; set; }
        public bool ServerIsPmc { get; set; }
        public int CustomizationPartCount { get; set; }
        public int InventoryItemCount { get; set; }
        public int PrefabCount { get; set; }
    }

    public static class BotProfileRules
    {
        public static bool TryValidate(
            BotProfileSnapshot snapshot,
            BotRoleDefinition expected,
            out string error)
        {
            if (snapshot == null)
            {
                error = "profile_missing";
                return false;
            }

            if (expected == null)
            {
                error = "role_definition_missing";
                return false;
            }

            if (string.IsNullOrWhiteSpace(snapshot.ProfileId))
            {
                error = "profile_id_missing";
                return false;
            }

            if (!string.Equals(
                    snapshot.Side,
                    expected.ProfileSide,
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "side_mismatch";
                return false;
            }

            if (!string.Equals(
                    snapshot.Role,
                    expected.Role,
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "role_mismatch";
                return false;
            }

            if (snapshot.ServerIsPmc != expected.IsPmc)
            {
                error = "pmc_identity_mismatch";
                return false;
            }

            if (snapshot.CustomizationPartCount < 4)
            {
                error = "customization_incomplete";
                return false;
            }

            if (snapshot.InventoryItemCount <= 0)
            {
                error = "inventory_incomplete";
                return false;
            }

            if (snapshot.PrefabCount <= 0)
            {
                error = "prefabs_missing";
                return false;
            }

            error = null;
            return true;
        }
    }
}

