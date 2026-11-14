using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using Newtonsoft.Json;
using SPT.Common.Http;

namespace SentinelMin.Core
{
    public sealed class BotProfileBatch
    {
        public BotProfileBatch(
            IReadOnlyList<Profile> profiles,
            BotRoleDefinition role)
        {
            Profiles = profiles;
            Role = role;
        }

        public IReadOnlyList<Profile> Profiles { get; }
        public BotRoleDefinition Role { get; }
    }

    public sealed class BotProfileClient
    {
        private const string GenerateRoute =
            "/sentinelmin/client/bot/profile/generate";
        private static readonly TimeSpan RequestTimeout =
            TimeSpan.FromSeconds(15);

        private readonly Action<string> _log;

        public BotProfileClient(Action<string> log)
        {
            _log = log;
        }

        public async Task<BotProfileBatch> RequestAsync(
            string roleName,
            string difficulty,
            int count)
        {
            if (!BotRoleCatalog.TryGet(
                    roleName,
                    out BotRoleDefinition expected))
                throw new InvalidOperationException(
                    $"unsupported_role:{roleName}");

            var request = new BotProfileRequestDto
            {
                Role = expected.Role,
                Difficulty = difficulty,
                Count = count,
            };

            string requestJson =
                JsonConvert.SerializeObject(request);
            Task<string> requestTask =
                RequestHandler.PostJsonAsync(
                    GenerateRoute,
                    requestJson);
            Task completed = await Task.WhenAny(
                requestTask,
                Task.Delay(RequestTimeout));
            if (completed != requestTask)
                throw new TimeoutException(
                    "server_profile_request_timeout");

            string responseJson = await requestTask;
            var response =
                JsonConvert.DeserializeObject<BotProfileResponseDto>(
                    responseJson);
            if (response == null)
                throw new InvalidOperationException(
                    "server_profile_response_empty");
            if (!response.Success)
                throw new InvalidOperationException(
                    "server_profile_error:" +
                    (response.Error ?? "unknown"));
            if (!string.Equals(
                    response.RequestedRole,
                    expected.Role,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    response.Side,
                    expected.GenerationSide,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    response.ProfileSide,
                    expected.ProfileSide,
                    StringComparison.OrdinalIgnoreCase) ||
                response.IsPmc != expected.IsPmc)
                throw new InvalidOperationException(
                    "server_profile_metadata_mismatch");
            if (response.Profiles == null ||
                response.Profiles.Length != count)
                throw new InvalidOperationException(
                    "server_profile_count_mismatch");

            var profiles = new List<Profile>(count);
            foreach (ProfileDescriptor descriptor
                     in response.Profiles)
            {
                if (descriptor == null)
                    throw new InvalidOperationException(
                        "profile_descriptor_missing");

                var profile = new Profile(descriptor);
                BotProfileSnapshot snapshot =
                    CreateSnapshot(
                        profile,
                        response.IsPmc);
                if (!BotProfileRules.TryValidate(
                        snapshot,
                        expected,
                        out string error))
                    throw new InvalidOperationException(
                        "profile_validation_failed:" + error);

                _log?.Invoke(
                    $"[BotSpawn] profile valid id={snapshot.ProfileId} " +
                    $"generationSide={expected.GenerationSide} " +
                    $"profileSide={snapshot.Side} role={snapshot.Role} " +
                    $"isPmc={snapshot.ServerIsPmc} " +
                    $"customization={snapshot.CustomizationPartCount} " +
                    $"items={snapshot.InventoryItemCount} " +
                    $"prefabs={snapshot.PrefabCount}");
                profiles.Add(profile);
            }

            return new BotProfileBatch(profiles, expected);
        }

        private static BotProfileSnapshot CreateSnapshot(
            Profile profile,
            bool serverIsPmc)
        {
            int customizationCount =
                (profile.Customization as IDictionary)?.Count ?? 0;
            int inventoryCount =
                profile.Inventory?.AllRealPlayerItems?.Count() ?? 0;
            int prefabCount =
                BotBundleLoadPolicy.SelectCurrentProfileResources(
                    profile.GetAllPrefabPaths).Length;

            return new BotProfileSnapshot
            {
                ProfileId = profile.ProfileId,
                Side = profile.Info?.Side.ToString(),
                Role =
                    profile.Info?.Settings?.Role.ToString(),
                ServerIsPmc = serverIsPmc,
                CustomizationPartCount = customizationCount,
                InventoryItemCount = inventoryCount,
                PrefabCount = prefabCount,
            };
        }

        private sealed class BotProfileRequestDto
        {
            public string Role { get; set; }
            public string Difficulty { get; set; }
            public int Count { get; set; }
        }

        private sealed class BotProfileResponseDto
        {
            public bool Success { get; set; }
            public string Error { get; set; }
            public string RequestedRole { get; set; }
            public string Side { get; set; }
            public string ProfileSide { get; set; }
            public bool IsPmc { get; set; }
            public ProfileDescriptor[] Profiles { get; set; }
        }
    }
}


