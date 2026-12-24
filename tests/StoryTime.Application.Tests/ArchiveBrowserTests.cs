using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Tests;

public class ArchiveBrowserTests
{
    private static MemoryDto Story(
        string title,
        DateTimeOffset created,
        DateTimeOffset? updated = null,
        int? decade = null,
        Guid? personId = null,
        Guid? placeId = null,
        string? topic = null,
        string? mediaType = null) =>
        new(
            Guid.NewGuid(),
            title,
            $"{title} body",
            topic,
            decade is null ? null : $"{decade}s",
            created,
            updated ?? created,
            personId is null ? [] : [personId.Value],
            personId is null ? [] : ["Someone"],
            placeId,
            placeId is null ? null : "Somewhere",
            decade,
            string.IsNullOrWhiteSpace(topic) ? [] : [topic],
            string.IsNullOrWhiteSpace(mediaType) ? ["Text"] : [mediaType],
            mediaType == "Audio",
            false,
            null,
            null);

    [Fact]
    public void Filters_and_clearing_restore_full_set()
    {
        var mom = Guid.NewGuid();
        var lake = Guid.NewGuid();
        var stories = new[]
        {
            Story("Lake day", DateTimeOffset.UtcNow.AddDays(-2), decade: 1990, personId: mom, placeId: lake, topic: "joyful", mediaType: "Audio"),
            Story("School bus", DateTimeOffset.UtcNow.AddDays(-1), decade: 1990, topic: "nervous", mediaType: "Text"),
            Story("Wedding", DateTimeOffset.UtcNow, decade: 2010, personId: mom, mediaType: "Photo")
        };

        ArchiveBrowser.Apply(stories, decade: 1990).Should().HaveCount(2);
        ArchiveBrowser.Apply(stories, personId: mom).Should().HaveCount(2);
        ArchiveBrowser.Apply(stories, placeId: lake).Should().ContainSingle(s => s.Title == "Lake day");
        ArchiveBrowser.Apply(stories, topic: "joyful").Should().ContainSingle(s => s.Title == "Lake day");
        ArchiveBrowser.Apply(stories, mediaType: "Photo").Should().ContainSingle(s => s.Title == "Wedding");
        ArchiveBrowser.Apply(stories).Should().HaveCount(3);
    }

    [Fact]
    public void Sort_supports_newest_oldest_updated_and_title()
    {
        var older = Story("Bravo", DateTimeOffset.Parse("2020-01-01Z"), DateTimeOffset.Parse("2021-01-01Z"));
        var newer = Story("Alpha", DateTimeOffset.Parse("2022-01-01Z"), DateTimeOffset.Parse("2022-01-01Z"));
        var mid = Story("Charlie", DateTimeOffset.Parse("2021-01-01Z"), DateTimeOffset.Parse("2023-01-01Z"));
        var stories = new[] { older, newer, mid };

        ArchiveBrowser.Apply(stories, sort: ArchiveBrowser.SortNewest)
            .Select(s => s.Title).Should().Equal("Alpha", "Charlie", "Bravo");
        ArchiveBrowser.Apply(stories, sort: ArchiveBrowser.SortOldest)
            .Select(s => s.Title).Should().Equal("Bravo", "Charlie", "Alpha");
        ArchiveBrowser.Apply(stories, sort: ArchiveBrowser.SortUpdated)
            .Select(s => s.Title).Should().Equal("Charlie", "Alpha", "Bravo");
        ArchiveBrowser.Apply(stories, sort: ArchiveBrowser.SortTitle)
            .Select(s => s.Title).Should().Equal("Alpha", "Bravo", "Charlie");
    }

    [Fact]
    public void Facets_come_from_existing_model_fields()
    {
        var stories = new[]
        {
            Story("A", DateTimeOffset.UtcNow, decade: 1990, topic: "joyful", mediaType: "Audio"),
            Story("B", DateTimeOffset.UtcNow, decade: 2000, topic: "calm", mediaType: "Text"),
            Story("C", DateTimeOffset.UtcNow, decade: 1990, topic: "joyful", mediaType: "Photo")
        };

        ArchiveBrowser.DecadeFacets(stories).Should().Equal(2000, 1990);
        ArchiveBrowser.TopicFacets(stories).Should().Equal("calm", "joyful");
        ArchiveBrowser.MediaTypeFacets(stories).Should().Equal("Audio", "Photo", "Text");
    }

    [Fact]
    public async Task MemoryService_enriches_list_and_detail()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var places = sp.GetRequiredService<PlaceService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var memories = sp.GetRequiredService<MemoryService>();

        var archive = await archives.CreateAsync("owner-archive-29", new CreateArchiveRequest("Archive", "Jordan"));
        var mom = await people.CreateAsync(archive.Id, new CreatePersonRequest("Mom"));
        var lake = await places.CreateAsync(archive.Id, new CreatePlaceRequest("Clear Lake", "Clear Lake", "Iowa"));
        var lifeEvent = await events.CreateAsync(archive.Id, new CreateLifeEventRequest(
            "Clear Lake summers",
            "Swimming until dusk",
            Year: 1995,
            PlaceId: lake.Id,
            ParticipantIds: [mom.Id]));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Lake interview"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "We swam until dusk with Mom."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Lake day"));

        var created = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake day with Mom",
            "We swam until dusk at Clear Lake.",
            "joyful",
            1995,
            [mom.Id],
            lifeEvent.Id,
            conversation.Id));

        created.Decade.Should().Be(1990);
        created.PersonNames.Should().Contain("Mom");
        created.PlaceName.Should().Be("Clear Lake");
        created.Topics.Should().Contain("joyful");

        var detail = await memories.GetDetailAsync(archive.Id, created.Id);
        detail.Should().NotBeNull();
        detail!.People.Should().ContainSingle(p => p.DisplayName == "Mom");
        detail.PlaceName.Should().Be("Clear Lake");
        detail.UpdatedAt.Should().BeOnOrAfter(detail.CreatedAt);
    }

    [Fact]
    public void DecadeOf_and_media_helpers_cover_edge_cases()
    {
        MemoryService.DecadeOf(LifeDate.Year(1995)).Should().Be(1990);
        MemoryService.DecadeOf(null).Should().BeNull();
        MemoryService.DeriveMediaTypes([], null, null).Should().Equal("Text");
        MemoryService.DeriveMediaTypes([], "https://x/a.wav", "hi").Should().Equal("Audio");
        MemoryService.BuildTranscript(null).Should().BeNull();
    }
}
