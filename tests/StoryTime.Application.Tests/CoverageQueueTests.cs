using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Application.Tests;

public class CoverageQueueTests
{
    static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<StoryTimeDbContext>(o => o.UseInMemoryDatabase("coverage-queue-" + Guid.NewGuid()));
        services.AddScoped<IKnowledgeGapRepository, KnowledgeGapRepository>();
        services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        services.AddScoped<IEmailSender, LoggingEmailSender>();
        services.AddScoped<IEmailSettingsProvider, StaticEmailSettings>();
        services.AddSingleton(Options.Create(new SiteOptions()));
        services.AddScoped<SiteBrandService>();
        services.AddScoped<KnowledgeGapService>();
        return services.BuildServiceProvider();
    }

    sealed class StaticEmailSettings : IEmailSettingsProvider
    {
        public Task<EmailOptions> GetEffectiveAsync(CancellationToken ct = default) =>
            Task.FromResult(new EmailOptions { PublicWebUrl = "https://stories.example.test" });
    }

    [Fact]
    public async Task Queue_orders_active_ahead_of_later_and_next_is_highest_priority()
    {
        await using var sp = Build();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var svc = sp.GetRequiredService<KnowledgeGapService>();
        var archiveId = Guid.NewGuid();
        var low = KnowledgeGap.Create(archiveId, "Low topic", "desc", KnowledgeGapPriority.Low, "Low Q?");
        var high = KnowledgeGap.Create(archiveId, "High topic", "desc", KnowledgeGapPriority.Critical, "High Q?");
        var later = KnowledgeGap.Create(archiveId, "Later topic", "desc", KnowledgeGapPriority.High, "Later Q?");
        later.Defer();
        await gaps.AddAsync(low);
        await gaps.AddAsync(high);
        await gaps.AddAsync(later);
        await gaps.SaveChangesAsync();

        var queue = await svc.GetQueueAsync(archiveId);
        queue.Next!.Id.Should().Be(high.Id);
        queue.Active.Select(g => g.Id).Should().Equal(high.Id, low.Id);
        queue.Later.Should().ContainSingle(g => g.Id == later.Id);
        queue.Next.InterviewPath.Should().Contain(high.Id.ToString("D"));
    }

    [Fact]
    public void LooksSatisfied_matches_topic_tokens()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "Childhood home", "Need ordinary days", KnowledgeGapPriority.Medium);
        KnowledgeGapService.LooksSatisfied(gap, "We lived in our childhood home on Maple Street.").Should().BeTrue();
        KnowledgeGapService.LooksSatisfied(gap, "Unrelated fishing trip.").Should().BeFalse();
    }

    [Fact]
    public void LooksSatisfied_rejects_single_common_token_false_positives()
    {
        var childhoodHome = KnowledgeGap.Create(Guid.NewGuid(), "Childhood home", "Need ordinary days", KnowledgeGapPriority.Medium);
        // Reviewer regression: "home" / "house" alone must not close Childhood home.
        KnowledgeGapService.LooksSatisfied(childhoodHome, "We painted the house porch.").Should().BeFalse();
        KnowledgeGapService.LooksSatisfied(childhoodHome, "Glad to be home for dinner.").Should().BeFalse();
        KnowledgeGapService.LooksSatisfied(childhoodHome, "home").Should().BeFalse();

        var school = KnowledgeGap.Create(Guid.NewGuid(), "School", "Missing school days", KnowledgeGapPriority.Medium);
        KnowledgeGapService.LooksSatisfied(school, "She walked past the school bus stop.").Should().BeFalse();
        KnowledgeGapService.LooksSatisfied(school, "school").Should().BeFalse();

        var family = KnowledgeGap.Create(Guid.NewGuid(), "Family", "Need a family afternoon", KnowledgeGapPriority.Low);
        KnowledgeGapService.LooksSatisfied(family, "Our family likes pie.").Should().BeFalse();

        // Multi-word phrase or 2+ significant tokens still match.
        var graduation = KnowledgeGap.Create(Guid.NewGuid(), "High school graduation", "Need the ceremony story", KnowledgeGapPriority.High);
        KnowledgeGapService.LooksSatisfied(graduation, "My high school graduation was rainy.").Should().BeTrue();
        KnowledgeGapService.LooksSatisfied(graduation, "Graduation day at the high auditorium.").Should().BeTrue();
        KnowledgeGapService.LooksSatisfied(graduation, "I rode the school bus.").Should().BeFalse();
    }

    [Fact]
    public async Task AutoResolve_from_evidence_does_not_wipe_gaps_on_weak_token()
    {
        await using var sp = Build();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var svc = sp.GetRequiredService<KnowledgeGapService>();
        var archiveId = Guid.NewGuid();
        var home = KnowledgeGap.Create(archiveId, "Childhood home", "Need ordinary days", KnowledgeGapPriority.High, "Tell me about home.");
        var school = KnowledgeGap.Create(archiveId, "School", "Missing school days", KnowledgeGapPriority.Medium, "Tell me about school.");
        await gaps.AddAsync(home);
        await gaps.AddAsync(school);
        await gaps.SaveChangesAsync();

        var n = await svc.TryAutoResolveFromEvidenceAsync(archiveId, "AutoMemory", "We painted the house porch after school.");
        n.Should().Be(0);
        var open = await svc.ListOpenAsync(archiveId);
        open.Select(g => g.Id).Should().BeEquivalentTo([home.Id, school.Id]);
    }

    [Fact]
    public async Task AutoResolve_from_evidence_closes_matching_gap()
    {
        await using var sp = Build();
        var gaps = sp.GetRequiredService<IKnowledgeGapRepository>();
        var svc = sp.GetRequiredService<KnowledgeGapService>();
        var archiveId = Guid.NewGuid();
        var gap = KnowledgeGap.Create(archiveId, "Moving house", "No move story", KnowledgeGapPriority.High, "Tell me about moving.");
        await gaps.AddAsync(gap);
        await gaps.SaveChangesAsync();

        var n = await svc.TryAutoResolveFromEvidenceAsync(archiveId, "AutoMemory", "The day we were moving house it rained.");
        n.Should().Be(1);
        var open = await svc.ListOpenAsync(archiveId);
        open.Should().BeEmpty();
        var queue = await svc.GetQueueAsync(archiveId);
        queue.RecentlyResolved.Should().Contain(g => g.Id == gap.Id && g.ResolutionKind == "AutoMemory");
    }
}
