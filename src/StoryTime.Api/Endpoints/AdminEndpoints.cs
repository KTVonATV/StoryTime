using System.Security.Claims;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Application.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api.Endpoints;

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/internal/interview-llm", async (
            HttpContext http,
            AiSettingsService aiSettings,
            CancellationToken ct) =>
        {
            var options = await aiSettings.GetEffectiveAsync(ct);
            var provided = http.Request.Headers["X-StoryTime-Worker-Key"].ToString();
            if (!InterviewWorkerAuth.Matches(options.InterviewWorkerKey, provided))
                return Results.Unauthorized();

            var runtime = await aiSettings.GetInterviewRuntimeAsync(ct);
            var baseUrl = runtime.UseDeterministic
                ? ""
                : AiProviderCatalog.OpenAiCompatibleV1Base(runtime.BaseUrl);
            return Results.Ok(new InterviewLlmWorkerDto(
                runtime.Provider,
                runtime.DisplayName,
                runtime.IsCloud,
                baseUrl,
                runtime.ChatModel,
                runtime.ApiKey));
        }).AllowAnonymous().RequireRateLimiting("api");

        var admin = app.MapGroup("/api/admin").RequireAuthorization("AdminOnly").RequireRateLimiting("api");

        admin.MapGet("/users", async (AuthService authService) => Results.Ok(await authService.ListUsersAsync()));
        admin.MapPost("/users/{id}/roles", async (string id, UpdateUserRolesRequest request, AuthService authService) =>
        {
            var (user, error) = await authService.UpdateRolesAsync(id, request);
            return error is null ? Results.Ok(user) : Results.BadRequest(new { error });
        });
        admin.MapPost("/users/{id}/confirm-email", async (string id, AuthService authService) =>
        {
            var (user, error) = await authService.ConfirmEmailByAdminAsync(id);
            return error is null ? Results.Ok(user) : Results.BadRequest(new { error });
        });
        admin.MapPut("/users/{id}/ai-subscription", async (string id, UpdateAiSubscriptionRequest request, AuthService authService) =>
        {
            var (user, error) = await authService.SetAiSubscriptionAsync(id, request.Subscribed);
            return error is null ? Results.Ok(user) : Results.BadRequest(new { error });
        });
        admin.MapPost("/users/{id}/resend-confirmation", async (string id, AuthService authService) =>
        {
            var (ok, error) = await authService.ResendConfirmationByAdminAsync(id);
            return ok ? Results.Ok(new { message = "Confirmation email sent." }) : Results.BadRequest(new { error });
        });
        admin.MapGet("/settings", async (AdminSettingsService service) => Results.Ok(await service.ListAsync()));
        admin.MapPut("/settings", async (ClaimsPrincipal user, UpsertSystemSettingsRequest request, AdminSettingsService service) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await service.UpsertAsync(userId, request));
        });
        admin.MapPost("/email/test", async (
            ClaimsPrincipal user,
            AdminEmailTestRequest? request,
            IEmailSettingsProvider emailSettings,
            SiteBrandService brand,
            IEmailSender email,
            CancellationToken ct) =>
        {
            var to = string.IsNullOrWhiteSpace(request?.To)
                ? user.FindFirstValue(ClaimTypes.Email)
                : request!.To!.Trim();
            if (string.IsNullOrWhiteSpace(to))
                return Results.BadRequest(new { error = "No recipient email address." });

            var options = await emailSettings.GetEffectiveAsync(ct);
            if (!options.IsSmtpConfigured)
                return Results.BadRequest(new { error = "SMTP is not configured. Set SMTP host in Admin settings first." });

            var site = await brand.GetAsync(ct);
            var siteName = options.ResolveFromName(site.Name, site.Domain);
            var sent = await email.SendAsync(EmailComposer.SmtpTest(to, siteName), ct);
            return sent
                ? Results.Ok(new { message = $"Test email sent to {to}." })
                : Results.BadRequest(new { error = "Send failed. Check SMTP host, port, credentials, and API logs." });
        });
        admin.MapGet("/health", async (
            AiSettingsService aiSettings,
            IEmailSettingsProvider emailSettings,
            StoryTimeDbContext db,
            IHttpClientFactory httpFactory,
            CancellationToken ct) =>
        {
            var dbOk = false;
            try
            {
                dbOk = await db.Database.CanConnectAsync(ct);
            }
            catch { /* reported below */ }

            var ai = await aiSettings.GetEffectiveAsync(ct);
            var provider = ai.Provider;
            var aiStatus = "ok";
            string? aiDetail = null;
            if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var baseUrl = ai.BaseUrl.TrimEnd('/');
                    var client = httpFactory.CreateClient();
                    client.Timeout = TimeSpan.FromSeconds(4);
                    var response = await client.GetAsync($"{baseUrl}/api/tags", ct);
                    aiStatus = response.IsSuccessStatusCode ? "ok" : $"http_{(int)response.StatusCode}";
                    aiDetail = response.IsSuccessStatusCode
                        ? $"Reached Ollama at {baseUrl} · model {ai.ChatModel}"
                        : $"Ollama returned {(int)response.StatusCode}";
                }
                catch (Exception ex)
                {
                    aiStatus = "unreachable";
                    aiDetail = ex.Message;
                }
            }
            else if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
            {
                aiStatus = string.IsNullOrWhiteSpace(ai.ApiKey) ? "missing_api_key" : "configured";
                aiDetail = $"Gemini · model {ai.ChatModel}";
            }
            else if (AiProviderCatalog.UsesOpenAiApi(provider))
            {
                aiStatus = string.IsNullOrWhiteSpace(ai.ApiKey) ? "missing_api_key" : "configured";
                aiDetail = $"{AiProviderCatalog.DisplayName(provider)} at {ai.BaseUrl} · model {ai.ChatModel}";
            }
            else if (AiProviderCatalog.IsDeterministic(provider))
            {
                aiDetail = "Deterministic offline provider.";
            }
            else
            {
                aiDetail = $"Provider {provider}.";
            }

            var emailOptions = await emailSettings.GetEffectiveAsync(ct);
            string emailStatus;
            string? emailDetail;
            if (!emailOptions.IsSmtpConfigured)
            {
                emailStatus = "not_configured";
                emailDetail = "Set SMTP host in Admin → Email to send confirmation, password reset, and invite mail.";
            }
            else
            {
                emailStatus = "configured";
                emailDetail = $"{emailOptions.SmtpHost}:{emailOptions.SmtpPort} · from {emailOptions.FromAddress}";
                if (!string.IsNullOrWhiteSpace(emailOptions.PublicWebUrl))
                    emailDetail += $" · links {emailOptions.PublicWebUrl}";
            }

            var interview = await aiSettings.GetInterviewRuntimeAsync(ct);
            string interviewStatus;
            string? interviewDetail;
            if (interview.IsCloud)
            {
                interviewStatus = string.IsNullOrWhiteSpace(interview.ApiKey) ? "missing_api_key" : "configured";
                interviewDetail = $"{interview.DisplayName} · model {interview.ChatModel}";
            }
            else if (interview.UseDeterministic)
            {
                interviewStatus = "ok";
                interviewDetail = "Local deterministic interviewer (tests / offline).";
            }
            else
            {
                interviewStatus = "ok";
                interviewDetail = $"{interview.DisplayName} · model {interview.ChatModel}";
            }

            return Results.Ok(new AdminHealthDto(
                "ok",
                dbOk ? "ok" : "error",
                AiProviderCatalog.DisplayName(provider),
                aiStatus,
                aiDetail,
                emailStatus,
                emailDetail,
                interview.DisplayName,
                interviewStatus,
                interviewDetail));
        });

        return app;
    }
}
