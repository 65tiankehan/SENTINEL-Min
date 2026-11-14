using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;
using SentinelMin.Server.Models;
using SentinelMin.Server.Services;

namespace SentinelMin.Server.Callbacks;

[Injectable]
public sealed class BotProfileCallbacks(
    HttpResponseUtil httpResponse,
    BotProfileService profileService)
{
    public ValueTask<string> Generate(
        string url,
        BotProfileRequest request,
        MongoId sessionId)
    {
        BotProfileResponse response =
            profileService.Generate(sessionId, request);
        return new ValueTask<string>(httpResponse.NoBody(response));
    }
}

