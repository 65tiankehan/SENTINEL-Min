using System;
using System.Collections.Generic;
using System.Linq;
using DrakiaXYZ.BigBrain.Brains;
using EFT;

namespace SentinelMin.Core
{
    internal static class BodyguardAiBootstrap
    {
        private const int BrainLayerPriority = 71;
        private static readonly object SyncRoot =
            new object();
        private static bool _initialized;

        public static bool Initialize(
            Action<string> log)
        {
            lock (SyncRoot)
            {
                if (_initialized)
                    return true;

                List<string> brainNames =
                    ResolveBrainNames();
                List<WildSpawnType> roles =
                    ResolveRoles();
                // 单层：模型同时管跟随与交战，不再靠两层互斥激活分工。
                int brainLayerId =
                    BrainManager.AddCustomLayer(
                        typeof(BodyguardBrainLayer),
                        brainNames,
                        BrainLayerPriority,
                        roles);

                _initialized = true;
                System.Version bigBrainVersion =
                    typeof(BrainManager)
                        .Assembly
                        .GetName()
                        .Version;
                log?.Invoke(
                    "[BodyguardAI] ai-layer-registered " +
                    $"bigBrain={bigBrainVersion} " +
                    $"brains={brainNames.Count} " +
                    $"roles={roles.Count}/" +
                    $"{BodyguardBrainCatalog.SupportedRoleNames.Count} " +
                    $"brainLayerId={brainLayerId} " +
                    $"layers=1 " +
                    $"priorities={BrainLayerPriority}");
                return true;
            }
        }

        private static List<string> ResolveBrainNames()
        {
            Type brainNameType =
                typeof(BotOwner)
                    .Assembly
                    .GetType("EBrainName") ??
                typeof(BotOwner)
                    .Assembly
                    .GetType("EFT.EBrainName");
            if (brainNameType != null &&
                brainNameType.IsEnum)
            {
                return BodyguardBrainCatalog
                    .ResolveBrainNames(
                        Enum.GetNames(brainNameType))
                    .ToList();
            }

            return BodyguardBrainCatalog
                .ResolveBrainNames(null)
                .ToList();
        }

        private static List<WildSpawnType> ResolveRoles()
        {
            var roles =
                new List<WildSpawnType>();
            foreach (string roleName in
                     BodyguardBrainCatalog
                         .SupportedRoleNames)
            {
                if (Enum.TryParse(
                        roleName,
                        false,
                        out WildSpawnType role))
                {
                    roles.Add(role);
                }
            }

            return roles;
        }
    }
}

