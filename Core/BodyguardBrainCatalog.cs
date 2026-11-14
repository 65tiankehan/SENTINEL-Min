using System;
using System.Collections.Generic;

namespace SentinelMin.Core
{
    public static class BodyguardBrainCatalog
    {
        private static readonly string[] RoleNames =
        {
            "pmcUSEC",
            "pmcBEAR",
            "assault",
            "marksman",
            "bossKilla",
            "bossGluhar",
            "bossTagilla",
            "bossSanitar",
            "bossBully",
            "bossKnight",
            "followerBigPipe",
            "followerBirdEye",
            "bossBoar",
            "bossKolontay",
            "bossKojaniy",
            "bossZryachiy",
            "bossPartisan",
            "sectantPriest",
            "pmcBot",
            "exUsec",
        };

        private static readonly string[] KnownBrainNames =
        {
            "ArenaFighter",
            "BossBully",
            "BossGluhar",
            "BossBoar",
            "BossPartisan",
            "Knight",
            "BossKojaniy",
            "BossSanitar",
            "BossKolontay",
            "Tagilla",
            "TagillaAgro",
            "BossTest",
            "BossZryachiy",
            "Obdolbs",
            "ExUsec",
            "BigPipe",
            "BirdEye",
            "FollowerBully",
            "FollowerGluharAssault",
            "FollowerGluharProtect",
            "FollowerGluharScout",
            "FollowerKojaniy",
            "FollowerSanitar",
            "FollowerBoar",
            "FollowerBoarClose1",
            "FollowerBoarClose2",
            "BossBoarSniper",
            "FollowerKolontayAssault",
            "FollowerKolontaySecurity",
            "TagillaFollower",
            "TagillaHelperAgro",
            "Fl_Zraychiy",
            "Gifter",
            "Killa",
            "KillaAgro",
            "Marksman",
            "PMC",
            "SectantPriest",
            "SectantWarrior",
            "CursAssault",
            "Assault",
            "PmcBear",
            "PmcUsec",
            "FlBoarCl",
            "FlBoarSt",
            "FlKlnAslt",
            "KolonSec",
            "SctPredvst",
            "PrizrakSt",
            "Oni",
        };

        public static IReadOnlyList<string> SupportedRoleNames =>
            RoleNames;

        public static IReadOnlyList<string> ResolveBrainNames(
            IEnumerable<string> runtimeBrainNames)
        {
            var resolved = new List<string>();
            var seen =
                new HashSet<string>(
                    StringComparer.Ordinal);
            AddNames(
                resolved,
                seen,
                runtimeBrainNames);
            AddNames(
                resolved,
                seen,
                KnownBrainNames);
            return resolved;
        }

        private static void AddNames(
            ICollection<string> resolved,
            ISet<string> seen,
            IEnumerable<string> names)
        {
            if (names == null)
                return;

            foreach (string name in names)
            {
                if (string.IsNullOrWhiteSpace(name) ||
                    !seen.Add(name))
                {
                    continue;
                }

                resolved.Add(name);
            }
        }
    }
}

