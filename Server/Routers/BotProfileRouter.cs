using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Utils;
using SentinelMin.Server.Callbacks;
using SentinelMin.Server.Models;

namespace SentinelMin.Server.Routers;

[Injectable]
public sealed class BotProfileRouter(
    JsonUtil jsonUtil,
    BotProfileCallbacks callbacks)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<BotProfileRequest>(
                "/sentinelmin/client/bot/profile/generate",
                async (url, request, sessionId, output, cancellationToken) =>
                    await callbacks.Generate(url, request, sessionId)),
        ])
{
}

