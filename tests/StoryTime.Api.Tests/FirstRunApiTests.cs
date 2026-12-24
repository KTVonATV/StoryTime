using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class FirstRunApiTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public FirstRunApiTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Complete_wizard_seeds_people_and_does_not_reappear()
    {
        var client = _factory.CreateClient();
        var email = $"first_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Pat User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        var archiveId = auth.DefaultArchiveId!.Value;

        var status = await client.GetFromJsonAsync<FirstRunStatusDto>($"/api/archives/{archiveId}/first-run");
        status!.Needed.Should().BeTrue();
        status.SuggestedTopics.Should().HaveCountGreaterThanOrEqualTo(3);

        var complete = await client.PostAsJsonAsync($"/api/archives/{archiveId}/first-run",
            new FirstRunCompleteRequest(
                "Jordan Lee",
                1952,
                "me",
                [new FirstRunFamilyMemberRequest("Nora", "parent")],
                ["childhood", "family", "work"]));
        complete.EnsureSuccessStatusCode();
        var result = (await complete.Content.ReadFromJsonAsync<FirstRunCompleteResultDto>())!;
        result.InterviewPath.Should().Contain("/interview?start=true");
        result.InterviewPath.Should().Contain("topics=childhood,family,work");

        var after = await client.GetFromJsonAsync<FirstRunStatusDto>($"/api/archives/{archiveId}/first-run");
        after!.Needed.Should().BeFalse();
        after.Completed.Should().BeTrue();

        var people = await client.GetFromJsonAsync<List<PersonDto>>($"/api/archives/{archiveId}/people");
        people.Should().Contain(p => p.IsSubject && p.DisplayName == "Jordan Lee");
        people.Should().Contain(p => p.DisplayName == "Nora");

        var conversation = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Aria · first sit-down", SeedTopics: ["childhood", "family", "work"]));
        conversation.EnsureSuccessStatusCode();
        var created = (await conversation.Content.ReadFromJsonAsync<ConversationDto>())!;
        created.SeedTopics.Should().Equal("childhood", "family", "work");
    }

    [Fact]
    public async Task Skip_marks_wizard_done_and_populated_archives_are_not_needed()
    {
        var client = _factory.CreateClient();
        var email = $"skip_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Alex User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        var archiveId = auth.DefaultArchiveId!.Value;

        var skip = await client.PostAsync($"/api/archives/{archiveId}/first-run/skip", null);
        skip.EnsureSuccessStatusCode();
        var skipped = (await skip.Content.ReadFromJsonAsync<FirstRunCompleteResultDto>())!;
        skipped.Nudge.Should().Contain("Aria");
        (await client.GetFromJsonAsync<FirstRunStatusDto>($"/api/archives/{archiveId}/first-run"))!
            .Needed.Should().BeFalse();

        var other = _factory.CreateClient();
        var populated = await AuthApiTests.RegisterConfirmedAsync(other, $"pop_{Guid.NewGuid():N}@example.com", "Sam User");
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", populated.Token);
        var popId = populated.DefaultArchiveId!.Value;
        (await other.PostAsJsonAsync($"/api/archives/{popId}/memories",
            new CreateMemoryRequest("Lake day", "We spent the afternoon at Clear Lake."))).EnsureSuccessStatusCode();
        var status = await other.GetFromJsonAsync<FirstRunStatusDto>($"/api/archives/{popId}/first-run");
        status!.Needed.Should().BeFalse();
        status.Populated.Should().BeTrue();
    }
}
