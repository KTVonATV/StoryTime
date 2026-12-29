using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Stories;

namespace StoryTime.Api.Tests;

public class StoryDeletionTests(StoryTimeApiFactory factory) : IClassFixture<StoryTimeApiFactory>
{
    [Fact]
    public async Task A_deleted_story_is_gone_from_the_archive_search_audio_and_export_until_restored()
    {
        var (client, archiveId) = await NewUserAsync();
        var story = await RecordingApiTests.ImportAsync(client, archiveId, "zanzibar.mp3");
        var detail = (await client.GetFromJsonAsync<MemoryDetailDto>($"/api/archives/{archiveId}/memories/{story.Id}"))!;
        var audio = $"/api/archives/{archiveId}/memories/{story.Id}/recordings/{detail.Recordings!.Single().Id}";
        (await client.GetAsync(audio)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ExportAsync(client)).Should().Contain("zanzibar");

        var response = await client.DeleteAsync($"/api/archives/{archiveId}/memories/{story.Id}");
        var deleted = (await response.Content.ReadFromJsonAsync<DeletedStoryDto>())!;
        deleted.ScheduledFor.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(30), TimeSpan.FromMinutes(1));

        (await client.GetAsync($"/api/archives/{archiveId}/memories/{story.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await StoriesAsync(client, archiveId)).Should().BeEmpty();
        (await client.GetAsync(audio)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ExportAsync(client)).Should().NotContain("zanzibar");
        (await client.DeleteAsync($"/api/archives/{archiveId}/memories/{story.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DeletedAsync(client, archiveId)).Should().ContainSingle(d => d.Id == story.Id);

        (await RestoreAsync(client, archiveId, story.Id)).Should().Be(HttpStatusCode.NoContent);
        (await StoriesAsync(client, archiveId)).Should().ContainSingle(m => m.Id == story.Id);
        (await client.GetAsync(audio)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DeletedAsync(client, archiveId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Only_people_who_may_edit_the_archive_can_delete_list_or_restore()
    {
        var (owner, archiveId) = await NewUserAsync();
        var (stranger, _) = await NewUserAsync();
        var story = await AddAsync(owner, archiveId, "Mine");

        (await stranger.DeleteAsync($"/api/archives/{archiveId}/memories/{story}")).IsSuccessStatusCode.Should().BeFalse();
        (await StoriesAsync(owner, archiveId)).Should().ContainSingle();
        await DeleteAsync(owner, archiveId, story);
        (await stranger.GetAsync($"/api/archives/{archiveId}/memories/deleted")).IsSuccessStatusCode.Should().BeFalse();
        (await RestoreAsync(stranger, archiveId, story)).Should().NotBe(HttpStatusCode.NoContent);
        (await StoriesAsync(owner, archiveId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Family_stops_seeing_a_deleted_story_and_sees_it_again_after_a_restore()
    {
        var (client, archiveId) = await NewUserAsync();
        var story = await AddAsync(client, archiveId, "Shared");
        var family = (await (await client.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Kin")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        // Lower case on purpose: the share keeps the type as it was sent.
        (await client.PostAsJsonAsync($"/api/archives/{archiveId}/shares",
            new CreateStoryShareRequest("memory", story, [family.Id]))).EnsureSuccessStatusCode();
        async Task<int> FeedCountAsync() =>
            (await client.GetFromJsonAsync<List<StoryShareDto>>($"/api/families/{family.Id}/feed"))!.Count;
        (await FeedCountAsync()).Should().Be(1);

        await DeleteAsync(client, archiveId, story);
        (await FeedCountAsync()).Should().Be(0);

        await RestoreAsync(client, archiveId, story);
        (await FeedCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task An_interview_goes_with_the_last_of_its_stories_and_comes_back_with_any_of_them()
    {
        var (client, archiveId) = await NewUserAsync();
        var (conversation, first, second) = await SeedInterviewAsync(archiveId, InterviewStatus.Completed);
        var transcript = $"/api/archives/{archiveId}/conversations/{conversation}";

        await DeleteAsync(client, archiveId, first);
        (await client.GetAsync(transcript)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await VisibleClaimsAsync(archiveId)).Should().BeEquivalentTo("second", "loose");

        await DeleteAsync(client, archiveId, second);
        (await client.GetAsync(transcript)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await VisibleClaimsAsync(archiveId)).Should().BeEmpty();

        await RestoreAsync(client, archiveId, first);
        (await client.GetAsync(transcript)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await VisibleClaimsAsync(archiveId)).Should().BeEquivalentTo("first", "loose");
    }

    [Fact]
    public async Task An_interview_still_under_way_is_kept()
    {
        var (client, archiveId) = await NewUserAsync();
        var (conversation, first, second) = await SeedInterviewAsync(archiveId, InterviewStatus.InProgress);
        await DeleteAsync(client, archiveId, first);
        await DeleteAsync(client, archiveId, second);
        (await client.GetAsync($"/api/archives/{archiveId}/conversations/{conversation}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task After_30_days_the_story_its_audio_and_its_interview_are_removed_for_good()
    {
        var (client, archiveId) = await NewUserAsync();
        var recorded = await RecordingApiTests.ImportAsync(client, archiveId, "old.mp3");
        var kept = await AddAsync(client, archiveId, "Kept");
        var (_, first, second) = await SeedInterviewAsync(archiveId, InterviewStatus.Completed);
        foreach (var id in new[] { recorded.Id, first, second }) await DeleteAsync(client, archiveId, id);
        string file;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
            var key = (await db.Memories.IgnoreQueryFilters().SingleAsync(m => m.Id == recorded.Id)).Recordings.Single().StorageKey;
            file = Path.Combine(scope.ServiceProvider.GetRequiredService<IConfiguration>()["MediaStorage:RootPath"]!, key);
        }

        await BackdateAsync(29, recorded.Id, first);
        await PurgeAsync();
        File.Exists(file).Should().BeTrue();
        (await DeletedAsync(client, archiveId)).Should().HaveCount(3);

        await BackdateAsync(31, recorded.Id, first);
        (await RestoreAsync(client, archiveId, first)).Should().Be(HttpStatusCode.NotFound);
        await PurgeAsync();
        File.Exists(file).Should().BeFalse();
        // The interview waits for its second story, which can still be restored.
        (await RowsAsync(archiveId)).Should().Be((2, 1, 2, 4), "the kept story has evidence of its own");

        await BackdateAsync(31, second);
        await PurgeAsync();
        (await RowsAsync(archiveId)).Should().Be((1, 0, 0, 1));
        (await StoriesAsync(client, archiveId)).Should().ContainSingle(m => m.Id == kept);
    }

    private async Task<(Guid Conversation, Guid First, Guid Second)> SeedInterviewAsync(Guid archiveId, InterviewStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        var conversation = Conversation.Create(archiveId, "Sit-down");
        conversation.AddTurn("user", "Two stories.");
        if (status == InterviewStatus.Completed) conversation.Complete();
        db.Add(conversation);
        Guid Story(string name)
        {
            var memory = Memory.Create(archiveId, name, name);
            memory.LinkConversation(conversation.Id);
            db.Add(memory);
            Claim(name, memory.Id);
            // A saved narrative that quotes the story.
            db.Add(Evidence.Create(archiveId, nameof(Narrative), Guid.NewGuid(), nameof(Memory), name, memory.Id));
            return memory.Id;
        }
        void Claim(string name, Guid? memoryId)
        {
            var fact = ExtractedFact.Create(archiveId, conversation.Id, "Story", name, 0.9);
            if (memoryId is Guid id) fact.Resolve(nameof(Memory), id);
            db.Add(fact);
            db.Add(Evidence.Create(archiveId, memoryId is null ? "Person" : nameof(Memory),
                memoryId ?? Guid.NewGuid(), "ExtractedFact", name, fact.Id));
        }
        var ids = (conversation.Id, Story("first"), Story("second"));
        Claim("loose", null);
        await db.SaveChangesAsync();
        return ids;
    }

    /// <summary>What facts and evidence still say; both must always agree.</summary>
    private async Task<List<string>> VisibleClaimsAsync(Guid archiveId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        var facts = await db.ExtractedFacts.Where(f => f.ArchiveId == archiveId).Select(f => f.Statement).ToListAsync();
        var evidence = await db.Evidence.Where(e => e.ArchiveId == archiveId).Select(e => e.Excerpt).ToListAsync();
        evidence.Distinct().Should().BeEquivalentTo(facts);
        return facts;
    }

    private async Task<(int Stories, int Interviews, int Facts, int Evidence)> RowsAsync(Guid archiveId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        return (await db.Memories.IgnoreQueryFilters().CountAsync(x => x.ArchiveId == archiveId),
            await db.Conversations.IgnoreQueryFilters().CountAsync(x => x.ArchiveId == archiveId),
            await db.ExtractedFacts.IgnoreQueryFilters().CountAsync(x => x.ArchiveId == archiveId),
            await db.Evidence.IgnoreQueryFilters().CountAsync(x => x.ArchiveId == archiveId));
    }

    private async Task BackdateAsync(int days, params Guid[] ids)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        foreach (var memory in await db.Memories.IgnoreQueryFilters().Where(m => ids.Contains(m.Id)).ToListAsync())
            memory.DeletedAt = DateTimeOffset.UtcNow.AddDays(-days);
        await db.SaveChangesAsync();
    }

    private async Task PurgeAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<StoryDeletionService>().PurgeDueAsync();
    }

    private static async Task<string> ExportAsync(HttpClient client)
    {
        using var zip = new ZipArchive(await client.GetStreamAsync("/api/me/export"), ZipArchiveMode.Read);
        var text = new System.Text.StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(entry.FullName).Append(await reader.ReadToEndAsync());
        }
        return text.ToString();
    }

    private static async Task<Guid> AddAsync(HttpClient client, Guid archiveId, string title)
    {
        var response = await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories", new CreateMemoryRequest(title, title));
        return (await response.Content.ReadFromJsonAsync<MemoryDto>())!.Id;
    }

    private static async Task DeleteAsync(HttpClient client, Guid archiveId, Guid id) =>
        (await client.DeleteAsync($"/api/archives/{archiveId}/memories/{id}")).EnsureSuccessStatusCode();

    private static async Task<HttpStatusCode> RestoreAsync(HttpClient client, Guid archiveId, Guid id) =>
        (await client.PostAsync($"/api/archives/{archiveId}/memories/{id}/restore", null)).StatusCode;

    private static async Task<List<MemoryDto>> StoriesAsync(HttpClient client, Guid archiveId) =>
        (await client.GetFromJsonAsync<List<MemoryDto>>($"/api/archives/{archiveId}/memories"))!;

    private static async Task<List<DeletedStoryDto>> DeletedAsync(HttpClient client, Guid archiveId) =>
        (await client.GetFromJsonAsync<List<DeletedStoryDto>>($"/api/archives/{archiveId}/memories/deleted"))!;

    private async Task<(HttpClient Client, Guid ArchiveId)> NewUserAsync()
    {
        var client = factory.CreateClient();
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, $"story_{Guid.NewGuid():N}@example.com", "Teller");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.DefaultArchiveId!.Value);
    }
}
