using System;
using System.Collections.Generic;

#nullable disable

namespace SentinelMin.Core
{
    public sealed class BotRoleDefinition
    {
        public BotRoleDefinition(
            string role,
            string side,
            bool isPmc)
        {
            Role = role;
            GenerationSide = side;
            ProfileSide = isPmc
                ? "Savage"
                : side;
            IsPmc = isPmc;
        }

        public string Role { get; }
        public string Side => GenerationSide;
        public string GenerationSide { get; }
        public string ProfileSide { get; }
        public bool IsPmc { get; }
    }

    public static class BotRoleCatalog
    {
        private static readonly Dictionary<string, BotRoleDefinition> Roles =
            new Dictionary<string, BotRoleDefinition>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["pmcUSEC"] = new BotRoleDefinition("pmcUSEC", "Usec", true),
                ["pmcBEAR"] = new BotRoleDefinition("pmcBEAR", "Bear", true),
                ["assault"] = new BotRoleDefinition("assault", "Savage", false),
                ["marksman"] = new BotRoleDefinition("marksman", "Savage", false),
                ["bossKilla"] = new BotRoleDefinition("bossKilla", "Savage", false),
                ["bossGluhar"] = new BotRoleDefinition("bossGluhar", "Savage", false),
                ["bossTagilla"] = new BotRoleDefinition("bossTagilla", "Savage", false),
                ["bossSanitar"] = new BotRoleDefinition("bossSanitar", "Savage", false),
                ["bossBully"] = new BotRoleDefinition("bossBully", "Savage", false),
                ["bossKnight"] = new BotRoleDefinition("bossKnight", "Savage", false),
                ["followerBigPipe"] = new BotRoleDefinition("followerBigPipe", "Savage", false),
                ["followerBirdEye"] = new BotRoleDefinition("followerBirdEye", "Savage", false),
                ["bossBoar"] = new BotRoleDefinition("bossBoar", "Savage", false),
                ["bossKolontay"] = new BotRoleDefinition("bossKolontay", "Savage", false),
                ["bossKojaniy"] = new BotRoleDefinition("bossKojaniy", "Savage", false),
                ["bossZryachiy"] = new BotRoleDefinition("bossZryachiy", "Savage", false),
                ["bossPartisan"] = new BotRoleDefinition("bossPartisan", "Savage", false),
                ["sectantPriest"] = new BotRoleDefinition("sectantPriest", "Savage", false),
                ["pmcBot"] = new BotRoleDefinition("pmcBot", "Savage", false),
                ["exUsec"] = new BotRoleDefinition("exUsec", "Savage", false),
            };

        public static bool TryGet(
            string role,
            out BotRoleDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                definition = null;
                return false;
            }

            return Roles.TryGetValue(role, out definition);
        }
    }
}

