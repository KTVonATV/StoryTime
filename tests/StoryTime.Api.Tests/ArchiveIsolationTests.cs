using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class ArchiveIsolationTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public ArchiveIsolationTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task User_Cannot_Access_Another_Users_Archive()
    {
        var owner = _factory.CreateClient();
        var ownerEmail = $"owner_{Guid.NewGuid():N}@example.com";
        var ownerAuth = await RegisterAsync(owner, ownerEmail);
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerAuth.Token);
        ownerAuth.DefaultArchiveId.Should().NotBeNull();
        var archiveDto = new ArchiveDto(ownerAuth.DefaultArchiveId!.Value, "Private", "Owner", DateTimeOffset.UtcNow);

        var intruder = _factory.CreateClient();
        var intruderAuth = await RegisterAsync(intruder, $"intruder_{Guid.NewGuid():N}@example.com");
        intruder.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", intruderAuth.Token);

        var forbidden = await intruder.GetAsync($"/api/archives/{archiveDto.Id}/people");
        forbidden.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

        var export = await intruder.GetAsync($"/api/archives/{archiveDto.Id}/export");
        export.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string email)
        => await AuthApiTests.RegisterConfirmedAsync(client, email);
}
