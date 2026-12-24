using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

public class PhotoInterviewLoopTests
{
    [Fact]
    public async Task Plan_skips_excluded_photos_and_uses_event_questions()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var first = await media.ImportLocalAsync(archive.Id, "p1", "Picnic", "http://example/a.jpg", new DateTimeOffset(1985, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var second = await media.ImportLocalAsync(archive.Id, "p2", "Travel", "http://example/b.jpg", new DateTimeOffset(1990, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var plan = await engine.PlanPhotoInterviewAsync(archive.Id);
        plan.MediaAssetId.Should().NotBeNull();
        plan.Questions.Should().NotBeEmpty();
        plan.Questions.Should().NotContain(q => q.Contains("voice", StringComparison.OrdinalIgnoreCase));
        plan.Questions[0].Should().Contain("picture");

        var next = await engine.PlanPhotoInterviewAsync(archive.Id, excludeMediaIds: [plan.MediaAssetId!.Value]);
        next.MediaAssetId.Should().NotBeNull();
        next.MediaAssetId!.Value.Should().NotBe(plan.MediaAssetId!.Value);
        new[] { first.Id, second.Id }.Should().Contain(next.MediaAssetId.Value);

        var exhausted = await engine.PlanPhotoInterviewAsync(archive.Id, excludeMediaIds: [first.Id, second.Id]);
        exhausted.MediaAssetId.Should().BeNull();
        exhausted.Questions.Should().Contain(PhotoInterviewLanguage.ExhaustedMessage);
    }

    [Fact]
    public async Task Skip_turns_do_not_create_facts_and_story_marks_photo_used()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var conversations = sp.GetRequiredService<ConversationService>();
        var engine = sp.GetRequiredService<CuriosityEngine>();
        var mediaRepo = sp.GetRequiredService<StoryTime.Domain.Repositories.IMediaAssetRepository>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var asset = await media.ImportLocalAsync(archive.Id, "camp-1", "Camp", "http://example/camp.jpg", new DateTimeOffset(1988, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Photo: Camp", asset.Id));
        await conversations.StartAsync(archive.Id, conversation.Id);
        (await mediaRepo.GetByIdAsync(archive.Id, asset.Id))!.UsedInInterview.Should().BeFalse();

        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "another picture"));
        (await mediaRepo.GetByIdAsync(archive.Id, asset.Id))!.UsedInInterview.Should().BeFalse();

        await conversations.CompleteAsync(archive.Id, conversation.Id, new CompleteConversationRequest(null));
        var skipResult = await engine.ProcessInterviewAsync(archive.Id, conversation.Id);
        skipResult.Facts.Should().BeEmpty();

        var told = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Photo: Camp 2", asset.Id));
        await conversations.StartAsync(archive.Id, told.Id);
        await conversations.AddTurnAsync(archive.Id, told.Id, new AddTurnRequest("user", "In 1988 my father Robert took this at camp by the lake."));
        (await mediaRepo.GetByIdAsync(archive.Id, asset.Id))!.UsedInInterview.Should().BeTrue();
    }

    [Fact]
    public async Task Import_can_tag_google_and_apple_providers()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<MediaService>();
        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var google = await media.ImportLocalAsync(archive.Id, "g-1", "Picker shot", "http://example/g.jpg", DateTimeOffset.UtcNow, provider: "GooglePhotos");
        google.Provider.Should().Be("GooglePhotos");
        var apple = await media.ImportLocalAsync(archive.Id, "a-1", "Device shot", "http://example/a.jpg", DateTimeOffset.UtcNow, provider: "ApplePhotos");
        apple.Provider.Should().Be("ApplePhotos");
        var list = await media.ListAsync(archive.Id);
        list.Should().ContainSingle(m => m.ExternalId == "g-1");
    }
}
