using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using StoryTime.Application;
using StoryTime.Application.Email;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Email;
using StoryTime.Infrastructure.LiveKit;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment? environment = null)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<AdminOptions>(configuration.GetSection(AdminOptions.SectionName));
        services.Configure<AuthFeatureOptions>(configuration.GetSection(AuthFeatureOptions.SectionName));
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.Configure<SpeechOptions>(configuration.GetSection(SpeechOptions.SectionName));
        services.Configure<LiveKitOptions>(configuration.GetSection(LiveKitOptions.SectionName));
        services.AddSingleton<ILiveKitTokenService, LiveKitTokenService>();
        services.Configure<ImmichOptions>(configuration.GetSection(ImmichOptions.SectionName));
        services.Configure<LocalMediaOptions>(configuration.GetSection(LocalMediaOptions.SectionName));
        services.Configure<MediaStorageOptions>(configuration.GetSection(MediaStorageOptions.SectionName));
        services.Configure<GoogleAuthOptions>(configuration.GetSection(GoogleAuthOptions.SectionName));
        services.Configure<SiteOptions>(configuration.GetSection(SiteOptions.SectionName));
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        services.AddScoped<IEmailSettingsProvider, EmailSettingsService>();
        services.AddScoped<IEmailSender, ConfigurableEmailSender>();

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString) && !(environment?.IsEnvironment("Testing") ?? false)
            && !configuration.GetValue("UseInMemoryDatabase", false))
        {
            throw new InvalidOperationException("ConnectionStrings:Default is required outside Testing/in-memory mode.");
        }
        connectionString ??= "Host=localhost;Port=5432;Database=storytime;Username=storytime;Password=storytime";

        var useInMemory = configuration.GetValue("UseInMemoryDatabase", false)
            || (environment?.IsEnvironment("Testing") ?? false);
        services.AddDbContext<StoryTimeDbContext>(options =>
        {
            if (useInMemory)
                options.UseInMemoryDatabase(configuration["InMemoryDatabaseName"] ?? "StoryTimeTests");
            else
                options.UseNpgsql(connectionString);
        });

        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.User.RequireUniqueEmail = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<StoryTimeDbContext>()
            .AddDefaultTokenProviders();

        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        var authBuilder = services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ClockSkew = TimeSpan.FromMinutes(1),
                    RoleClaimType = ClaimTypes.Role,
                    NameClaimType = ClaimTypes.NameIdentifier
                };
            });

        var googleClientId = configuration["Authentication:Google:ClientId"];
        var googleClientSecret = configuration["Authentication:Google:ClientSecret"];
        if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
        {
            authBuilder.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.Name = "StoryTime.External";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            });
            authBuilder.AddGoogle(options =>
            {
                options.ClientId = googleClientId;
                options.ClientSecret = googleClientSecret;
                options.CallbackPath = "/api/auth/external/google/callback";
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.SaveTokens = false;
            });
        }

        services.AddAuthorization(options =>
        {
            options.AddPolicy("AdminOnly", policy => policy.RequireRole(AuthRoles.Admin));
        });

        services.AddScoped<IArchiveRepository, ArchiveRepository>();
        services.AddScoped<IPersonRepository, PersonRepository>();
        services.AddScoped<IRelationshipRepository, RelationshipRepository>();
        services.AddScoped<IPlaceRepository, PlaceRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<ILifeEventRepository, LifeEventRepository>();
        services.AddScoped<IBeliefRepository, BeliefRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IMemoryRepository, MemoryRepository>();
        services.AddScoped<IConversationRepository, ConversationRepository>();
        services.AddScoped<IMediaAssetRepository, MediaAssetRepository>();
        services.AddScoped<IKnowledgeGapRepository, KnowledgeGapRepository>();
        services.AddScoped<IEvidenceRepository, EvidenceRepository>();
        services.AddScoped<INarrativeRepository, NarrativeRepository>();
        services.AddScoped<IExtractedFactRepository, ExtractedFactRepository>();
        services.AddScoped<ICoverageSnapshotRepository, CoverageSnapshotRepository>();
        services.AddScoped<IDocumentAssetRepository, DocumentAssetRepository>();
        services.AddScoped<IFamilyMembershipRepository, FamilyMembershipRepository>();
        services.AddScoped<IStoryShareRepository, StoryShareRepository>();
        services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        services.AddScoped<IPhotoLibraryConnectionRepository, PhotoLibraryConnectionRepository>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountDeletionService>();
        services.AddScoped<Stories.StoryDeletionService>();
        services.AddScoped<AccountExportService>();
        services.AddSingleton<ExternalLoginCodeStore>();

        services.AddScoped<AiSettingsService>();
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AiAccessService>();
        // Named resilient client for AI providers (retries / timeouts via Polly v8).
        // A long draft takes far more than the default 10 seconds per attempt. The total stays under
        // the 100 seconds the web app waits, and leaves no room to pay for a second long attempt.
        services.AddHttpClient("storytime-ai")
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(80);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(95);
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(160);
            });
        services.AddHttpClient("storytime-interview")
            .AddStandardResilienceHandler();
        services.AddHttpClient();
        services.AddScoped<IAiTextProvider, ConfigurableAiProvider>();
        services.AddScoped<IAiVisionProvider, ConfigurableAiVisionProvider>();
        services.AddScoped<IInterviewChatProvider, ConfigurableInterviewChatProvider>();

        var immich = configuration.GetSection(ImmichOptions.SectionName).Get<ImmichOptions>() ?? new ImmichOptions();
        var localMedia = configuration.GetSection(LocalMediaOptions.SectionName).Get<LocalMediaOptions>() ?? new LocalMediaOptions();
        if (immich.Enabled && !string.IsNullOrWhiteSpace(immich.BaseUrl))
        {
            services.AddHttpClient<IMediaLibraryProvider, ImmichMediaProvider>(client =>
            {
                client.BaseAddress = new Uri(immich.BaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(60);
            }).AddStandardResilienceHandler();
        }
        else if (localMedia.Enabled && !string.IsNullOrWhiteSpace(localMedia.RootPath))
        {
            services.AddSingleton<IMediaLibraryProvider, LocalFilesystemMediaProvider>();
        }
        else
        {
            services.AddSingleton<IMediaLibraryProvider, LocalDemoMediaProvider>();
        }

        services.AddHttpClient("photo-libraries", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(60);
        }).AddStandardResilienceHandler();
        services.AddScoped<IGooglePhotosPickerClient, GooglePhotosPickerClient>();
        services.AddScoped<PhotoLibraryService>();
        services.AddSingleton<IRecordingStore, RecordingStore>();
        services.AddScoped<IMediaContentReader>(sp => sp.GetRequiredService<PhotoLibraryService>());

        services.AddHttpClient<ISpeechToTextProvider, WhisperCompatibleSttProvider>(client =>
        {
            var speech = configuration.GetSection(SpeechOptions.SectionName).Get<SpeechOptions>() ?? new SpeechOptions();
            if (!string.IsNullOrWhiteSpace(speech.SttBaseUrl))
                client.BaseAddress = new Uri(speech.SttBaseUrl.TrimEnd('/') + "/");
        }).AddStandardResilienceHandler(o =>
        {
            // An answer can be five minutes long. The default 10 seconds per attempt cuts off its
            // transcription; the total stays under the 100 seconds the web app waits.
            o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(80);
            o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(95);
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(160);
        });

        var speechOpts = configuration.GetSection(SpeechOptions.SectionName).Get<SpeechOptions>() ?? new SpeechOptions();
        if (!string.IsNullOrWhiteSpace(speechOpts.TtsBaseUrl))
        {
            services.AddHttpClient<ITextToSpeechProvider, HttpTtsProvider>(client =>
            {
                client.BaseAddress = new Uri(speechOpts.TtsBaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromMinutes(2);
            }).AddStandardResilienceHandler();
        }
        else
        {
            services.AddSingleton<ITextToSpeechProvider, PlaceholderTtsProvider>();
        }

        // Redis optional cache registration is environment-driven; connection string may be absent in tests.
        var redis = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(options => options.Configuration = redis);
        }
        else
        {
            services.AddDistributedMemoryCache();
        }

        return services;
    }
}
