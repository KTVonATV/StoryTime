using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api.Tests;

public class AccountExportTests(StoryTimeApiFactory factory) : IClassFixture<StoryTimeApiFactory>
{
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    [Fact]
    public async Task Account_export_holds_the_account_every_owned_archive_and_photo_files()
    {
        var (client, archiveId, email) = await AuthedAsync("Zoë Export");
        await PostAsync<FamilyDto>(client, "/api/families", new CreateFamilyRequest("../../Export Family"));

        var photo = await UploadAsync(client, archiveId, "../Lake day.png");
        await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("immich-1", "On my own server", "http://immich.example/1", Provider: "Immich"));

        var belief = await PostAsync<BeliefDto>(client, $"/api/archives/{archiveId}/beliefs",
            new CreateBeliefRequest("Work", "The first version"));
        (await client.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs/{belief.Id}/evolve",
            new EvolveBeliefRequest("The second version"))).EnsureSuccessStatusCode();

        // An interview still in progress has turns but no transcript yet.
        var talk = await PostAsync<ConversationDto>(client, $"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Unfinished talk"));
        (await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{talk.Id}/turns",
            new AddTurnRequest("user", "Words from an unfinished interview"))).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
            var gap = KnowledgeGap.Create(archiveId, "Answered gap", "Already answered", KnowledgeGapPriority.Low);
            gap.Resolve();
            db.Add(gap);
            var library = PhotoLibraryConnection.Create(archiveId, MediaProviderKind.Immich);
            library.Connect("http://immich.example", "IMMICH-SECRET-KEY", null);
            db.Add(library);
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/me/export");
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(), ZipArchiveMode.Read);

        zip.Entries.Should().Contain(e => e.FullName == "README.txt");
        zip.Entries.Count(e => e.FullName.EndsWith("/lifegraph.json")).Should().Be(2, "one personal archive and one owned family");
        zip.Entries.Should().NotContain(e => e.FullName.Contains(".."));

        var account = Read(zip, "account.json");
        account.Should().Contain(email).And.Contain("5551234567").And.Contain("Zoë Export").And.Contain("Export Family")
            .And.Contain("AiTrialStartedAt", "the AI plan is part of the account");

        var folder = Folder(zip, archiveId);
        var records = Read(zip, folder + "lifegraph.json");
        records.Should().Contain("The first version").And.Contain("The second version")
            .And.Contain("Words from an unfinished interview")
            .And.Contain("Answered gap")
            .And.Contain("http://immich.example");

        using var photos = JsonDocument.Parse(Read(zip, folder + "photos.json"));
        var stored = photos.RootElement.EnumerateArray().Single(p => p.GetProperty("MediaId").GetGuid() == photo.Id);
        var file = stored.GetProperty("File").GetString()!;
        file.Should().StartWith("photos/").And.EndWith(".png");
        ReadBytes(zip, folder + file).Should().Equal(TinyPng);
        photos.RootElement.EnumerateArray().Single(p => p.GetProperty("Title").GetString() == "On my own server")
            .GetProperty("NotIncluded").GetString().Should().Contain("Immich");

        // Nothing that would let someone else sign in or open a photo library.
        var all = string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".json")).Select(e => Read(zip, e.FullName)));
        all.Should().NotContain("IMMICH-SECRET-KEY").And.NotContain("PasswordHash").And.NotContain("SecurityStamp");
    }

    [Fact]
    public async Task Account_export_leaves_out_archives_the_account_does_not_own()
    {
        var (owner, ownerArchive, _) = await AuthedAsync("Owner");
        var family = await PostAsync<FamilyDto>(owner, "/api/families", new CreateFamilyRequest("Not mine"));
        await owner.PostAsJsonAsync($"/api/archives/{ownerArchive}/places", new CreatePlaceRequest("Owner secret place"));

        var (member, memberArchive, memberEmail) = await AuthedAsync("Member");
        var invite = await PostAsync<FamilyMembershipDto>(owner, $"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail));
        (await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(invite.Id))).EnsureSuccessStatusCode();

        using var zip = new ZipArchive(await member.GetStreamAsync("/api/me/export"), ZipArchiveMode.Read);
        zip.Entries.Where(e => e.FullName.EndsWith("/lifegraph.json")).Should().ContainSingle()
            .Which.FullName.Should().Contain(memberArchive.ToString("N")[..8]);
        Read(zip, "account.json").Should().Contain("Not mine", "the membership itself is the member's data");
    }

    [Fact]
    public async Task A_photo_whose_file_is_gone_does_not_stop_the_export()
    {
        var (client, archiveId, _) = await AuthedAsync("Missing");
        var photo = await UploadAsync(client, archiveId, "gone.png");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
            var asset = await db.MediaAssets.SingleAsync(m => m.Id == photo.Id);
            asset.SetStorageKey($"{archiveId:D}/not-there.png");
            await db.SaveChangesAsync();
        }

        using var zip = new ZipArchive(await client.GetStreamAsync("/api/me/export"), ZipArchiveMode.Read);
        Read(zip, Folder(zip, archiveId) + "photos.json").Should().Contain("no file for this photo");
    }

    [Fact]
    public async Task Account_export_needs_a_signed_in_user()
    {
        var response = await factory.CreateClient().GetAsync("/api/me/export");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// "All data" has to stay true. A new table fails here until someone adds it to the export
    /// (or, for a table that holds nothing of the person's, to the list below).
    /// </summary>
    [Fact]
    public void Every_table_is_exported_or_deliberately_left_out()
    {
        Type[] exported =
        [
            typeof(ApplicationUser), typeof(UserSettings), typeof(FamilyMembership), typeof(Archive), typeof(Person),
            typeof(Relationship), typeof(Place), typeof(Organization), typeof(LifeEvent), typeof(Belief), typeof(Goal),
            typeof(Memory), typeof(Conversation), typeof(MediaAsset), typeof(KnowledgeGap), typeof(Evidence),
            typeof(Narrative), typeof(ExtractedFact), typeof(CoverageSnapshot), typeof(DocumentAsset),
            typeof(StoryShare), typeof(PhotoLibraryConnection)
        ];
        Type[] leftOut = [typeof(SystemSetting)]; // site-wide, not personal

        using var scope = factory.Services.CreateScope();
        var tables = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>().Model.GetEntityTypes()
            .Where(t => !t.IsOwned())
            .Select(t => t.ClrType)
            .Where(t => t.Namespace?.StartsWith("StoryTime.") == true);
        tables.Should().BeEquivalentTo(exported.Concat(leftOut));
    }

    [Theory]
    [InlineData("../../etc/passwd", "etc passwd")]
    [InlineData("Rosa's Life", "Rosa's Life")]
    [InlineData("José: 1950/60", "José 1950 60")]
    [InlineData(" ... ", "fallback")]
    [InlineData(null, "fallback")]
    public void Export_names_are_safe_file_names(string? title, string expected) =>
        ExportService.SafeName(title, "fallback").Should().Be(expected);

    private static string Folder(ZipArchive zip, Guid archiveId) =>
        zip.Entries.Single(e => e.FullName.EndsWith($"-{archiveId.ToString("N")[..8]}/lifegraph.json")).FullName[..^"lifegraph.json".Length];

    private static string Read(ZipArchive zip, string name) => System.Text.Encoding.UTF8.GetString(ReadBytes(zip, name));

    private static byte[] ReadBytes(ZipArchive zip, string name)
    {
        using var stream = zip.GetEntry(name)!.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<MediaAssetDto> UploadAsync(HttpClient client, Guid archiveId, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(TinyPng);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(part, "files", fileName);
        var upload = await client.PostAsync($"/api/archives/{archiveId}/media/upload", form);
        upload.EnsureSuccessStatusCode();
        return (await upload.Content.ReadFromJsonAsync<List<MediaAssetDto>>())!.Single();
    }

    private async Task<(HttpClient Client, Guid ArchiveId, string Email)> AuthedAsync(string name)
    {
        var client = factory.CreateClient();
        var email = $"export_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, name);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.DefaultArchiveId!.Value, email);
    }
}
