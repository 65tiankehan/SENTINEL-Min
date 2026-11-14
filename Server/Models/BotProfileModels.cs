using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Utils;

namespace SentinelMin.Server.Models;

public sealed record BotProfileRequest : IRequestData
{
    [JsonPropertyName("Role")]
    public string? Role { get; init; }

    [JsonPropertyName("Difficulty")]
    public string? Difficulty { get; init; }

    [JsonPropertyName("Count")]
    public int Count { get; init; } = 1;
}

public sealed record BotProfileResponse
{
    [JsonPropertyName("Success")]
    public bool Success { get; init; }

    [JsonPropertyName("Error")]
    public string? Error { get; init; }

    [JsonPropertyName("RequestedRole")]
    public string? RequestedRole { get; init; }

    [JsonPropertyName("Side")]
    public string? Side { get; init; }

    [JsonPropertyName("ProfileSide")]
    public string? ProfileSide { get; init; }

    [JsonPropertyName("IsPmc")]
    public bool IsPmc { get; init; }

    [JsonPropertyName("Profiles")]
    public List<BotBase> Profiles { get; init; } = [];
}

