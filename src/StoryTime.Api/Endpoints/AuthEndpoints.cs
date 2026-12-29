using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").RequireRateLimiting("auth");

        auth.MapGet("/features", async (IConfiguration config, SiteBrandService brand, AiSettingsService aiSettings) =>
        {
            var googleEnabled = !string.IsNullOrWhiteSpace(config["Authentication:Google:ClientId"])
                && !string.IsNullOrWhiteSpace(config["Authentication:Google:ClientSecret"]);
            var require2fa = config.GetValue("Admin:RequireTwoFactor", false);
            var site = await brand.GetAsync();
            var ai = await aiSettings.GetEffectiveAsync();
            return Results.Ok(new AuthFeaturesDto(
                googleEnabled, require2fa, site.Name, site.Domain, site.Tagline, ai.RequireSubscription));
        }).AllowAnonymous();

        auth.MapPost("/register", async (AuthRegisterRequest request, IValidator<AuthRegisterRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var (response, error) = await authService.RegisterAsync(request);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        });

        auth.MapPost("/confirm-email", async (ConfirmEmailRequest request, IValidator<ConfirmEmailRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var (response, error) = await authService.ConfirmEmailAsync(request);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        }).AllowAnonymous();

        auth.MapPost("/resend-confirmation", async (ResendConfirmationRequest request, IValidator<ResendConfirmationRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var response = await authService.ResendConfirmationAsync(request);
            return Results.Ok(response);
        }).AllowAnonymous();

        auth.MapPost("/forgot-password", async (ForgotPasswordRequest request, IValidator<ForgotPasswordRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var response = await authService.RequestPasswordResetAsync(request);
            return Results.Ok(response);
        }).AllowAnonymous();

        auth.MapPost("/reset-password", async (ResetPasswordRequest request, IValidator<ResetPasswordRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var (ok, error) = await authService.ResetPasswordAsync(request);
            return ok ? Results.Ok(new { message = "Password updated." }) : Results.BadRequest(new { error });
        }).AllowAnonymous();

        auth.MapPost("/login", async (AuthLoginRequest request, IValidator<AuthLoginRequest> validator, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.Unauthorized();
            var (response, error) = await authService.LoginAsync(request);
            if (error is not null && error.Contains("Confirm your email", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { error });
            return error is null ? Results.Ok(response) : Results.Unauthorized();
        });

        auth.MapPost("/2fa/verify", async (ClaimsPrincipal user, TwoFactorVerifyRequest request, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Results.Unauthorized();
            var (response, error) = await authService.VerifyTwoFactorAsync(userId, request.Code, request.RememberMe);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        }).RequireAuthorization();

        auth.MapPost("/2fa/recovery", async (ClaimsPrincipal user, TwoFactorRecoveryRequest request, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Results.Unauthorized();
            var (response, error) = await authService.RedeemRecoveryCodeAsync(userId, request.RecoveryCode, request.RememberMe);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        }).RequireAuthorization();

        auth.MapGet("/google-photos/callback", async (
            string? code,
            string? state,
            string? error,
            HttpRequest http,
            PhotoLibraryService libraries,
            IConfiguration config) =>
        {
            var web = (config["Email:PublicWebUrl"] ?? "http://localhost:8080").TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(error) || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
                return Results.Redirect(web + "/settings#photos");
            var redirect = $"{http.Scheme}://{http.Host}/api/auth/google-photos/callback";
            var (returnUrl, _) = await libraries.CompleteGoogleOAuthAsync(code, state, redirect);
            if (string.IsNullOrWhiteSpace(returnUrl) || !returnUrl.StartsWith('/'))
                returnUrl = "/settings#photos";
            return Results.Redirect(web + returnUrl);
        }).AllowAnonymous();

        auth.MapGet("/external/google", (HttpContext http, IConfiguration config) =>
        {
            if (string.IsNullOrWhiteSpace(config["Authentication:Google:ClientId"]))
                return Results.BadRequest(new { error = "Google login is not configured." });
            var props = new AuthenticationProperties
            {
                RedirectUri = "/api/auth/external/google/callback"
            };
            return Results.Challenge(props, [Microsoft.AspNetCore.Authentication.Google.GoogleDefaults.AuthenticationScheme]);
        });

        auth.MapGet("/external/google/callback", async (
            HttpContext http,
            AuthService authService,
            ExternalLoginCodeStore codeStore,
            IConfiguration config) =>
        {
            var result = await http.AuthenticateAsync(Microsoft.AspNetCore.Authentication.Google.GoogleDefaults.AuthenticationScheme);
            if (!result.Succeeded)
                return Results.Unauthorized();

            var email = result.Principal.FindFirstValue(ClaimTypes.Email)
                ?? result.Principal.FindFirstValue("email");
            var name = result.Principal.FindFirstValue(ClaimTypes.Name) ?? email ?? "Google User";
            var key = result.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? result.Principal.FindFirstValue("sub");
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(key))
                return Results.BadRequest(new { error = "Google account did not provide email." });

            var (response, error) = await authService.ExternalLoginOrCreateAsync("Google", key, email, name);
            if (error is not null || response is null)
                return Results.BadRequest(new { error });

            var code = await codeStore.StoreAsync(response);
            var webOrigin = config.GetSection("Cors:Origins").Get<string[]>()?.FirstOrDefault() ?? "http://localhost:8080";
            var dest = $"{webOrigin.TrimEnd('/')}/login?external=1&code={Uri.EscapeDataString(code)}";
            return Results.Redirect(dest);
        }).AllowAnonymous();

        auth.MapPost("/external/exchange", async (ExternalExchangeRequest request, IValidator<ExternalExchangeRequest> validator, ExternalLoginCodeStore codeStore) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var response = await codeStore.RedeemAsync(request.Code);
            return response is null
                ? Results.BadRequest(new { error = "Invalid or expired external login code." })
                : Results.Ok(response);
        }).AllowAnonymous();

        auth.MapPost("/external/google/stub", async (GoogleStubLoginRequest request, AuthService authService, IHostEnvironment env) =>
        {
            if (!env.IsEnvironment("Testing") && !env.IsDevelopment())
                return Results.NotFound();
            var (response, error) = await authService.ExternalLoginOrCreateAsync(
                "Google",
                request.ProviderKey,
                request.Email,
                request.DisplayName ?? request.Email);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        });

        var api = app.MapGroup("/api").RequireAuthorization().RequireRateLimiting("api");

        api.MapGet("/me/settings", async (ClaimsPrincipal user, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await authService.GetUserSettingsAsync(userId));
        });
        api.MapGet("/me/ai-access", async (ClaimsPrincipal user, AiAccessService access, CancellationToken ct) =>
            Results.Ok(await access.GetAsync(user.FindFirstValue(ClaimTypes.NameIdentifier), ct)));
        api.MapGet("/me/interview-llm", async (AiSettingsService aiSettings, CancellationToken ct) =>
        {
            var runtime = await aiSettings.GetInterviewRuntimeAsync(ct);
            return Results.Ok(new InterviewLlmPublicDto(
                runtime.Provider,
                runtime.DisplayName,
                runtime.IsCloud,
                AiProviderCatalog.InterviewConsentCopy(runtime.Provider)));
        });
        api.MapPut("/me/settings", async (ClaimsPrincipal user, UpdateUserSettingsRequest request, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await authService.UpdateUserSettingsAsync(userId, request));
        });
        api.MapGet("/me/account/deletion", async (ClaimsPrincipal user, AccountDeletionService deletion, CancellationToken ct) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var status = await deletion.GetStatusAsync(userId, ct);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });
        api.MapPost("/me/account/deletion", async (ClaimsPrincipal user, DeleteAccountRequest request, AccountDeletionService deletion, CancellationToken ct) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (status, error) = await deletion.RequestAsync(userId, request, ct);
            return error is null ? Results.Ok(status) : Results.BadRequest(new { error });
        });
        api.MapDelete("/me/account/deletion", async (ClaimsPrincipal user, AccountDeletionService deletion) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var error = await deletion.RestoreAsync(userId);
            return error is null ? Results.NoContent() : Results.BadRequest(new { error });
        });
        api.MapGet("/me/export", async (ClaimsPrincipal user, HttpContext http, AccountExportService exports, CancellationToken ct) =>
        {
            var prepared = await exports.PrepareAsync(user, ct);
            return prepared is null
                ? Results.Unauthorized()
                : ZipDownload.Stream(
                    http,
                    output => exports.WriteAsync(prepared, output, ct),
                    $"account-export-{DateTime.UtcNow:yyyy-MM-dd}.zip");
        });
        api.MapGet("/me/2fa/setup", async (ClaimsPrincipal user, string? currentPassword, string? code, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (response, error) = await authService.BeginTwoFactorSetupAsync(userId, currentPassword, code);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        });
        api.MapPost("/me/2fa/setup/begin", async (ClaimsPrincipal user, TwoFactorBeginSetupRequest? request, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (response, error) = await authService.BeginTwoFactorSetupAsync(
                userId, request?.CurrentPassword, request?.Code);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        });
        api.MapPost("/me/2fa/setup", async (ClaimsPrincipal user, TwoFactorConfirmRequest request, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (response, error) = await authService.ConfirmTwoFactorSetupAsync(userId, request);
            return error is null ? Results.Ok(response) : Results.BadRequest(new { error });
        });
        api.MapDelete("/me/logins/Google", async (ClaimsPrincipal user, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (ok, error) = await authService.UnlinkLoginAsync(userId, "Google");
            return ok ? Results.Ok() : Results.BadRequest(new { error });
        });
        api.MapPost("/me/logins/Google/stub", async (ClaimsPrincipal user, GoogleStubLinkRequest request, AuthService authService, IHostEnvironment env) =>
        {
            if (!env.IsEnvironment("Testing") && !env.IsDevelopment())
                return Results.NotFound();
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var (ok, error) = await authService.LinkLoginAsync(userId, "Google", request.ProviderKey);
            return ok ? Results.Ok() : Results.BadRequest(new { error });
        });

        api.MapGet("/me/home-feed", async (
            ClaimsPrincipal user,
            HomeFeedService homeFeed,
            UserManager<ApplicationUser> users,
            CancellationToken ct) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
            var feed = await homeFeed.GetAsync(userId, email, ct);

            var sharerIds = feed.Items
                .Select(i => i.SharedByUserId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList()!;

            if (sharerIds.Count == 0)
                return Results.Ok(feed);

            var userMap = await users.Users
                .Where(u => sharerIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, StringComparer.Ordinal, ct);

            var enriched = feed.Items.Select(item =>
            {
                if (string.IsNullOrWhiteSpace(item.SharedByUserId)
                    || !userMap.TryGetValue(item.SharedByUserId, out var u))
                    return item;
                return item with { SharedByDisplayName = u.DisplayName ?? u.Email };
            }).ToList();

            return Results.Ok(feed with { Items = enriched });
        });

        return app;
    }
}
