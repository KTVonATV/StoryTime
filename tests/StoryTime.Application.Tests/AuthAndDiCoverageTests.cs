using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Application.Tests;

public class AuthAndDiCoverageTests
{
    private sealed class TestEnv(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "StoryTime.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private static ServiceProvider BuildAuthHost(Action<IServiceCollection>? extra = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseInMemoryDatabase"] = "true",
                ["InMemoryDatabaseName"] = Guid.NewGuid().ToString(),
                ["Jwt:Issuer"] = "StoryTime",
                ["Jwt:Audience"] = "StoryTime",
                ["Jwt:SigningKey"] = "TEST_SIGNING_KEY_THAT_IS_LONG_ENOUGH_123456",
                ["Jwt:ExpiryHours"] = "1",
                ["Jwt:RememberMeExpiryDays"] = "30",
                ["Ai:Provider"] = "Deterministic"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(new TestEnv("Testing"));
        services.AddLogging();
        services.AddInfrastructure(config, new TestEnv("Testing"));
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Auth_Register_Login_WeakPassword_And_DefaultArchive()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var weak = await auth.RegisterAsync(new AuthRegisterRequest("pat", "A", "User", "a@b.com", "5551234567", "short"));
        weak.Error.Should().Contain("Password");

        var (reg, err) = await auth.RegisterAsync(new AuthRegisterRequest("pat_user", "Pat", "Example", "pat@example.com", "5551234567", "Password1!xx"));
        err.Should().BeNull();
        reg.Should().NotBeNull();
        reg!.RequiresEmailConfirmation.Should().BeTrue();
        reg.EmailConfirmationToken.Should().NotBeNullOrWhiteSpace();

        var (confirmed, confirmErr) = await auth.ConfirmEmailAsync(
            new ConfirmEmailRequest(reg.Email, reg.EmailConfirmationToken!));
        confirmErr.Should().BeNull();
        confirmed!.Token.Should().NotBeNullOrWhiteSpace();

        var unconfirmedLogin = await auth.LoginAsync(new AuthLoginRequest("pat@example.com", "Password1!xx"));
        // Already confirmed above — login should succeed.
        unconfirmedLogin.Response.Should().NotBeNull();

        var badLogin = await auth.LoginAsync(new AuthLoginRequest("pat@example.com", "wrong-password"));
        badLogin.Error.Should().Be("Invalid credentials.");

        var missing = await auth.LoginAsync(new AuthLoginRequest("missing@example.com", "Password1!xx"));
        missing.Error.Should().Be("Invalid credentials.");

        var login = await auth.LoginAsync(new AuthLoginRequest("pat@example.com", "Password1!xx"));
        login.Response.Should().NotBeNull();

        var user = await users.FindByEmailAsync("pat@example.com");
        user.Should().NotBeNull();
        var archiveId = Guid.NewGuid();
        await auth.SetDefaultArchiveAsync(user!.Id, archiveId);
        var refreshed = await users.FindByIdAsync(user.Id);
        refreshed!.DefaultArchiveId.Should().Be(archiveId);

        var loginWithArchive = await auth.LoginAsync(new AuthLoginRequest("pat@example.com", "Password1!xx"));
        loginWithArchive.Response!.Token.Should().Contain("."); // JWT with archive_id claim

        var dup = await auth.RegisterAsync(new AuthRegisterRequest("pat_dup", "Dup", "User", "pat@example.com", "5551234567", "Password1!xx"));
        dup.Error.Should().NotBeNullOrWhiteSpace();

        await auth.SetDefaultArchiveAsync(Guid.NewGuid().ToString(), archiveId);

        var empty = await auth.RegisterAsync(new AuthRegisterRequest("", "", "", "", "", ""));
        empty.Error.Should().Contain("required");
    }

    [Fact]
    public async Task Auth_Resend_Confirmation_Then_Login()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var unknown = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("missing@example.com"));
        unknown.Message.Should().Contain("If an account exists");
        unknown.ConfirmationToken.Should().BeNull();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "pending_resend", "Pending", "Resend", "pending-resend@example.com", "5551234567", "Password1!xx"));
        reg!.RequiresEmailConfirmation.Should().BeTrue();

        var blocked = await auth.LoginAsync(new AuthLoginRequest("pending-resend@example.com", "Password1!xx"));
        blocked.Error.Should().Be("Confirm your email.");

        var alreadyPending = await users.FindByEmailAsync("pending-resend@example.com");
        alreadyPending!.EmailConfirmed.Should().BeFalse();

        var resend = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("pending-resend@example.com"));
        resend.ConfirmationToken.Should().NotBeNullOrWhiteSpace();

        var confirmed = await auth.ConfirmEmailAsync(
            new ConfirmEmailRequest("pending-resend@example.com", resend.ConfirmationToken!));
        confirmed.Error.Should().BeNull();
        confirmed.Response.Should().NotBeNull();

        var login = await auth.LoginAsync(new AuthLoginRequest("pending-resend@example.com", "Password1!xx"));
        login.Response.Should().NotBeNull();
    }

    [Fact]
    public async Task Auth_Unconfirmed_Wrong_Password_Is_Not_A_Confirm_Prompt()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "pending_pw", "Pending", "Password", "pending-pw@example.com", "5551234567", "Password1!xx"));
        reg!.RequiresEmailConfirmation.Should().BeTrue();

        var wrong = await auth.LoginAsync(new AuthLoginRequest("pending-pw@example.com", "not-the-password"));
        wrong.Error.Should().Be("Invalid credentials.");

        var blocked = await auth.LoginAsync(new AuthLoginRequest("pending-pw@example.com", "Password1!xx"));
        blocked.Error.Should().Be("Confirm your email.");
    }

    [Fact]
    public async Task Auth_Confirmed_User_Resend_Does_Not_Reveal_Account()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "already_ok", "Already", "Ok", "already-ok@example.com", "5551234567", "Password1!xx"));
        await auth.ConfirmEmailAsync(new ConfirmEmailRequest(reg!.Email, reg.EmailConfirmationToken!));

        var unknown = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("missing-ok@example.com"));
        var confirmed = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("already-ok@example.com"));
        unknown.Message.Should().Be(confirmed.Message);
        unknown.ConfirmationToken.Should().BeNull();
        confirmed.ConfirmationToken.Should().BeNull();
    }

    [Fact]
    public async Task Auth_Public_Resend_Uses_Public_Hostname_And_Is_Throttled()
    {
        var recorder = new RecordingEmailSender();
        await using var sp = BuildAuthHost(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(recorder);
            services.RemoveAll<IEmailSettingsProvider>();
            services.AddSingleton<IEmailSettingsProvider>(new StubEmailSettings(new EmailOptions
            {
                PublicWebUrl = "https://stories.example.com",
                FromName = "Stories by Campfire"
            }));
        });
        var auth = sp.GetRequiredService<AuthService>();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "public_resend", "Public", "Resend", "public-resend@example.com", "5551234567", "Password1!xx"));
        reg!.RequiresEmailConfirmation.Should().BeTrue();
        recorder.Sent.Should().ContainSingle();
        recorder.Sent[0].HtmlBody.Should().Contain("https://stories.example.com/confirm-email");
        recorder.Sent[0].HtmlBody.Should().NotContain("192.168.");
        recorder.Sent[0].HtmlBody.Should().NotContain("http://web");

        var resend = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("public-resend@example.com"));
        resend.Message.Should().Contain("If an account exists");
        resend.ConfirmationToken.Should().NotBeNullOrWhiteSpace();
        recorder.Sent.Should().HaveCount(2);
        recorder.Sent[1].HtmlBody.Should().Contain("https://stories.example.com/confirm-email");

        var throttled = await auth.ResendConfirmationAsync(new ResendConfirmationRequest("public-resend@example.com"));
        throttled.Message.Should().Be(resend.Message);
        throttled.ConfirmationToken.Should().BeNull();
        recorder.Sent.Should().HaveCount(2);

        var listed = await auth.ListUsersAsync();
        var target = listed.Single(u => u.Email == "public-resend@example.com");
        var (ok, adminError) = await auth.ResendConfirmationByAdminAsync(target.Id);
        adminError.Should().BeNull();
        ok.Should().BeTrue();
        recorder.Sent.Should().HaveCount(3);
        recorder.Sent[2].HtmlBody.Should().Contain("https://stories.example.com/confirm-email");
    }

    [Fact]
    public async Task Auth_Admin_Can_Confirm_Unverified_Email()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "admin_confirm", "Admin", "Confirm", "admin-confirm@example.com", "5551234567", "Password1!xx"));
        reg.Should().NotBeNull();

        var listed = await auth.ListUsersAsync();
        var target = listed.Single(u => u.Email == "admin-confirm@example.com");
        target.EmailConfirmed.Should().BeFalse();

        var (confirmed, error) = await auth.ConfirmEmailByAdminAsync(target.Id);
        error.Should().BeNull();
        confirmed!.EmailConfirmed.Should().BeTrue();

        var login = await auth.LoginAsync(new AuthLoginRequest("admin-confirm@example.com", "Password1!xx"));
        login.Response.Should().NotBeNull();
    }

    [Fact]
    public async Task Auth_Forgot_And_Reset_Password()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();

        var forgotUnknown = await auth.RequestPasswordResetAsync(new ForgotPasswordRequest("missing@example.com"));
        forgotUnknown.Message.Should().Contain("If an account exists");
        forgotUnknown.ResetToken.Should().BeNull();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "reset_user", "Reset", "User", "reset@example.com", "5551234567", "Password1!xx"));
        reg!.EmailConfirmationToken.Should().NotBeNullOrWhiteSpace();
        await auth.ConfirmEmailAsync(new ConfirmEmailRequest(reg.Email, reg.EmailConfirmationToken!));

        var forgot = await auth.RequestPasswordResetAsync(new ForgotPasswordRequest("reset@example.com"));
        forgot.ResetToken.Should().NotBeNullOrWhiteSpace();

        var badReset = await auth.ResetPasswordAsync(new ResetPasswordRequest(
            "reset@example.com", "bad-token", "NewPassword1!yy"));
        badReset.Ok.Should().BeFalse();

        var reset = await auth.ResetPasswordAsync(new ResetPasswordRequest(
            "reset@example.com", forgot.ResetToken!, "NewPassword1!yy"));
        reset.Ok.Should().BeTrue();

        var oldLogin = await auth.LoginAsync(new AuthLoginRequest("reset@example.com", "Password1!xx"));
        oldLogin.Error.Should().Be("Invalid credentials.");

        var newLogin = await auth.LoginAsync(new AuthLoginRequest("reset@example.com", "NewPassword1!yy"));
        newLogin.Response.Should().NotBeNull();
    }

    [Fact]
    public async Task Auth_Forgot_Password_Works_For_Unconfirmed_Account()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var (reg, _) = await auth.RegisterAsync(new AuthRegisterRequest(
            "pending_user", "Pending", "User", "pending@example.com", "5551234567", "Password1!xx"));
        reg!.RequiresEmailConfirmation.Should().BeTrue();

        var user = await users.FindByEmailAsync("pending@example.com");
        user!.EmailConfirmed.Should().BeFalse();

        var forgot = await auth.RequestPasswordResetAsync(new ForgotPasswordRequest("pending@example.com"));
        forgot.ResetToken.Should().NotBeNullOrWhiteSpace();

        var reset = await auth.ResetPasswordAsync(new ResetPasswordRequest(
            "pending@example.com", forgot.ResetToken!, "NewPassword1!yy"));
        reset.Ok.Should().BeTrue();

        var refreshed = await users.FindByEmailAsync("pending@example.com");
        refreshed!.EmailConfirmed.Should().BeTrue();

        var login = await auth.LoginAsync(new AuthLoginRequest("pending@example.com", "NewPassword1!yy"));
        login.Response.Should().NotBeNull();
    }

    [Fact]
    public void Infrastructure_Di_Registers_Deterministic_And_Ollama_Branches()
    {
        foreach (var provider in new[] { "Deterministic", "Ollama", "ChatGPT", "Gemini", "Grok", "OpenAICompatible" })
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["UseInMemoryDatabase"] = "true",
                    ["InMemoryDatabaseName"] = Guid.NewGuid().ToString(),
                    ["Jwt:SigningKey"] = "TEST_SIGNING_KEY_THAT_IS_LONG_ENOUGH_123456",
                    ["Jwt:Issuer"] = "StoryTime",
                    ["Jwt:Audience"] = "StoryTime",
                    ["Ai:Provider"] = provider,
                    ["Ai:BaseUrl"] = provider switch
                    {
                        "Gemini" => "https://generativelanguage.googleapis.com",
                        "ChatGPT" or "Grok" or "OpenAICompatible" => "https://api.openai.com",
                        _ => "http://localhost:11434"
                    },
                    ["Ai:ApiKey"] = provider == "Deterministic" || provider == "Ollama" ? "" : "test-key",
                    ["Immich:Enabled"] = provider == "ChatGPT" ? "true" : "false",
                    ["Immich:BaseUrl"] = "http://localhost:2283",
                    ["Speech:SttBaseUrl"] = "http://localhost:9000",
                    ["ConnectionStrings:Redis"] = provider == "Ollama" ? "localhost:6379" : null
                })
                .Build();

            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton<IHostEnvironment>(new TestEnv("Testing"));
            services.AddLogging();
            services.AddInfrastructure(config, new TestEnv("Testing"));
            using var sp = services.BuildServiceProvider();
            sp.GetRequiredService<IAiTextProvider>().Should().NotBeNull();
            sp.GetRequiredService<IInterviewChatProvider>().Should().NotBeNull();
            sp.GetRequiredService<AuthService>().Should().NotBeNull();
            sp.GetRequiredService<IEmailSender>().Should().NotBeNull();
        }
    }

    [Fact]
    public void Infrastructure_Requires_ConnectionString_Outside_Testing()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        var act = () => services.AddInfrastructure(config, new TestEnv("Production"));
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task Login_RememberMe_Issues_Longer_Lived_Token()
    {
        await using var sp = BuildAuthHost();
        var auth = sp.GetRequiredService<AuthService>();

        var (reg, err) = await auth.RegisterAsync(new AuthRegisterRequest(
            "remember_user", "Pat", "Example", "remember@example.com", "5551234567", "Password1!xx"));
        err.Should().BeNull();
        var (confirmed, confirmErr) = await auth.ConfirmEmailAsync(
            new ConfirmEmailRequest(reg!.Email, reg.EmailConfirmationToken!));
        confirmErr.Should().BeNull();
        confirmed.Should().NotBeNull();

        var session = await auth.LoginAsync(new AuthLoginRequest("remember@example.com", "Password1!xx"));
        var remembered = await auth.LoginAsync(new AuthLoginRequest("remember@example.com", "Password1!xx", RememberMe: true));
        session.Response.Should().NotBeNull();
        remembered.Response.Should().NotBeNull();

        var sessionExp = JwtExp(session.Response!.Token);
        var rememberExp = JwtExp(remembered.Response!.Token);
        sessionExp.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(1), TimeSpan.FromMinutes(2));
        rememberExp.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(30), TimeSpan.FromMinutes(5));
        rememberExp.Should().BeAfter(sessionExp.AddDays(20));
    }

    private static DateTimeOffset JwtExp(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        switch (payload.Length % 4)
        {
            case 2: payload += "=="; break;
            case 3: payload += "="; break;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(payload));
        return DateTimeOffset.FromUnixTimeSeconds(doc.RootElement.GetProperty("exp").GetInt64());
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
