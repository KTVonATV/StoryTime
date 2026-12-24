using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Tests;

public class MemoirServiceTests
{
    [Fact]
    public async Task BuildAsync_EmptyArchive_IsEmpty_WithPremiumNote()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memoir = sp.GetRequiredService<MemoirService>();

        var archive = await archives.CreateAsync("owner-memoir", new CreateArchiveRequest("Life of Ada", "Ada"));
        var doc = await memoir.BuildAsync(archive.Id);

        doc.IsEmpty.Should().BeTrue();
        doc.SubjectName.Should().Be("Ada");
        doc.Chapters.Should().BeEmpty();
        doc.PremiumNote.Should().Contain("coming soon");
    }

    [Fact]
    public async Task BuildAsync_AndPdf_RespectScope_AllVsTopicVsSelected()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var memoir = sp.GetRequiredService<MemoirService>();

        var archive = await archives.CreateAsync("owner-memoir-2", new CreateArchiveRequest("Life of Sam", "Sam"));
        var lake = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Summers at the lake", "We fished until dusk.", Year: 1972));
        var wedding = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Wedding day", "Vows under the oak.", Year: 1988));
        _ = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("School play", "I forgot my lines.", Year: 1965));

        var all = await memoir.BuildAsync(archive.Id);
        all.IsEmpty.Should().BeFalse();
        all.Chapters.Should().HaveCount(3);

        var topic = await memoir.BuildAsync(archive.Id, new MemoirScopeRequest(Topic: "lake"));
        topic.Chapters.Should().HaveCount(1);
        topic.Chapters[0].Title.Should().Be("Summers at the lake");

        var selected = await memoir.BuildAsync(archive.Id, new MemoirScopeRequest(MemoryIds: [wedding.Id]));
        selected.Chapters.Should().HaveCount(1);
        selected.Chapters[0].MemoryId.Should().Be(wedding.Id);

        var decade = await memoir.BuildAsync(archive.Id, new MemoirScopeRequest(Decade: 1970));
        decade.Chapters.Select(c => c.Title).Should().Equal("Summers at the lake");

        var pdf = await memoir.GeneratePdfAsync(archive.Id, new MemoirScopeRequest(MemoryIds: [lake.Id]));
        pdf.Length.Should().BeGreaterThan(500);
        pdf[0].Should().Be(0x25);
        pdf[1].Should().Be((byte)'P');
        pdf[2].Should().Be((byte)'D');
        pdf[3].Should().Be((byte)'F');

        var html = await memoir.GeneratePrintHtmlAsync(archive.Id);
        html.Should().Contain("A Life Story");
        html.Should().Contain("Summers at the lake");
        html.Should().Contain("@media print");
        html.Should().Contain("window.print()");
    }


    [Fact]
    public async Task BuildAsync_IncludesOwnedMemory_WithOutboundStoryShare()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var archiveRepo = sp.GetRequiredService<IArchiveRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var shareRepo = sp.GetRequiredService<IStoryShareRepository>();
        var memoir = sp.GetRequiredService<MemoirService>();

        const string ownerId = "owner-memoir-shared";
        var archive = await archives.CreateAsync(ownerId, new CreateArchiveRequest("Life of Jordan", "Jordan"));
        var memory = await memories.CreateAsync(archive.Id, new CreateMemoryRequest(
            "Shared but still mine",
            "Told at the reunion, still privately owned.",
            Year: 1991));

        var family = Archive.Create("Jordan Kin", ownerId, kind: ArchiveKind.Family);
        await archiveRepo.AddAsync(family);
        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        await archiveRepo.SaveChangesAsync();

        await shareRepo.AddAsync(StoryShare.Create(
            archive.Id,
            "Memory",
            memory.Id,
            family.Id,
            ownerId,
            memory.Title,
            "Told at the reunion"));
        await shareRepo.SaveChangesAsync();

        var outgoing = await shareRepo.ListForSourceAsync(archive.Id);
        outgoing.Should().ContainSingle(s => s.SourceEntityId == memory.Id);

        var doc = await memoir.BuildAsync(archive.Id);

        doc.IsEmpty.Should().BeFalse();
        doc.Chapters.Should().ContainSingle(c => c.MemoryId == memory.Id && c.Title == "Shared but still mine");
        doc.ScopeSummary.Should().Contain("All privately owned stories");
    }

    [Fact]
    public async Task GeneratePdfAsync_EmptyScope_Throws()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memoir = sp.GetRequiredService<MemoirService>();
        var archive = await archives.CreateAsync("owner-memoir-3", new CreateArchiveRequest("Empty", "Pat"));

        var act = async () => await memoir.GeneratePdfAsync(archive.Id);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Record with Aria*");
    }

    [Fact]
    public async Task BuildAsync_ScopeSummary_IncludesChapterCountOnce()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var memoir = sp.GetRequiredService<MemoirService>();

        var archive = await archives.CreateAsync("owner-memoir-scope", new CreateArchiveRequest("Life of Pat", "Pat"));
        _ = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("First day of school", "Dad walked me to the bus stop.", Year: 1992));
        _ = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Lake day with Mom", "We swam until dusk.", Year: 1995));

        var doc = await memoir.BuildAsync(archive.Id);

        doc.ScopeSummary.Should().Be("All privately owned stories · 2 chapters");
        doc.ScopeSummary.Split("chapters", StringSplitOptions.None).Should().HaveCount(2); // one occurrence → two fragments
        doc.TableOfContents.Should().Contain(e => e.Title == "First day of school" && e.PeriodLabel == "1992" && e.Decade == 1990);
    }

    [Fact]
    public async Task GeneratePrintHtmlAsync_SeparatesTitleFromYearAndDecade()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var memoir = sp.GetRequiredService<MemoirService>();

        var archive = await archives.CreateAsync("owner-memoir-toc", new CreateArchiveRequest("Life of Sam", "Sam"));
        _ = await memories.CreateAsync(archive.Id, new CreateMemoryRequest("First day of school", "Dad walked me to the bus stop.", Year: 1992));

        var html = await memoir.GeneratePrintHtmlAsync(archive.Id);

        html.Should().Contain("<strong>First day of school</strong> <span");
        html.Should().NotContain("</strong>1992");
        html.Should().NotContain("school1992");
        html.Should().Contain("1992 · 1990s");
        // Scope line on title page uses DescribeScope once (middot may be HTML-encoded).
        html.Should().Match(s => s.Contains("All privately owned stories · 1 chapter")
            || s.Contains("All privately owned stories &#183; 1 chapter"));
        html.Should().NotContain("1 chapter · 1 chapter");
        html.Should().NotContain("1 chapter &#183; 1 chapter");
    }

}
