using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StoryTime.Application.Email;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Domain.Services;

namespace StoryTime.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>();
        services.AddOptions<SiteOptions>();
        services.TryAddScoped<IEmailSender, LoggingEmailSender>();
        services.TryAddScoped<IEmailSettingsProvider, OptionsEmailSettingsProvider>();
        services.TryAddScoped<IInterviewChatProvider>(sp =>
            new InterviewChatFromTextProvider(sp.GetRequiredService<IAiTextProvider>()));
        services.AddValidatorsFromAssemblyContaining<Security.ArchiveAccessService>();
        services.AddScoped<ArchiveAccessService>();
        services.AddScoped<ArchiveService>();
        services.AddScoped<FirstRunWizardService>();
        services.AddScoped<PersonService>();
        services.AddScoped<PlaceService>();
        services.AddScoped<OrganizationService>();
        services.AddScoped<LifeEventService>();
        services.AddScoped<BeliefService>();
        services.AddScoped<GoalService>();
        services.AddScoped<MemoryService>();
        services.AddScoped<MemorySuggestionService>();
        services.AddScoped<SessionStoryService>();
        services.AddScoped<ConversationService>();
        services.AddScoped<CuriosityEngine>();
        services.AddScoped<SemanticSearchService>();
        services.AddScoped<NarrativeService>();
        services.AddScoped<MediaService>();
        services.AddScoped<PhotoInferenceService>();
        services.AddScoped<KnowledgeGapService>();
        services.AddScoped<ExportService>();
        services.AddScoped<MemoirService>();
        services.AddScoped<StoryDraftService>();
        services.AddScoped<KidFriendlyRetellingService>();
        services.AddScoped<FactReviewService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<FamilyService>();
        services.AddScoped<StoryShareService>();
        services.AddScoped<FamilySafeSummaryService>();
        services.AddScoped<HomeFeedService>();
        services.AddScoped<AdminSettingsService>();
        services.AddScoped<SiteBrandService>();
        services.AddScoped<PublicDemoService>();
        return services;
    }
}
