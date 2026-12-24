using Livekit.Server.Sdk.Dotnet;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;

namespace StoryTime.Infrastructure.LiveKit;

public interface ILiveKitTokenService
{
    bool IsEnabled { get; }
    LiveKitConnectionDto? CreateInterviewToken(
        Guid archiveId,
        Guid conversationId,
        string userId,
        string displayName,
        string pass,
        string? storytimeBearerToken);
}

public sealed class LiveKitTokenService(IOptions<LiveKitOptions> options) : ILiveKitTokenService
{
    private readonly LiveKitOptions _options = options.Value;

    public bool IsEnabled =>
        _options.Enabled
        && !string.IsNullOrWhiteSpace(_options.Url)
        && !string.IsNullOrWhiteSpace(_options.ApiKey)
        && !string.IsNullOrWhiteSpace(_options.ApiSecret)
        && _options.ApiSecret.Length >= 32;

    public LiveKitConnectionDto? CreateInterviewToken(
        Guid archiveId,
        Guid conversationId,
        string userId,
        string displayName,
        string pass,
        string? storytimeBearerToken)
    {
        if (!IsEnabled)
            return null;

        var room = $"interview-{archiveId:N}-{conversationId:N}";
        var identity = $"user-{userId}";
        var attrs = new Dictionary<string, string>
        {
            ["archiveId"] = archiveId.ToString("D"),
            ["conversationId"] = conversationId.ToString("D"),
            ["pass"] = string.IsNullOrWhiteSpace(pass) ? "Seed" : pass.Trim(),
            ["agent"] = _options.AgentName
        };
        if (!string.IsNullOrWhiteSpace(storytimeBearerToken))
            attrs["storytimeToken"] = storytimeBearerToken;

        var token = new AccessToken(_options.ApiKey, _options.ApiSecret)
            .WithIdentity(identity)
            .WithName(string.IsNullOrWhiteSpace(displayName) ? identity : displayName)
            .WithTtl(TimeSpan.FromHours(2))
            .WithAttributes(attrs)
            .WithGrants(new VideoGrants
            {
                RoomJoin = true,
                Room = room,
                RoomCreate = true,
                CanPublish = true,
                CanSubscribe = true,
                CanPublishData = true
            })
            .WithRoomConfig(new RoomConfiguration
            {
                Agents =
                {
                    new RoomAgentDispatch { AgentName = _options.AgentName }
                }
            })
            .ToJwt();

        return new LiveKitConnectionDto(
            Enabled: true,
            Url: _options.Url.Trim(),
            Token: token,
            RoomName: room,
            AgentName: _options.AgentName);
    }
}
