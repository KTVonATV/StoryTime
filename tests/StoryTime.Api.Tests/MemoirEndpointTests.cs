using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class MemoirEndpointTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;

    public MemoirEndpointTests(StoryTimeApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, Guid ArchiveId)> AuthenticatedClientAsync(string? displayName = null)
    {
        var client = _factory.CreateClient();
        var email = $"memoir_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, displayName ?? "Memoir User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    [Fact]
    public async Task Owner_Can_Preview_DownloadPdf_And_Print()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var create = await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Campfire night", "We told stories until the embers faded.", "cozy", 1991));
        create.EnsureSuccessStatusCode();

        var preview = await client.GetFromJsonAsync<MemoirDocumentDto>($"/api/archives/{archiveId}/memoir");
        preview.Should().NotBeNull();
        preview!.IsEmpty.Should().BeFalse();
        preview.Chapters.Should().Contain(c => c.Title == "Campfire night");

        var pdf = await client.GetAsync($"/api/archives/{archiveId}/memoir.pdf");
        pdf.StatusCode.Should().Be(HttpStatusCode.OK);
        pdf.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        bytes.Length.Should().BeGreaterThan(100);
        System.Text.Encoding.ASCII.GetString(bytes.AsSpan(0, 4)).Should().Be("%PDF");

        var print = await client.GetAsync($"/api/archives/{archiveId}/memoir/print");
        print.EnsureSuccessStatusCode();
        var html = await print.Content.ReadAsStringAsync();
        html.Should().Contain("Campfire night");
        html.Should().Contain("@media print");

        var scoped = await client.GetFromJsonAsync<MemoirDocumentDto>(
            $"/api/archives/{archiveId}/memoir?topic=campfire");
        scoped!.Chapters.Should().ContainSingle();
    }

    [Fact]
    public async Task EmptyArchive_Pdf_ReturnsBadRequest()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var preview = await client.GetFromJsonAsync<MemoirDocumentDto>($"/api/archives/{archiveId}/memoir");
        preview!.IsEmpty.Should().BeTrue();

        var pdf = await client.GetAsync($"/api/archives/{archiveId}/memoir.pdf");
        pdf.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
