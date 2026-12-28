using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StoryTime.Application;
using StoryTime.Application.Email;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

public static class AuthRoles
{
    public const string Admin = "Admin";
}

public class AdminOptions
{
    public const string SectionName = "Admin";
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string DisplayName { get; set; } = "Administrator";
}

public class AuthFeatureOptions
{
    public const string SectionName = "Auth";
    public bool Require2fa { get; set; }
}

public static class SystemSettingKeys
{
    public const string RegistrationOpen = "Registration.Open";
    public const string AuthRequire2fa = "Auth.Require2fa";
    public const string AuthGoogleEnabled = "Auth.Google.Enabled";
    public const string SharingAiSuggestEnabled = "Sharing.AiSuggestEnabled";
    public const string AiDefaultProvider = "Ai.DefaultProvider";
    public const string AiBaseUrl = "Ai.BaseUrl";
    public const string AiApiKey = "Ai.ApiKey";
    public const string AiChatModel = "Ai.ChatModel";
    public const string AiEmbeddingModel = "Ai.EmbeddingModel";
    public const string AiInterviewProvider = "Ai.InterviewProvider";
    public const string AiInterviewBaseUrl = "Ai.InterviewBaseUrl";
    public const string AiInterviewApiKey = "Ai.InterviewApiKey";
    public const string AiInterviewChatModel = "Ai.InterviewChatModel";
    public const string AiRequireSubscription = "Ai.RequireSubscription";
    public const string EmailSmtpHost = EmailSettingKeys.SmtpHost;
    public const string EmailSmtpPort = EmailSettingKeys.SmtpPort;
    public const string EmailUseSsl = EmailSettingKeys.UseSsl;
    public const string EmailUsername = EmailSettingKeys.Username;
    public const string EmailPassword = EmailSettingKeys.Password;
    public const string EmailFromAddress = EmailSettingKeys.FromAddress;
    public const string EmailFromName = EmailSettingKeys.FromName;
    public const string EmailPublicWebUrl = EmailSettingKeys.PublicWebUrl;
    public const string SiteDomain = SiteBrand.SettingKeys.Domain;
    public const string SiteName = SiteBrand.SettingKeys.Name;
    public const string SiteTagline = SiteBrand.SettingKeys.Tagline;
}

public class IdentityBootstrap
{
    public static async Task EnsureRolesAndAdminAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var config = services.GetRequiredService<IConfiguration>();
        var env = services.GetRequiredService<IHostEnvironment>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(IdentityBootstrap));
        var settings = services.GetRequiredService<ISystemSettingRepository>();
        var archives = services.GetRequiredService<IArchiveRepository>();
        var people = services.GetRequiredService<IPersonRepository>();
        var userSettings = services.GetRequiredService<IUserSettingsRepository>();

        if (!await roleManager.RoleExistsAsync(AuthRoles.Admin))
            await roleManager.CreateAsync(new IdentityRole(AuthRoles.Admin));

        await EnsureDefaultSystemSettingsAsync(settings, config, env, ct);

        var admins = await userManager.GetUsersInRoleAsync(AuthRoles.Admin);
        if (admins.Count > 0)
        {
            logger.LogInformation("Admin role already has {Count} user(s).", admins.Count);
            return;
        }

        var adminOpts = config.GetSection(AdminOptions.SectionName).Get<AdminOptions>() ?? new AdminOptions();
        if (string.IsNullOrWhiteSpace(adminOpts.Email) || string.IsNullOrWhiteSpace(adminOpts.Password))
        {
            if (env.IsEnvironment("Testing"))
            {
                adminOpts.Email = "admin@storytime.local";
                adminOpts.Password = "Admin!Passw0rd";
                adminOpts.DisplayName = "Seed Admin";
            }
            else
            {
                throw new InvalidOperationException(
                    "No Admin users exist and Admin:Email/Password are not configured. Set Admin:* before first start.");
            }
        }

        var existing = await userManager.FindByEmailAsync(adminOpts.Email.Trim().ToLowerInvariant());
        ApplicationUser admin;
        if (existing is null)
        {
            admin = new ApplicationUser
            {
                UserName = adminOpts.Email.Trim().ToLowerInvariant(),
                Email = adminOpts.Email.Trim().ToLowerInvariant(),
                DisplayName = string.IsNullOrWhiteSpace(adminOpts.DisplayName) ? "Administrator" : adminOpts.DisplayName.Trim(),
                EmailConfirmed = true
            };
            var created = await userManager.CreateAsync(admin, adminOpts.Password);
            if (!created.Succeeded)
                throw new InvalidOperationException("Failed to create bootstrap admin: " + string.Join("; ", created.Errors.Select(e => e.Description)));
            logger.LogWarning("Created bootstrap admin user {Email}. Change the password after first login.", admin.Email);
        }
        else
        {
            admin = existing;
            logger.LogInformation("Promoting existing user {Email} to Admin (password not overwritten).", admin.Email);
        }

        if (!await userManager.IsInRoleAsync(admin, AuthRoles.Admin))
            await userManager.AddToRoleAsync(admin, AuthRoles.Admin);

        if (admin.DefaultArchiveId is null)
        {
            var personal = await archives.GetPersonalForOwnerAsync(admin.Id, ct);
            if (personal is null)
            {
                personal = Archive.Create($"{admin.DisplayName}'s Life", admin.Id, admin.DisplayName);
                await archives.AddAsync(personal, ct);
                await people.AddAsync(Person.Create(personal.Id, admin.DisplayName, isSubject: true), ct);
                await archives.SaveChangesAsync(ct);
            }
            admin.DefaultArchiveId = personal.Id;
            await userManager.UpdateAsync(admin);
        }

        if (await userSettings.GetByUserIdAsync(admin.Id, ct) is null)
        {
            await userSettings.AddAsync(UserSettings.CreateDefault(admin.Id), ct);
            await userSettings.SaveChangesAsync(ct);
        }
    }

    private static async Task EnsureDefaultSystemSettingsAsync(
        ISystemSettingRepository settings,
        IConfiguration config,
        IHostEnvironment env,
        CancellationToken ct)
    {
        async Task Ensure(string key, string valueJson)
        {
            if (await settings.GetByKeyAsync(key, ct) is not null) return;
            await settings.AddAsync(SystemSetting.Create(key, valueJson), ct);
        }

        await Ensure(SystemSettingKeys.RegistrationOpen, "true");
        await Ensure(SystemSettingKeys.AuthRequire2fa, config.GetValue("Auth:Require2fa", false) ? "true" : "false");
        await Ensure(SystemSettingKeys.AuthGoogleEnabled,
            string.IsNullOrWhiteSpace(config["Authentication:Google:ClientId"]) ? "false" : "true");
        await Ensure(SystemSettingKeys.SharingAiSuggestEnabled, "true");
        await Ensure(SystemSettingKeys.AiDefaultProvider, JsonSerializer.Serialize(config["Ai:Provider"] ?? "Ollama"));
        await Ensure(SystemSettingKeys.AiBaseUrl, JsonSerializer.Serialize(config["Ai:BaseUrl"] ?? ""));
        await Ensure(SystemSettingKeys.AiApiKey, JsonSerializer.Serialize(config["Ai:ApiKey"] ?? ""));
        await Ensure(SystemSettingKeys.AiChatModel, JsonSerializer.Serialize(config["Ai:ChatModel"] ?? ""));
        await Ensure(SystemSettingKeys.AiEmbeddingModel, JsonSerializer.Serialize(config["Ai:EmbeddingModel"] ?? ""));
        await Ensure(SystemSettingKeys.AiInterviewProvider, JsonSerializer.Serialize(config["Ai:InterviewProvider"] ?? "Local"));
        await Ensure(SystemSettingKeys.AiInterviewBaseUrl, JsonSerializer.Serialize(config["Ai:InterviewBaseUrl"] ?? ""));
        await Ensure(SystemSettingKeys.AiInterviewApiKey, JsonSerializer.Serialize(config["Ai:InterviewApiKey"] ?? ""));
        await Ensure(SystemSettingKeys.AiInterviewChatModel, JsonSerializer.Serialize(config["Ai:InterviewChatModel"] ?? ""));
        await Ensure(SystemSettingKeys.AiRequireSubscription, config.GetValue("Ai:RequireSubscription", false) ? "true" : "false");
        await Ensure(SystemSettingKeys.EmailSmtpHost, JsonSerializer.Serialize(config["Email:SmtpHost"] ?? ""));
        await Ensure(SystemSettingKeys.EmailSmtpPort, JsonSerializer.Serialize(config["Email:SmtpPort"] ?? "587"));
        await Ensure(SystemSettingKeys.EmailUseSsl, config.GetValue("Email:UseSsl", true) ? "true" : "false");
        await Ensure(SystemSettingKeys.EmailUsername, JsonSerializer.Serialize(config["Email:Username"] ?? ""));
        await Ensure(SystemSettingKeys.EmailPassword, JsonSerializer.Serialize(config["Email:Password"] ?? ""));
        await Ensure(SystemSettingKeys.EmailFromAddress, JsonSerializer.Serialize(config["Email:FromAddress"] ?? "noreply@storiesbycampfire.com"));
        await Ensure(SystemSettingKeys.EmailFromName, JsonSerializer.Serialize(config["Email:FromName"] ?? ""));
        await Ensure(SystemSettingKeys.EmailPublicWebUrl, JsonSerializer.Serialize(config["Email:PublicWebUrl"] ?? ""));
        await Ensure(SystemSettingKeys.SiteDomain, JsonSerializer.Serialize(config["Site:Domain"] ?? ""));
        await Ensure(SystemSettingKeys.SiteName, JsonSerializer.Serialize(config["Site:Name"] ?? ""));
        await Ensure(SystemSettingKeys.SiteTagline,
            JsonSerializer.Serialize(config["Site:Tagline"] ?? SiteBrand.DefaultTagline));
        await settings.SaveChangesAsync(ct);

        // Deploy env is the source of truth for the public origin used in mail.
        // Older admin rows may still hold a LAN IP from before TLS was published.
        var publicWebUrl = config["Email:PublicWebUrl"];
        if (!env.IsEnvironment("Testing") && !string.IsNullOrWhiteSpace(publicWebUrl))
        {
            await UpsertSettingAsync(settings, SystemSettingKeys.EmailPublicWebUrl, publicWebUrl.Trim(), ct);
            await settings.SaveChangesAsync(ct);
        }

        if (!env.IsEnvironment("Testing") && (env.IsDevelopment() || env.IsStaging()))
        {
            await SyncAiSettingsFromConfigAsync(settings, config, ct);
            await SyncEmailSettingsFromConfigAsync(settings, config, ct);
        }
    }

    private static async Task SyncEmailSettingsFromConfigAsync(
        ISystemSettingRepository settings,
        IConfiguration config,
        CancellationToken ct)
    {
        var email = config.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        if (string.IsNullOrWhiteSpace(email.SmtpHost))
            return;

        await UpsertSettingAsync(settings, SystemSettingKeys.EmailSmtpHost, email.SmtpHost, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailSmtpPort, email.SmtpPort.ToString(), ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailUseSsl, email.UseSsl ? "true" : "false", ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailUsername, email.Username ?? "", ct);
        if (!string.IsNullOrWhiteSpace(email.Password))
            await UpsertSettingAsync(settings, SystemSettingKeys.EmailPassword, email.Password, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailFromAddress, email.FromAddress, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailFromName, email.FromName ?? "", ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.EmailPublicWebUrl, email.PublicWebUrl ?? "", ct);
        await settings.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Keeps admin AI settings aligned with env/config on dev and test stacks
    /// (e.g. a local Ollama) without requiring a DB reset.
    /// </summary>
    private static async Task SyncAiSettingsFromConfigAsync(
        ISystemSettingRepository settings,
        IConfiguration config,
        CancellationToken ct)
    {
        var ai = config.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();
        if (string.IsNullOrWhiteSpace(ai.Provider)
            || ai.Provider.Equals("Deterministic", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AiProviderCatalog.ApplyDefaults(ai);

        await UpsertSettingAsync(settings, SystemSettingKeys.AiDefaultProvider, ai.Provider, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiBaseUrl, ai.BaseUrl, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiApiKey, ai.ApiKey, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiChatModel, ai.ChatModel, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiEmbeddingModel, ai.EmbeddingModel, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiInterviewProvider, ai.InterviewProvider, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiInterviewBaseUrl, ai.InterviewBaseUrl, ct);
        if (!string.IsNullOrWhiteSpace(ai.InterviewApiKey))
            await UpsertSettingAsync(settings, SystemSettingKeys.AiInterviewApiKey, ai.InterviewApiKey, ct);
        await UpsertSettingAsync(settings, SystemSettingKeys.AiInterviewChatModel, ai.InterviewChatModel, ct);
        await settings.SaveChangesAsync(ct);
    }

    private static async Task UpsertSettingAsync(
        ISystemSettingRepository settings,
        string key,
        string value,
        CancellationToken ct)
    {
        var valueJson = JsonSerializer.Serialize(value ?? "");
        var existing = await settings.GetByKeyAsync(key, ct);
        if (existing is null)
            await settings.AddAsync(SystemSetting.Create(key, valueJson), ct);
        else if (!string.Equals(existing.ValueJson, valueJson, StringComparison.Ordinal))
            existing.SetValue(valueJson, null);
    }
}
