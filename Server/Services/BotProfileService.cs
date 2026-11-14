using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Services.Profile;
using SentinelMin.Core;
using SentinelMin.Server.Models;

namespace SentinelMin.Server.Services;

[Injectable]
public sealed class BotProfileService(
    BotGenerator botGenerator,
    ProfileHelper profileHelper,
    ProfileActivityService profileActivityService,
    ISptLogger<BotProfileService> logger)
{
    private const int MaxProfilesPerRequest = 3;

    private static readonly HashSet<string> AllowedDifficulties =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "easy",
            "normal",
            "hard",
            "impossible",
        };

    public BotProfileResponse Generate(MongoId sessionId, BotProfileRequest request)
    {
        if (request.Role == null ||
            !BotRoleCatalog.TryGet(
                request.Role,
                out BotRoleDefinition? role))
        {
            return Failure("unsupported_role", request.Role);
        }

        int count = Math.Clamp(request.Count, 1, MaxProfilesPerRequest);
        if (count != request.Count)
        {
            return Failure("invalid_count", role.Role);
        }

        string difficulty = string.IsNullOrWhiteSpace(request.Difficulty)
            ? "normal"
            : request.Difficulty;
        if (!AllowedDifficulties.Contains(difficulty))
        {
            return Failure("unsupported_difficulty", role.Role);
        }

        try
        {
            var player = profileHelper.GetPmcProfile(sessionId);
            int playerLevel = Math.Max(1, player?.Info?.Level ?? 1);
            string location = profileActivityService
                .GetProfileActivityRaidData(sessionId)
                .RaidConfiguration?
                .Location ?? "factory4_day";

            var profiles = new List<BotBase>(count);
            for (int i = 0; i < count; i++)
            {
                var details = new BotGenerationDetails
                {
                    IsPmc = role.IsPmc,
                    Side = role.GenerationSide,
                    Role = role.Role,
                    PlayerLevel = playerLevel,
                    PlayerName = player?.Info?.Nickname,
                    BotRelativeLevelDeltaMin = 0,
                    BotRelativeLevelDeltaMax = 5,
                    BotCountToGenerate = 1,
                    BotDifficulty = difficulty.ToLowerInvariant(),
                    IsPlayerScav = false,
                    AllPmcsHaveSameNameAsPlayer = false,
                    Location = location,
                    ClearBotContainerCacheAfterGeneration = i == count - 1,
                };

                BotBase profile =
                    botGenerator.PrepareAndGenerateBot(sessionId, details);
                string? validationError =
                    ValidateGeneratedProfile(profile, role);
                if (validationError != null)
                {
                    logger.Error(
                        $"Rejected generated profile role={role.Role}: {validationError}");
                    return Failure(validationError, role.Role);
                }

                profile.IsPmc = role.IsPmc;
                profile.Info!.Side = role.ProfileSide;
                validationError =
                    ValidateTransportIdentity(profile, role);
                if (validationError != null)
                {
                    logger.Error(
                        $"Rejected normalized profile role={role.Role}: {validationError}");
                    return Failure(validationError, role.Role);
                }

                profiles.Add(profile);
                logger.Info(
                    $"Generated profile role={role.Role} " +
                    $"generationSide={role.GenerationSide} " +
                    $"profileSide={profile.Info.Side} " +
                    $"sptIsPmc={profile.IsPmc} " +
                    $"items={profile.Inventory!.Items!.Count}");
            }

            return new BotProfileResponse
            {
                Success = true,
                RequestedRole = role.Role,
                Side = role.GenerationSide,
                ProfileSide = role.ProfileSide,
                IsPmc = role.IsPmc,
                Profiles = profiles,
            };
        }
        catch (Exception ex)
        {
            logger.Error(
                $"Profile generation failed role={role.Role}: {ex}");
            return Failure("generation_failed", role.Role);
        }
    }

    private static string? ValidateGeneratedProfile(
        BotBase? profile,
        BotRoleDefinition expected)
    {
        if (profile?.Id == null)
            return "missing_profile_id";
        if (profile.Info?.Settings == null)
            return "missing_profile_info";
        if (!string.Equals(
                profile.Info.Side,
                expected.GenerationSide,
                StringComparison.OrdinalIgnoreCase))
            return "side_mismatch";
        if (!string.Equals(
                profile.Info.Settings.Role,
                expected.Role,
                StringComparison.OrdinalIgnoreCase))
            return "role_mismatch";

        var customization = profile.Customization;
        if (customization == null ||
            string.IsNullOrWhiteSpace(customization.Head) ||
            string.IsNullOrWhiteSpace(customization.Body) ||
            string.IsNullOrWhiteSpace(customization.Feet) ||
            string.IsNullOrWhiteSpace(customization.Hands))
            return "incomplete_customization";

        if (profile.Inventory?.Equipment == null ||
            profile.Inventory.Items == null ||
            profile.Inventory.Items.Count == 0)
            return "incomplete_inventory";

        if (expected.IsPmc &&
            !profile.Inventory.Items.Any(
                item => string.Equals(
                    item.SlotId,
                    "Dogtag",
                    StringComparison.OrdinalIgnoreCase)))
            return "pmc_dogtag_missing";

        return null;
    }

    private static string? ValidateTransportIdentity(
        BotBase profile,
        BotRoleDefinition expected)
    {
        if (profile.IsPmc != expected.IsPmc)
            return "pmc_identity_mismatch";
        if (!string.Equals(
                profile.Info?.Side,
                expected.ProfileSide,
                StringComparison.OrdinalIgnoreCase))
            return "profile_side_mismatch";

        return null;
    }

    private static BotProfileResponse Failure(
        string error,
        string? role)
    {
        return new BotProfileResponse
        {
            Success = false,
            Error = error,
            RequestedRole = role,
        };
    }

}


