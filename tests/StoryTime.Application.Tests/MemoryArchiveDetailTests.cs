using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Tests;

public class MemoryArchiveDetailTests
{
    [Fact]
    public async Task List_and_detail_expose_people_place_media_and_transcript()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var places = sp.GetRequiredService<PlaceService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var media = sp.GetRequiredService<MediaService>();
        var memoryRepo = sp.GetRequiredService<IMemoryRepository>();
        var conversationRepo = sp.GetRequiredService<IConversationRepository>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var mom = await people.CreateAsync(archive.Id, new CreatePersonRequest("Elena Lee", "Elena", "Lee", "Mom"));
        var lake = await places.CreateAsync(archive.Id, new CreatePlaceRequest("Clear Lake", "Northern County", "Minnesota", "USA"));
        var photo = await media.ImportLocalAsync(archive.Id, "photo-lake", "Lake photo", "https://example.test/lake.jpg", new DateTimeOffset(1995, 7, 1, 0, 0, 0, TimeSpan.Zero));
        var ev = await events.CreateAsync(archive.Id, new CreateLifeEventRequest(
            "Clear Lake summers",
            "Swimming until dusk",
            1995,
            PlaceId: lake.Id,
            ParticipantIds: [mom.Id],
            MediaAssetIds: [photo.Id]));

        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Lake interview", photo.Id));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("assistant", "What happened at the lake?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "We swam until dusk and heard the loons."));
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Lake day"));

        var entity = await conversationRepo.GetByIdAsync(archive.Id, conversation.Id);
        entity!.SetAudioUri("https://example.test/lake.wav");
        entity.SetTranscript("We swam until dusk and heard the loons.");
        await conversationRepo.SaveChangesAsync();

        var created = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Lake day with Mom",
            "We swam until dusk at Clear Lake.",
            "joyful",
            1995,
            [mom.Id],
            ev.Id,
            conversation.Id));

        created.PersonNames.Should().Contain("Elena Lee");
        created.PlaceName.Should().Be("Clear Lake");
        created.Decade.Should().Be(1990);
        created.HasAudio.Should().BeTrue();
        created.HasTranscript.Should().BeTrue();
        created.MediaTypes.Should().Contain(new[] { "Audio", "Photo" });

        var filtered = await memories.ListAsync(archive.Id);
        ArchiveBrowser.Apply(filtered, decade: 1990, personId: mom.Id, placeId: lake.Id)
            .Should().ContainSingle(m => m.Id == created.Id);

        var detail = await memories.GetDetailAsync(archive.Id, created.Id);
        detail.Should().NotBeNull();
        detail!.People.Should().ContainSingle(p => p.DisplayName == "Elena Lee");
        detail.PlaceName.Should().Be("Clear Lake");
        detail.AudioUrl.Should().Be("https://example.test/lake.wav");
        detail.Transcript.Should().Contain("loons");
        detail.Attachments.Should().Contain(a => a.Kind == "Photo");
        var photoAtt = detail.Attachments.Single(a => a.Kind == "Photo");
        photoAtt.Url.Should().Be($"/api/archives/{archive.Id:D}/media/{photo.Id:D}/content");
        photoAtt.ThumbnailUrl.Should().Be(photoAtt.Url);
        photoAtt.Url.Should().NotContain("example.test");
        detail.UpdatedAt.Should().BeOnOrAfter(detail.CreatedAt);

        var linked = await memoryRepo.GetByIdAsync(archive.Id, created.Id);
        linked!.PersonIds.Should().Contain(mom.Id);
        linked.RelatedEventId.Should().Be(ev.Id);
        linked.SourceConversationId.Should().Be(conversation.Id);
    }

    [Fact]
    public async Task Empty_archive_list_is_empty_for_browser()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Quiet", "Pat"));
        (await memories.ListAsync(archive.Id)).Should().BeEmpty();
        (await memories.GetDetailAsync(archive.Id, Guid.NewGuid())).Should().BeNull();
    }

    [Fact]
    public async Task Detail_omits_unsafe_audio_and_document_uris()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var events = sp.GetRequiredService<LifeEventService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var conversationRepo = sp.GetRequiredService<IConversationRepository>();
        var documentRepo = sp.GetRequiredService<IDocumentAssetRepository>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var ev = await events.CreateAsync(archive.Id, new CreateLifeEventRequest("Camp", "Nights by the fire", 1992));
        var doc = DocumentAsset.Create(archive.Id, "Camp map", "Map", "Trail sketch", "file:///etc/passwd");
        doc.Link(ev.Id, null);
        await documentRepo.AddAsync(doc);
        await documentRepo.SaveChangesAsync();

        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Camp talk"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest("Camp"));
        var entity = await conversationRepo.GetByIdAsync(archive.Id, conversation.Id);
        entity!.SetAudioUri("file://local.wav");
        await conversationRepo.SaveChangesAsync();

        var created = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Campfire",
            "We told stories until midnight.",
            "warm",
            1992,
            null,
            ev.Id,
            conversation.Id));

        var detail = await memories.GetDetailAsync(archive.Id, created.Id);
        detail.Should().NotBeNull();
        detail!.AudioUrl.Should().BeNull("raw storage URIs must not reach the audio player");
        detail.MediaTypes.Should().Contain("Audio");
        detail.Attachments.Should().Contain(a => a.Kind == "Document");
        detail.Attachments.Single(a => a.Kind == "Document").Url.Should().BeNull();
    }
}
