using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Email;

namespace StoryTime.Application.Tests;

public class EmailTests
{
    [Fact]
    public void ConfirmationUrl_Uses_Public_Origin_And_Encodes_Token()
    {
        var url = EmailComposer.ConfirmationUrl(
            "http://192.168.1.50:9110/",
            "pat@example.com",
            "a+b/c=");
        url.Should().StartWith("http://192.168.1.50:9110/confirm-email?");
        url.Should().Contain("email=pat%40example.com");
        url.Should().Contain("token=a%2Bb%2Fc%3D");
        url.Should().NotContain("http://web:8080");
    }

    [Fact]
    public void FamilyInviteUrl_Uses_Public_Origin()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        EmailComposer.FamilyInviteUrl("https://storiesbycampfire.com", id)
            .Should().Be("https://storiesbycampfire.com/invite/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    }

    [Fact]
    public void PublicWebUrl_Wins_Over_Site_Domain()
    {
        var options = new EmailOptions
        {
            PublicWebUrl = "https://stories.example.com",
        };
        options.ResolvePublicWebUrl("storiesbycampfire.com")
            .Should().Be("https://stories.example.com");
    }

    [Fact]
    public void Private_PublicWebUrl_Yields_To_Public_Site_Domain()
    {
        var options = new EmailOptions
        {
            PublicWebUrl = "http://192.168.1.50:9110",
        };
        options.ResolvePublicWebUrl("stories.example.com")
            .Should().Be("https://stories.example.com");
    }

    [Fact]
    public void Confirmation_Message_Contains_Link()
    {
        var message = EmailComposer.Confirmation(
            "pat@example.com",
            "Stories by Campfire",
            "http://localhost:8080/confirm-email?email=pat%40example.com&token=abc");
        message.Subject.Should().Contain("Stories by Campfire");
        message.HtmlBody.Should().Contain("/confirm-email");
        message.PlainTextBody.Should().Contain("http://localhost:8080/confirm-email");
    }

    [Fact]
    public void PasswordResetUrl_Uses_Public_Origin_And_Encodes_Token()
    {
        var url = EmailComposer.PasswordResetUrl(
            "http://192.168.1.50:9110/",
            "pat@example.com",
            "a+b/c=");
        url.Should().StartWith("http://192.168.1.50:9110/reset-password?");
        url.Should().Contain("email=pat%40example.com");
        url.Should().Contain("token=a%2Bb%2Fc%3D");
    }

    [Fact]
    public void PasswordReset_Message_Contains_Link()
    {
        var message = EmailComposer.PasswordReset(
            "pat@example.com",
            "Stories by Campfire",
            "http://localhost:8080/reset-password?email=pat%40example.com&token=abc");
        message.Subject.Should().Contain("Reset your");
        message.HtmlBody.Should().Contain("/reset-password");
        message.PlainTextBody.Should().Contain("http://localhost:8080/reset-password");
    }

    [Fact]
    public async Task EmailSettingsService_Prefers_Admin_Settings_Over_Config()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:SmtpHost"] = "config-smtp",
                ["Email:PublicWebUrl"] = "http://config"
            })
            .Build();

        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.AddSingleton<IConfiguration>(config);
            services.AddScoped<IEmailSettingsProvider, EmailSettingsService>();
        });

        var settingsRepo = sp.GetRequiredService<ISystemSettingRepository>();
        await settingsRepo.AddAsync(SystemSetting.Create(EmailSettingKeys.SmtpHost, "\"admin-smtp\""));
        await settingsRepo.AddAsync(SystemSetting.Create(EmailSettingKeys.PublicWebUrl, "\"http://admin\""));
        await settingsRepo.SaveChangesAsync();

        var emailSettings = sp.GetRequiredService<IEmailSettingsProvider>();
        var effective = await emailSettings.GetEffectiveAsync();
        effective.SmtpHost.Should().Be("admin-smtp");
        effective.PublicWebUrl.Should().Be("http://admin");
    }

    [Fact]
    public async Task EmailSettingsService_Ignores_Lan_Admin_Url_When_Config_Is_Public()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:PublicWebUrl"] = "https://stories.example.com"
            })
            .Build();

        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.AddSingleton<IConfiguration>(config);
            services.AddScoped<IEmailSettingsProvider, EmailSettingsService>();
        });

        var settingsRepo = sp.GetRequiredService<ISystemSettingRepository>();
        await settingsRepo.AddAsync(SystemSetting.Create(EmailSettingKeys.PublicWebUrl, "\"http://192.168.1.50:9110\""));
        await settingsRepo.SaveChangesAsync();

        var emailSettings = sp.GetRequiredService<IEmailSettingsProvider>();
        var effective = await emailSettings.GetEffectiveAsync();
        effective.PublicWebUrl.Should().Be("https://stories.example.com");
    }

    [Fact]
    public async Task Family_Invite_Sends_Email_With_Accept_Link()
    {
        var recorder = new RecordingEmailSender();
        await using var sp = CuriosityEngineTests.BuildProvider(services =>
        {
            services.AddSingleton<IEmailSender>(recorder);
            services.AddSingleton<IEmailSettingsProvider>(new StubEmailSettings(new EmailOptions
            {
                PublicWebUrl = "http://stories.test",
                FromName = "Stories by Campfire"
            }));
            services.Configure<SiteOptions>(o =>
            {
                o.Name = "Stories by Campfire";
                o.Domain = "storiesbycampfire.com";
            });
        });

        var families = sp.GetRequiredService<FamilyService>();
        var family = await families.CreateAsync("owner-1", new CreateFamilyRequest("Lee Family"));
        var invite = await families.InviteAsync(
            "owner-1",
            family.Id,
            new FamilyInviteRequest("elena@example.com", "Contributor"));

        invite.InvitePath.Should().Be($"/invite/{invite.Id:D}");
        recorder.Sent.Should().ContainSingle();
        var mail = recorder.Sent[0];
        mail.To.Should().Be("elena@example.com");
        mail.Subject.Should().Contain("Lee Family");
        mail.HtmlBody.Should().Contain($"http://stories.test/invite/{invite.Id:D}");
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.FromResult(true);
        }
    }

    private sealed class StubEmailSettings(EmailOptions options) : IEmailSettingsProvider
    {
        public Task<EmailOptions> GetEffectiveAsync(CancellationToken ct = default) => Task.FromResult(options);
    }
}
