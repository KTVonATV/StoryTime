using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Api.Tests;

public class SiteFixesTests(StoryTimeApiFactory factory) : IClassFixture<StoryTimeApiFactory>
{
    private async Task<(HttpClient Client, Guid ArchiveId, string Email)> SignedUpAsync()
    {
        var client = factory.CreateClient();
        var email = $"fix_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Fix User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.DefaultArchiveId!.Value, email);
    }

    [Fact]
    public async Task Person_keeps_the_biography_and_notes_typed_when_added()
    {
        var (client, archiveId, _) = await SignedUpAsync();
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/people",
            new CreatePersonRequest("Sam", Biography: "Sailor", Notes: "Ask about boats"));
        created.EnsureSuccessStatusCode();

        var sam = (await client.GetFromJsonAsync<List<PersonDto>>($"/api/archives/{archiveId}/people"))!
            .Single(p => p.DisplayName == "Sam");
        sam.Biography.Should().Be("Sailor");
        sam.Notes.Should().Be("Ask about boats");
    }

    [Fact]
    public async Task Story_text_can_be_corrected_and_stays_when_only_the_title_changes()
    {
        var (client, archiveId, _) = await SignedUpAsync();
        var memory = (await (await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Harbor", "We saled."))).Content.ReadFromJsonAsync<MemoryDto>())!;
        var url = $"/api/archives/{archiveId}/memories/{memory.Id}";

        (await client.PutAsJsonAsync(url, new UpdateMemoryRequest("Harbor", Content: "We sailed."))).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(url, new UpdateMemoryRequest("The harbor"))).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(url, new UpdateMemoryRequest("The harbor", Content: " "))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);

        var saved = (await client.GetFromJsonAsync<MemoryDetailDto>(url))!;
        saved.Title.Should().Be("The harbor");
        saved.Content.Should().Be("We sailed.");
    }

    [Fact]
    public async Task Archive_reports_its_time_zone()
    {
        var (client, archiveId, _) = await SignedUpAsync();
        (await client.PutAsJsonAsync($"/api/archives/{archiveId}/settings",
            new UpdateArchiveSettingsRequest(TimeZoneId: "America/Chicago"))).EnsureSuccessStatusCode();

        (await client.GetFromJsonAsync<List<ArchiveDto>>("/api/archives"))!
            .Single(a => a.Id == archiveId).TimeZoneId.Should().Be("America/Chicago");
    }

    [Fact]
    public async Task Inviting_again_changes_the_role_and_home_lists_only_joined_families()
    {
        var (owner, _, _) = await SignedUpAsync();
        var (guest, _, guestEmail) = await SignedUpAsync();
        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Hills")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;

        async Task<FamilyMembershipDto> Invite(string role)
        {
            var response = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites", new FamilyInviteRequest(guestEmail, role));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        }

        var first = await Invite("Contributor");
        var second = await Invite("Viewer");
        second.Id.Should().Be(first.Id);
        second.InviteEmailSent.Should().BeFalse("no mail server is set up in this test");
        (await owner.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members"))!
            .Single(m => m.Status == "Invited").Role.Should().Be("Viewer");

        (await guest.GetFromJsonAsync<HomeFeedDto>("/api/me/home-feed"))!.Families.Should().BeEmpty();
        (await guest.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(first.Id))).EnsureSuccessStatusCode();
        (await guest.GetFromJsonAsync<HomeFeedDto>("/api/me/home-feed"))!.Families.Should().ContainSingle();
    }

    [Fact]
    public async Task Reset_with_a_weak_password_names_the_rule_not_the_link()
    {
        var (client, _, email) = await SignedUpAsync();
        var forgot = await (await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email)))
            .Content.ReadFromJsonAsync<ForgotPasswordResponse>();

        async Task<string> Error(string token)
        {
            var response = await client.PostAsJsonAsync("/api/auth/reset-password",
                new ResetPasswordRequest(email, token, "alllowercase"));
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
        }

        (await Error(forgot!.ResetToken!)).Should().Contain("digit");
        (await Error("not-the-token")).Should().Be("Invalid or expired reset link.");
    }

    [Fact]
    public async Task Without_ai_the_coverage_question_is_a_real_question()
    {
        var (client, archiveId, _) = await SignedUpAsync();
        foreach (var year in new[] { 1966, 1984 })
            await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories", new CreateMemoryRequest("Day", "A day.", Year: year));

        var prompts = await (await client.PostAsync($"/api/archives/{archiveId}/coverage/prompts/refresh", null))
            .Content.ReadFromJsonAsync<CoveragePromptsDto>();
        prompts!.MissingDecades.Should().NotBeEmpty();
        prompts.MissingDecades.Should().OnlyContain(p => !p.NextPrompt.Contains("deterministic"));
    }

    [Fact]
    public async Task Upload_uses_the_camera_date_and_keeps_none_when_there_is_none()
    {
        var (client, archiveId, _) = await SignedUpAsync();
        async Task<MediaAssetDto> Upload(string name, byte[] bytes)
        {
            using var form = new MultipartFormDataContent();
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(part, "files", name);
            var response = await client.PostAsync($"/api/archives/{archiveId}/media/upload", form);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<List<MediaAssetDto>>())!.Single();
        }

        (await Upload("dated.jpg", JpegTakenAt("1987:06:05 10:20:30"))).CapturedAt
            .Should().Be(new DateTimeOffset(1987, 6, 5, 10, 20, 30, TimeSpan.Zero));
        (await Upload("plain.jpg", [0xFF, 0xD8, 0xFF, 0xD9])).CapturedAt.Should().BeNull();
    }

    [Fact]
    public void Damaged_camera_data_is_ignored()
    {
        var jpeg = JpegTakenAt("1987:06:05 10:20:30");
        ExifDateTaken.Read(jpeg).Should().NotBeNull();
        ExifDateTaken.Read(JpegTakenAt("0000:00:00 00:00:00")).Should().BeNull();
        for (var length = 0; length < jpeg.Length; length++)
            ExifDateTaken.Read(jpeg.AsSpan(0, length)).Should().BeNull();
        for (var i = 0; i < jpeg.Length; i++)
        {
            var broken = (byte[])jpeg.Clone();
            broken[i] = 0xFF;
            FluentActions.Invoking(() => ExifDateTaken.Read(broken)).Should().NotThrow();
        }
    }

    private static byte[] JpegTakenAt(string date)
    {
        using var tiff = new MemoryStream();
        using var w = new BinaryWriter(tiff);
        w.Write("II"u8);
        w.Write((ushort)42);
        w.Write(8u);
        w.Write((ushort)1); // First directory: one entry, pointing at the camera data.
        w.Write((ushort)0x8769);
        w.Write((ushort)4);
        w.Write(1u);
        w.Write(26u);
        w.Write(0u);
        w.Write((ushort)1); // Camera data: one entry, the date, stored right after it.
        w.Write((ushort)0x9003);
        w.Write((ushort)2);
        w.Write(20u);
        w.Write(44u);
        w.Write(0u);
        w.Write(Encoding.ASCII.GetBytes(date + "\0"));

        var length = 2 + 6 + (int)tiff.Length;
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8, .. tiff.ToArray()];
    }
}
