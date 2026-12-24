using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;

namespace StoryTime.Application.Tests;

public class PhotoInferenceServiceTests
{
    [Fact]
    public async Task Infer_WithoutBytes_FallsBackToMetadata_Honestly()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<IMediaAssetRepository>();
        var inference = sp.GetRequiredService<PhotoInferenceService>();

        var archive = await archives.CreateAsync("owner-photo-1", new CreateArchiveRequest("Life of Ada", "Ada"));
        var asset = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "lake-1972.jpg", "Lake day", "image/jpeg",
            new DateTimeOffset(1972, 7, 4, 12, 0, 0, TimeSpan.Zero));
        asset.UpdateMetadata("Lake day", "Family picnic", "Clear Lake", asset.CapturedAt);
        await media.AddAsync(asset);
        await media.SaveChangesAsync();

        var dto = await inference.InferAsync(archive.Id, asset.Id);

        dto.VisionAvailable.Should().BeFalse();
        dto.VisionNote.Should().NotBeNullOrWhiteSpace();
        dto.Date.Should().NotBeNull();
        dto.Date!.Source.Should().Be("metadata");
        dto.Date.Year.Should().Be(1972);
        dto.Place.Should().NotBeNull();
        dto.Place!.SuggestedLabel.Should().Be("Clear Lake");
        dto.InterviewPrompts.Should().NotBeEmpty();
        dto.InterviewPrompts.Should().Contain(p => p.Contains("Clear Lake", StringComparison.OrdinalIgnoreCase)
            || p.Contains("picture", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Accept_LinksExistingPerson_AndUpdatesCapturedAt_WithoutInventingNames()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var media = sp.GetRequiredService<IMediaAssetRepository>();
        var inference = sp.GetRequiredService<PhotoInferenceService>();

        var archive = await archives.CreateAsync("owner-photo-2", new CreateArchiveRequest("Life of Sam", "Sam"));
        var dad = await people.CreateAsync(archive.Id, new CreatePersonRequest("Dad"));
        var asset = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "porch.png", "Porch", "image/png");
        await media.AddAsync(asset);
        await media.SaveChangesAsync();

        var updated = await inference.AcceptAsync(archive.Id, new AcceptPhotoInferenceRequest(
            asset.Id,
            AcceptDate: true,
            Year: 1981,
            Month: 6,
            Day: 15,
            AcceptPlace: true,
            PlaceLabel: "Front porch",
            CreatePlace: true,
            LinkPersonIds: [dad.Id]));

        updated.CapturedAt.Should().NotBeNull();
        updated.CapturedAt!.Value.Year.Should().Be(1981);
        updated.LocationLabel.Should().Be("Front porch");
        updated.TaggedPersonIds.Should().Contain(dad.Id);

        var act = async () => await inference.AcceptAsync(archive.Id, new AcceptPhotoInferenceRequest(
            asset.Id,
            CreatePersonNames: ["woman in red"]));
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*description*");
    }

    [Fact]
    public async Task Infer_WithVisionStub_ParsesPeopleAndMatchesArchive()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.RemoveAll<IAiVisionProvider>();
            services.RemoveAll<IMediaContentReader>();
            services.AddSingleton<IAiVisionProvider, StubVisionProvider>();
            services.AddSingleton<IMediaContentReader, TinyJpegContentReader>();
        });

        var archives = sp.GetRequiredService<ArchiveService>();
        var people = sp.GetRequiredService<PersonService>();
        var media = sp.GetRequiredService<IMediaAssetRepository>();
        var inference = sp.GetRequiredService<PhotoInferenceService>();

        var archive = await archives.CreateAsync("owner-photo-3", new CreateArchiveRequest("Life of Jordan", "Jordan"));
        var elena = await people.CreateAsync(archive.Id, new CreatePersonRequest("Elena Lee", GivenName: "Elena", FamilyName: "Lee"));
        var asset = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "reunion.jpg", "Reunion", "image/jpeg");
        await media.AddAsync(asset);
        await media.SaveChangesAsync();

        var dto = await inference.InferAsync(archive.Id, asset.Id);

        dto.VisionAvailable.Should().BeTrue();
        dto.SceneSummary.Should().Contain("picnic");
        dto.People.Should().Contain(p => p.MatchedPersonId == elena.Id && p.MatchKind == "Existing");
        dto.People.Should().Contain(p => p.MatchKind == "Description");
        dto.InterviewPrompts.Should().Contain(p => p.Contains("left", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Elena", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LooksLikeRoleNotName_DistinguishesRolesFromNames()
    {
        PhotoInferenceService.LooksLikeRoleNotName("woman in red").Should().BeTrue();
        PhotoInferenceService.LooksLikeRoleNotName("boy with bike").Should().BeTrue();
        PhotoInferenceService.LooksLikeRoleNotName("Elena").Should().BeFalse();
        PhotoInferenceService.LooksLikeRoleNotName("Mom").Should().BeFalse();
    }

    private sealed class StubVisionProvider : IAiVisionProvider
    {
        public string ProviderName => "StubVision";

        public Task<AiVisionResult> DescribeAsync(AiVisionRequest request, CancellationToken ct = default)
        {
            const string json = """
                {
                  "scene": "A family picnic under oak trees.",
                  "date": { "label": "summer", "year": null, "month": 7, "day": null, "confidence": 0.4 },
                  "place": { "label": "park", "confidence": 0.5 },
                  "people": [
                    { "name": "Elena", "confidence": 0.8, "note": "on the left" },
                    { "name": "boy with bike", "confidence": 0.6, "note": "foreground" }
                  ],
                  "prompts": [
                    "Who is standing on the left next to Elena?",
                    "Was this the cabin picnic or a city park?"
                  ]
                }
                """;
            return Task.FromResult(new AiVisionResult(true, json));
        }
    }

    internal sealed class TinyJpegContentReader : IMediaContentReader
    {
        // Minimal JPEG (1x1) so Infer sees bytes.
        private static readonly byte[] Jpeg =
        [
            0xFF, 0xD8, 0xFF, 0xD9
        ];

        public Task<MediaContentBytes?> GetContentAsync(Guid archiveId, Guid mediaId, CancellationToken ct = default) =>
            Task.FromResult<MediaContentBytes?>(new MediaContentBytes(Jpeg, "image/jpeg", "tiny.jpg"));
    }
}

public class PhotoInferenceUnavailableCopyTests
{
    private sealed class FailingVisionProvider : IAiVisionProvider
    {
        public string ProviderName => "Ollama";

        public Task<AiVisionResult> DescribeAsync(AiVisionRequest request, CancellationToken ct = default) =>
            Task.FromResult(new AiVisionResult(
                false,
                null,
                "Ollama vision failed (400). Use a vision-capable model (e.g. llava) or switch providers. {\"error\":\"Multimodal data provided, but model does not support multimodal requests.\"}"));
    }

    [Fact]
    public async Task Vision_failure_shows_plain_fallback_not_raw_provider_error()
    {
        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.RemoveAll<IAiVisionProvider>();
            services.RemoveAll<IMediaContentReader>();
            services.AddSingleton<IAiVisionProvider, FailingVisionProvider>();
            services.AddSingleton<IMediaContentReader, PhotoInferenceServiceTests.TinyJpegContentReader>();
        });
        var archives = sp.GetRequiredService<ArchiveService>();
        var media = sp.GetRequiredService<IMediaAssetRepository>();
        var inference = sp.GetRequiredService<PhotoInferenceService>();

        var archive = await archives.CreateAsync("owner-photo-54", new CreateArchiveRequest("Life", "Ada"));
        var asset = MediaAsset.Create(archive.Id, MediaProviderKind.Local, "coast.jpg", "Coast", "image/jpeg",
            new DateTimeOffset(1998, 6, 1, 12, 0, 0, TimeSpan.Zero));
        await media.AddAsync(asset);
        await media.SaveChangesAsync();

        var dto = await inference.InferAsync(archive.Id, asset.Id);

        dto.VisionAvailable.Should().BeFalse();
        dto.VisionNote.Should().Be(PhotoInferenceService.VisionUnavailableCopy);
        dto.VisionNote.Should().NotContain("Ollama").And.NotContain("{").And.NotContain("400");
        dto.Date.Should().NotBeNull("metadata date is still offered as the fallback");
    }
}
