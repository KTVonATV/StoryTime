using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using StoryTime.Application.DTOs;

namespace StoryTime.Web.Services;

public class ApiClient
{
    private readonly HttpClient _http;
    private readonly AuthState _auth;

    public ApiClient(HttpClient http, AuthState auth)
    {
        _http = http;
        _auth = auth;
    }

    /// <summary>Why the last save failed, for a page to show. Null after a save that worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>The saved record, or null with the reason in <see cref="LastError"/>.</summary>
    private async Task<T?> ReadOrFailAsync<T>(HttpResponseMessage response) where T : class
    {
        LastError = null;
        if (response.IsSuccessStatusCode)
            return await response.Content.ReadFromJsonAsync<T>();

        LastError = response.StatusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => "You have been signed out. Sign in again to save this.",
            System.Net.HttpStatusCode.Forbidden => "You do not have permission to change this archive.",
            _ => await ReadErrorAsync(response) ?? $"That did not work ({(int)response.StatusCode}). Try again in a moment.",
        };
        return null;
    }

    private async Task ApplyAuthAsync()
    {
        await _auth.EnsureHydratedAsync();
        if (!string.IsNullOrWhiteSpace(_auth.Token) && JwtExpiry.IsExpired(_auth.Token))
            await _auth.ClearAsync();
        _http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(_auth.Token)
            ? null
            : new AuthenticationHeaderValue("Bearer", _auth.Token);
    }

    private async Task DropIfUnauthorizedAsync(HttpResponseMessage response)
    {
        // Deleted from another device: the layout moves the person to the restore page.
        if (response.Headers.TryGetValues(AccountDeletionHeader.Name, out var values)
            && DateTimeOffset.TryParse(values.FirstOrDefault(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var scheduledFor))
        {
            await _auth.SetDeletionScheduledAsync(scheduledFor);
            return;
        }

        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
            return;
        if (string.IsNullOrWhiteSpace(_auth.Token))
            return;
        await _auth.ClearAsync();
    }

    private async Task<T?> GetJsonAsync<T>(string url, bool allowAnonymous = false)
    {
        if (!allowAnonymous)
            await ApplyAuthAsync();
        if (!allowAnonymous && string.IsNullOrWhiteSpace(_auth.Token))
            return default;
        try
        {
            using var response = await _http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                await DropIfUnauthorizedAsync(response);
                return default;
            }
            return await response.Content.ReadFromJsonAsync<T>();
        }
        catch (HttpRequestException)
        {
            return default;
        }
        catch (TaskCanceledException)
        {
            return default;
        }
    }

    private async Task<IReadOnlyList<T>> GetListAsync<T>(string url) =>
        await GetJsonAsync<IReadOnlyList<T>>(url) ?? [];

    public async Task<(AuthResponse? Auth, string? Error)> RegisterAsync(AuthRegisterRequest request)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync("/api/auth/register", request);
        }
        catch (HttpRequestException)
        {
            return (null, "Could not reach the API. Check that the site is up and try again.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Registration timed out. Try again.");
        }

        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorAsync(response) ?? $"Registration failed ({(int)response.StatusCode}).");

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is null)
            return (null, "Registration returned an empty response.");

        if (auth.RequiresEmailConfirmation)
        {
            if (!string.IsNullOrWhiteSpace(auth.EmailConfirmationToken))
            {
                var confirmed = await ConfirmEmailAsync(new ConfirmEmailRequest(auth.Email, auth.EmailConfirmationToken));
                return confirmed is null
                    ? (null, "Account created, but email confirmation failed. Try signing in or use the confirmation link.")
                    : (confirmed, null);
            }
            return (auth, null);
        }

        await _auth.SetAsync(auth);
        await ResolveArchiveNameAsync();
        return (auth, null);
    }

    public async Task<AuthResponse?> ConfirmEmailAsync(ConfirmEmailRequest request)
    {
        var response = await _http.PostAsJsonAsync("/api/auth/confirm-email", request);
        if (!response.IsSuccessStatusCode) return null;
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is not null)
        {
            await _auth.SetAsync(auth);
            if (!auth.RequiresTwoFactor && !auth.RequiresTwoFactorSetup)
                await ResolveArchiveNameAsync();
        }
        return auth;
    }

    public async Task<(ForgotPasswordResponse? Response, string? Error)> RequestPasswordResetAsync(ForgotPasswordRequest request)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync("/api/auth/forgot-password", request);
        }
        catch (HttpRequestException)
        {
            return (null, "Could not reach the API. Check that the site is up and try again.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Request timed out. Try again.");
        }

        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorAsync(response) ?? $"Request failed ({(int)response.StatusCode}).");

        var body = await response.Content.ReadFromJsonAsync<ForgotPasswordResponse>();
        return body is null ? (null, "Empty response from server.") : (body, null);
    }

    public async Task<(bool Ok, string? Error)> ResetPasswordAsync(ResetPasswordRequest request)
    {
        var response = await _http.PostAsJsonAsync("/api/auth/reset-password", request);
        if (response.IsSuccessStatusCode) return (true, null);
        return (false, await ReadErrorAsync(response) ?? "Invalid or expired reset link.");
    }

    public async Task<(ResendConfirmationResponse? Response, string? Error)> ResendConfirmationAsync(ResendConfirmationRequest request)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync("/api/auth/resend-confirmation", request);
        }
        catch (HttpRequestException)
        {
            return (null, "Could not reach the API. Check that the site is up and try again.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Request timed out. Try again.");
        }

        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            return (null, "Too many attempts. Wait a minute and try again.");

        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorAsync(response) ?? $"Request failed ({(int)response.StatusCode}).");

        var body = await response.Content.ReadFromJsonAsync<ResendConfirmationResponse>();
        return body is null ? (null, "Empty response from server.") : (body, null);
    }

    public async Task<(AuthResponse? Auth, string? Error)> LoginAsync(AuthLoginRequest request)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync("/api/auth/login", request);
        }
        catch (HttpRequestException)
        {
            return (null, "Could not reach the API. Check that the site is up and try again.");
        }
        catch (TaskCanceledException)
        {
            return (null, "Sign-in timed out. Try again.");
        }

        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            return (null, "Too many sign-in attempts. Wait a minute and try again.");

        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorAsync(response) ?? "Invalid credentials or email not confirmed.");

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is null)
            return (null, "Sign-in returned an empty response.");

        await _auth.SetAsync(auth, request.RememberMe && !auth.RequiresTwoFactor && !auth.RequiresTwoFactorSetup);
        if (!auth.RequiresTwoFactor && !auth.RequiresTwoFactorSetup)
            await ResolveArchiveNameAsync();
        return (auth, null);
    }

    public async Task<AuthResponse?> ExchangeExternalCodeAsync(string code)
    {
        var response = await _http.PostAsJsonAsync("/api/auth/external/exchange", new ExternalExchangeRequest(code));
        if (!response.IsSuccessStatusCode) return null;
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is not null)
        {
            await _auth.SetAsync(auth);
            if (!auth.RequiresTwoFactor && !auth.RequiresTwoFactorSetup)
                await ResolveArchiveNameAsync();
        }
        return auth;
    }

    public async Task<AuthResponse?> VerifyTwoFactorAsync(TwoFactorVerifyRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/auth/2fa/verify", request);
        if (!response.IsSuccessStatusCode) return null;
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is not null)
        {
            await _auth.SetAsync(auth, request.RememberMe);
            await ResolveArchiveNameAsync();
        }
        return auth;
    }

    /// <summary>Signs in with one of the saved recovery codes when the authenticator app is not available.</summary>
    public async Task<(AuthResponse? Auth, string? Error)> RedeemRecoveryCodeAsync(TwoFactorRecoveryRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/auth/2fa/recovery", request);
        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorAsync(response) ?? "That recovery code did not work.");
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is null)
            return (null, "Sign-in returned an empty response.");
        await _auth.SetAsync(auth, request.RememberMe);
        await ResolveArchiveNameAsync();
        return (auth, null);
    }

    public async Task<UserSettingsDto?> GetMySettingsAsync()
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<UserSettingsDto>("/api/me/settings");
    }

    public Task<AccountDeletionStatusDto?> GetAccountDeletionAsync() =>
        GetJsonAsync<AccountDeletionStatusDto>("/api/me/account/deletion");

    /// <summary>Returns an error to show, or null when the account is now scheduled for deletion.</summary>
    public async Task<string?> DeleteAccountAsync(DeleteAccountRequest request)
    {
        await ApplyAuthAsync();
        try
        {
            using var response = await _http.PostAsJsonAsync("/api/me/account/deletion", request);
            if (!response.IsSuccessStatusCode)
            {
                await DropIfUnauthorizedAsync(response);
                return await ReadErrorAsync(response) ?? "Could not delete your account. Try again in a moment.";
            }
            var status = await response.Content.ReadFromJsonAsync<AccountDeletionStatusDto>();
            await _auth.SetDeletionScheduledAsync(status?.ScheduledFor);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach the server. Try again in a moment.";
        }
    }

    /// <summary>Returns an error to show, or null when the account works again.</summary>
    public async Task<string?> RestoreAccountAsync()
    {
        await ApplyAuthAsync();
        try
        {
            using var response = await _http.DeleteAsync("/api/me/account/deletion");
            if (!response.IsSuccessStatusCode)
            {
                await DropIfUnauthorizedAsync(response);
                return await ReadErrorAsync(response) ?? "Could not restore your account. Try again in a moment.";
            }
            await _auth.SetDeletionScheduledAsync(null);
            await ResolveArchiveNameAsync();
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Could not reach the server. Try again in a moment.";
        }
    }

    public async Task<HomeFeedDto?> GetHomeFeedAsync()
    {
        await ApplyAuthAsync();
        var feed = await GetJsonAsync<HomeFeedDto>("/api/me/home-feed");
        if (feed is not null)
            _auth.ApplyHomeContext(feed);
        return feed;
    }

    public async Task<UserSettingsDto?> UpdateMySettingsAsync(UpdateUserSettingsRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync("/api/me/settings", request);
        return await ReadOrFailAsync<UserSettingsDto>(response);
    }

    public async Task<TwoFactorSetupResponse?> BeginTwoFactorSetupAsync(string? currentPassword = null, string? code = null)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/me/2fa/setup/begin",
            new TwoFactorBeginSetupRequest(currentPassword, code));
        return await ReadOrFailAsync<TwoFactorSetupResponse>(response);
    }

    public async Task<AuthResponse?> ConfirmTwoFactorSetupAsync(string code)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/me/2fa/setup", new TwoFactorConfirmRequest(code));
        if (!response.IsSuccessStatusCode) return null;
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is not null) await _auth.SetAsync(auth);
        return auth;
    }

    public async Task<IReadOnlyList<AdminUserDto>> GetAdminUsersAsync()
    {
        await ApplyAuthAsync();
        return await GetListAsync<AdminUserDto>("/api/admin/users");
    }

    public async Task<AdminUserDto?> UpdateUserRolesAsync(string userId, IReadOnlyList<string> roles)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/admin/users/{userId}/roles", new UpdateUserRolesRequest(roles));
        return await ReadOrFailAsync<AdminUserDto>(response);
    }

    public async Task<(AdminUserDto? User, string? Error)> ConfirmUserEmailAsync(string userId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/admin/users/{userId}/confirm-email", new { });
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<AdminUserDto>(), null);
        return (null, await ReadErrorAsync(response) ?? "Could not confirm email.");
    }

    public async Task<(bool Ok, string? Error)> ResendUserConfirmationAsync(string userId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/admin/users/{userId}/resend-confirmation", new { });
        if (response.IsSuccessStatusCode)
            return (true, null);
        return (false, await ReadErrorAsync(response) ?? "Could not resend confirmation.");
    }

    public async Task<IReadOnlyList<SystemSettingDto>> GetAdminSettingsAsync()
    {
        await ApplyAuthAsync();
        return await GetListAsync<SystemSettingDto>("/api/admin/settings");
    }

    public async Task<IReadOnlyList<SystemSettingDto>> UpdateAdminSettingsAsync(IReadOnlyDictionary<string, string> settings)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync("/api/admin/settings", new UpsertSystemSettingsRequest(settings));
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<SystemSettingDto>>() ?? []
            : [];
    }

    public async Task<AdminHealthDto?> GetAdminHealthAsync()
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<AdminHealthDto>("/api/admin/health");
    }

    public async Task<AiAccessDto?> GetAiAccessAsync()
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<AiAccessDto>("/api/me/ai-access");
    }

    public async Task<(AdminUserDto? User, string? Error)> SetAiSubscriptionAsync(string userId, bool subscribed)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync(
            $"/api/admin/users/{userId}/ai-subscription", new UpdateAiSubscriptionRequest(subscribed));
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<AdminUserDto>(), null);
        return (null, await ReadErrorAsync(response) ?? "Could not change the AI subscription.");
    }

    public async Task<InterviewLlmPublicDto?> GetInterviewLlmAsync()
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<InterviewLlmPublicDto>("/api/me/interview-llm");
    }

    public async Task<(bool Ok, string? Message)> SendAdminTestEmailAsync()
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/admin/email/test", new AdminEmailTestRequest());
        if (response.IsSuccessStatusCode)
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var message = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "Test email sent.";
            return (true, message);
        }

        return (false, await ReadErrorAsync(response) ?? "Test send failed.");
    }

    public async Task<IReadOnlyList<FamilyDto>> GetFamiliesAsync()
    {
        await ApplyAuthAsync();
        return await GetListAsync<FamilyDto>("/api/families");
    }

    public async Task<FamilyDto?> CreateFamilyAsync(string name)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/families", new CreateFamilyRequest(name));
        return await ReadOrFailAsync<FamilyDto>(response);
    }

    public async Task<FamilyMembershipDto?> InviteToFamilyAsync(Guid familyId, string email, string role = "Contributor")
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/families/{familyId}/invites", new FamilyInviteRequest(email, role));
        return await ReadOrFailAsync<FamilyMembershipDto>(response);
    }

    public async Task<FamilyMembershipDto?> GetFamilyInviteAsync(Guid membershipId)
    {
        await ApplyAuthAsync();
        var response = await _http.GetAsync($"/api/families/invites/{membershipId}");
        return await ReadOrFailAsync<FamilyMembershipDto>(response);
    }

    public async Task<FamilyMembershipDto?> AcceptFamilyInviteAsync(Guid membershipId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membershipId));
        return await ReadOrFailAsync<FamilyMembershipDto>(response);
    }

    public async Task<IReadOnlyList<FamilyMembershipDto>> GetFamilyMembersAsync(Guid familyId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<FamilyMembershipDto>($"/api/families/{familyId}/members");
    }

    public async Task<bool> RemoveFamilyMemberAsync(Guid familyId, Guid membershipId)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/families/{familyId}/members/{membershipId}");
        return response.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<StoryShareDto>> GetFamilyFeedAsync(Guid familyId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<StoryShareDto>($"/api/families/{familyId}/feed");
    }

    public async Task<IReadOnlyList<StoryShareDto>> ShareStoryAsync(Guid archiveId, CreateStoryShareRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/shares", request);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<StoryShareDto>>() ?? []
            : [];
    }

    public async Task<IReadOnlyList<StoryShareDto>> ShareStoriesBulkAsync(Guid archiveId, CreateBulkStoryShareRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/shares/bulk", request);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<StoryShareDto>>() ?? []
            : [];
    }

    public async Task<IReadOnlyList<StoryShareDto>> GetOutgoingSharesAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<StoryShareDto>($"/api/archives/{archiveId}/shares");
    }

    public async Task<IReadOnlyList<ShareSuggestionDto>> GetShareSuggestionsAsync(
        Guid archiveId,
        IReadOnlyList<Guid>? mentionedPersonIds = null)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/curiosity/share-suggestions",
            new ShareSuggestionsRequest(mentionedPersonIds));
        await DropIfUnauthorizedAsync(response);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<ShareSuggestionDto>>() ?? []
            : [];
    }

    public async Task<FamilySafeSummaryDto?> DraftFamilySafeSummaryAsync(Guid archiveId, FamilySafeSummaryRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/shares/family-safe-summary", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<FamilySafeSummaryDto>(response);
    }

    public async Task<bool> UnshareAsync(Guid familyId, Guid shareId)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/families/{familyId}/shares/{shareId}");
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UnshareFromArchiveAsync(Guid archiveId, Guid shareId)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/archives/{archiveId}/shares/{shareId}");
        return response.IsSuccessStatusCode;
    }

    public async Task<ArchiveDto?> UpdateArchiveSettingsAsync(Guid archiveId, UpdateArchiveSettingsRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync($"/api/archives/{archiveId}/settings", request);
        return await ReadOrFailAsync<ArchiveDto>(response);
    }

    public async Task<FirstRunStatusDto?> GetFirstRunAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<FirstRunStatusDto>($"/api/archives/{archiveId}/first-run");
    }

    public async Task<FirstRunCompleteResultDto?> CompleteFirstRunAsync(Guid archiveId, FirstRunCompleteRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/first-run", request);
        return await ReadOrFailAsync<FirstRunCompleteResultDto>(response);
    }

    public async Task<FirstRunCompleteResultDto?> SkipFirstRunAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/first-run/skip", null);
        return await ReadOrFailAsync<FirstRunCompleteResultDto>(response);
    }

    /// <summary>Backfills ArchiveName when only DefaultArchiveId is known (login/register).</summary>
    public async Task ResolveArchiveNameAsync()
    {
        await ApplyAuthAsync();
        var archives = await GetListAsync<ArchiveDto>("/api/archives");
        // Life Graph / Interview always use the personal archive.
        var personal = archives.FirstOrDefault(a =>
            string.Equals(a.Kind, "Personal", StringComparison.OrdinalIgnoreCase));
        if (personal is not null)
        {
            if (_auth.ArchiveId != personal.Id || !string.Equals(_auth.ArchiveKind, "Personal", StringComparison.OrdinalIgnoreCase))
                await _auth.SetArchiveAsync(personal.Id, personal.Name, personal.Kind);
            else if (string.IsNullOrWhiteSpace(_auth.ArchiveName))
                await _auth.SetArchiveAsync(personal.Id, personal.Name, personal.Kind);
            return;
        }

        if (_auth.ArchiveId is Guid id && string.IsNullOrWhiteSpace(_auth.ArchiveName))
        {
            var match = archives.FirstOrDefault(a => a.Id == id);
            if (match is not null)
                await _auth.SetArchiveAsync(match.Id, match.Name, match.Kind);
        }
    }

    public async Task<AuthFeaturesDto?> GetAuthFeaturesAsync()
    {
        return await GetJsonAsync<AuthFeaturesDto>("/api/auth/features", allowAnonymous: true);
    }

    public Task<PublicDemoOverviewDto?> GetPublicDemoAsync() =>
        GetJsonAsync<PublicDemoOverviewDto>("/api/demo", allowAnonymous: true);

    public Task<MemoryDto?> GetPublicDemoMemoryAsync(Guid id) =>
        GetJsonAsync<MemoryDto>($"/api/demo/memories/{id}", allowAnonymous: true);

    public Task<NarrativeDto?> GetPublicDemoNarrativeAsync(Guid id) =>
        GetJsonAsync<NarrativeDto>($"/api/demo/narratives/{id}", allowAnonymous: true);


    public async Task<IReadOnlyList<ArchiveDto>> GetArchivesAsync()
    {
        await ApplyAuthAsync();
        return await GetListAsync<ArchiveDto>("/api/archives");
    }

    public async Task<ArchiveDto?> CreateArchiveAsync(CreateArchiveRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync("/api/archives", request);
        if (!response.IsSuccessStatusCode) return null;
        var archive = await response.Content.ReadFromJsonAsync<ArchiveDto>();
        if (archive is not null) await _auth.SetArchiveAsync(archive.Id, archive.Name, archive.Kind);
        return archive;
    }

    public async Task<IReadOnlyList<PersonDto>> GetPeopleAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<PersonDto>($"/api/archives/{archiveId}/people");
    }

    public async Task<PersonDto?> CreatePersonAsync(Guid archiveId, CreatePersonRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/people", request);
        return await ReadOrFailAsync<PersonDto>(response);
    }

    public async Task<PersonDto?> UpdatePersonAsync(Guid archiveId, Guid personId, UpdatePersonRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync($"/api/archives/{archiveId}/people/{personId}", request);
        return await ReadOrFailAsync<PersonDto>(response);
    }

    public async Task<IReadOnlyList<RelationshipDto>> GetRelationshipsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<RelationshipDto>($"/api/archives/{archiveId}/relationships");
    }

    public async Task<RelationshipDto?> CreateRelationshipAsync(Guid archiveId, CreateRelationshipRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/relationships", request);
        return await ReadOrFailAsync<RelationshipDto>(response);
    }

    public async Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<OrganizationDto>($"/api/archives/{archiveId}/organizations");
    }

    public async Task<OrganizationDto?> CreateOrganizationAsync(Guid archiveId, CreateOrganizationRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/organizations", request);
        return await ReadOrFailAsync<OrganizationDto>(response);
    }

    public async Task<IReadOnlyList<GoalDto>> GetGoalsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<GoalDto>($"/api/archives/{archiveId}/goals");
    }

    public async Task<GoalDto?> CreateGoalAsync(Guid archiveId, CreateGoalRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/goals", request);
        return await ReadOrFailAsync<GoalDto>(response);
    }

    public async Task<GoalDto?> UpdateGoalAsync(Guid archiveId, Guid goalId, UpdateGoalRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync($"/api/archives/{archiveId}/goals/{goalId}", request);
        return await ReadOrFailAsync<GoalDto>(response);
    }

    public async Task<IReadOnlyList<DocumentAssetDto>> GetDocumentsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<DocumentAssetDto>($"/api/archives/{archiveId}/documents");
    }

    public async Task<DocumentAssetDto?> CreateDocumentAsync(Guid archiveId, CreateDocumentRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/documents", request);
        return await ReadOrFailAsync<DocumentAssetDto>(response);
    }

    public async Task<IReadOnlyList<TimelineItemDto>> GetTimelineAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<TimelineItemDto>($"/api/archives/{archiveId}/timeline");
    }

    public async Task<IReadOnlyList<LifeEventDto>> GetEventsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<LifeEventDto>($"/api/archives/{archiveId}/events");
    }

    public async Task<IReadOnlyList<LifeEventDto>> GetAnchorEventsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<LifeEventDto>($"/api/archives/{archiveId}/events/anchors");
    }

    public async Task<LifeEventDto?> CreateEventAsync(Guid archiveId, CreateLifeEventRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/events", request);
        return await ReadOrFailAsync<LifeEventDto>(response);
    }

    public async Task<LifeEventDto?> UpdateEventAsync(Guid archiveId, Guid eventId, UpdateLifeEventRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync($"/api/archives/{archiveId}/events/{eventId}", request);
        return await ReadOrFailAsync<LifeEventDto>(response);
    }

    public async Task<bool> DeleteEventAsync(Guid archiveId, Guid eventId)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/archives/{archiveId}/events/{eventId}");
        return response.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<MemoryDto>> GetMemoriesAsync(
        Guid archiveId,
        int? decade = null,
        Guid? personId = null,
        Guid? placeId = null,
        string? topic = null,
        string? mediaType = null,
        string? sort = null)
    {
        await ApplyAuthAsync();
        var qs = new List<string>();
        if (decade is int d) qs.Add($"decade={d}");
        if (personId is Guid pid) qs.Add($"personId={pid:D}");
        if (placeId is Guid plid) qs.Add($"placeId={plid:D}");
        if (!string.IsNullOrWhiteSpace(topic)) qs.Add($"topic={Uri.EscapeDataString(topic)}");
        if (!string.IsNullOrWhiteSpace(mediaType)) qs.Add($"mediaType={Uri.EscapeDataString(mediaType)}");
        if (!string.IsNullOrWhiteSpace(sort)) qs.Add($"sort={Uri.EscapeDataString(sort)}");
        var suffix = qs.Count == 0 ? "" : "?" + string.Join("&", qs);
        return await GetListAsync<MemoryDto>($"/api/archives/{archiveId}/memories{suffix}");
    }

    public async Task<MemoryDetailDto?> GetMemoryAsync(Guid archiveId, Guid memoryId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<MemoryDetailDto>($"/api/archives/{archiveId}/memories/{memoryId}");
    }

    public async Task<MemoryDto?> CreateMemoryAsync(Guid archiveId, CreateMemoryRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/memories", request);
        return await ReadOrFailAsync<MemoryDto>(response);
    }

    public async Task<(MemoryDto? Memory, string? Error)> ImportRecordingAsync(
        Guid archiveId, string fileName, string? contentType, byte[] bytes, string? title)
    {
        await ApplyAuthAsync();
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(bytes);
        if (MediaTypeHeaderValue.TryParse(contentType, out var type))
            part.Headers.ContentType = type;
        form.Add(part, "file", fileName);
        if (!string.IsNullOrWhiteSpace(title))
            form.Add(new StringContent(title.Trim()), "title");
        var response = await _http.PostAsync($"/api/archives/{archiveId}/memories/recordings", form);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<MemoryDto>(), null)
            : (null, await ReadErrorAsync(response));
    }

    public async Task<MemoryDto?> UpdateMemoryAsync(Guid archiveId, Guid memoryId, UpdateMemoryRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PutAsJsonAsync($"/api/archives/{archiveId}/memories/{memoryId}", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<MemoryDto>(response);
    }

    public async Task<DeletedStoryDto?> DeleteMemoryAsync(Guid archiveId, Guid memoryId)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/archives/{archiveId}/memories/{memoryId}");
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<DeletedStoryDto>(response);
    }

    public async Task<IReadOnlyList<DeletedStoryDto>> GetDeletedMemoriesAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<DeletedStoryDto>($"/api/archives/{archiveId}/memories/deleted");
    }

    /// <summary>Returns an error to show, or null when the story is back.</summary>
    public async Task<string?> RestoreMemoryAsync(Guid archiveId, Guid memoryId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/memories/{memoryId}/restore", null);
        await DropIfUnauthorizedAsync(response);
        return response.IsSuccessStatusCode
            ? null
            : await ReadErrorAsync(response) ?? "Could not restore that story. Try again in a moment.";
    }

    public async Task<MemorySuggestionsDto?> GetMemorySuggestionsAsync(Guid archiveId, Guid memoryId, bool useAi)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/memories/{memoryId}/suggestions?ai={(useAi ? "true" : "false")}", new { });
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<MemorySuggestionsDto>(response);
    }

    public async Task<MemoryDto?> AcceptMemorySuggestionsAsync(
        Guid archiveId,
        Guid memoryId,
        AcceptMemorySuggestionsRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/memories/{memoryId}/suggestions/accept",
            request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<MemoryDto>(response);
    }

    public async Task<MergeMemoriesResultDto?> MergeMemoriesAsync(Guid archiveId, MergeMemoriesRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/memories/merge", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<MergeMemoriesResultDto>(response);
    }

    public async Task<SaveSessionStoryResult?> SaveSessionStoryAsync(Guid archiveId, Guid conversationId, bool force = false)
    {
        await ApplyAuthAsync();
        try
        {
            // Memory is landed before slow extraction; keep headroom for enrich + gaps.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var response = await _http.PostAsJsonAsync(
                $"/api/archives/{archiveId}/conversations/{conversationId}/save-story",
                new SaveSessionStoryRequest(force),
                timeout.Token);
            await DropIfUnauthorizedAsync(response);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<SaveSessionStoryResult>(cancellationToken: timeout.Token)
                : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<ConversationDto>> GetConversationsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<ConversationDto>($"/api/archives/{archiveId}/conversations");
    }

    public async Task<ConversationDto?> GetConversationAsync(Guid archiveId, Guid conversationId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<ConversationDto>($"/api/archives/{archiveId}/conversations/{conversationId}");
    }

    public async Task<ConversationDto?> CreateConversationAsync(Guid archiveId, CreateConversationRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<ConversationDto?> StartConversationAsync(Guid archiveId, Guid conversationId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/conversations/{conversationId}/start", null);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<ConversationDto?> AddTurnAsync(Guid archiveId, Guid conversationId, AddTurnRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversationId}/turns", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<string?> NextInterviewQuestionAsync(Guid archiveId, Guid conversationId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/conversations/{conversationId}/next-question", null);
        await DropIfUnauthorizedAsync(response);
        if (!response.IsSuccessStatusCode) return null;
        var dto = await response.Content.ReadFromJsonAsync<NextInterviewQuestionDto>();
        return string.IsNullOrWhiteSpace(dto?.Question) ? null : dto.Question;
    }

    public async Task<ConversationDto?> CompleteConversationAsync(Guid archiveId, Guid conversationId, CompleteConversationRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversationId}/complete", request);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<ConversationDto?> AbandonConversationAsync(Guid archiveId, Guid conversationId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/conversations/{conversationId}/abandon", null);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<CuriosityResultDto?> ProcessConversationAsync(Guid archiveId, Guid conversationId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/conversations/{conversationId}/process", null);
        await DropIfUnauthorizedAsync(response);
        return await ReadOrFailAsync<CuriosityResultDto>(response);
    }

    public async Task<CoverageDto?> GetCoverageAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<CoverageDto>($"/api/archives/{archiveId}/coverage");
    }

    public async Task<CoveragePromptsDto?> GetCoveragePromptsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<CoveragePromptsDto>($"/api/archives/{archiveId}/coverage/prompts");
    }

    public async Task<CoveragePromptsDto?> RefreshCoveragePromptsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/coverage/prompts/refresh", null);
        return await ReadOrFailAsync<CoveragePromptsDto>(response);
    }

    public async Task<PhotoInterviewPlanDto?> GetPhotoInterviewPlanAsync(
        Guid archiveId,
        string? pass = null,
        bool cognitiveSupport = false,
        IEnumerable<Guid>? excludeMediaIds = null,
        string? hint = null)
    {
        await ApplyAuthAsync();
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(pass)) qs.Add($"pass={Uri.EscapeDataString(pass)}");
        if (cognitiveSupport) qs.Add("cognitiveSupport=true");
        if (!string.IsNullOrWhiteSpace(hint)) qs.Add($"hint={Uri.EscapeDataString(hint)}");
        if (excludeMediaIds is not null)
        {
            var csv = string.Join(",", excludeMediaIds.Select(id => id.ToString("D")));
            if (!string.IsNullOrWhiteSpace(csv)) qs.Add($"exclude={Uri.EscapeDataString(csv)}");
        }
        var url = $"/api/archives/{archiveId}/curiosity/photo-interview";
        if (qs.Count > 0) url += "?" + string.Join("&", qs);
        return await GetJsonAsync<PhotoInterviewPlanDto>(url);
    }

    public async Task<ConversationDto?> SetPromptingMediaAsync(Guid archiveId, Guid conversationId, Guid? mediaAssetId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/conversations/{conversationId}/prompting-media",
            new SetPromptingMediaRequest(mediaAssetId));
        return await ReadOrFailAsync<ConversationDto>(response);
    }

    public async Task<string?> GetMediaContentDataUrlAsync(Guid archiveId, Guid mediaId)
    {
        await ApplyAuthAsync();
        var response = await _http.GetAsync($"/api/archives/{archiveId}/media/{mediaId}/content");
        if (!response.IsSuccessStatusCode) return null;
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length == 0) return null;
        var mime = response.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    public async Task<IReadOnlyList<PhotoLibraryDto>> GetPhotoLibrariesAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<PhotoLibraryDto>($"/api/archives/{archiveId}/media/libraries");
    }

    public async Task<PhotoLibraryDto?> ConnectImmichAsync(Guid archiveId, ConnectImmichRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/media/libraries/immich", request);
        return await ReadOrFailAsync<PhotoLibraryDto>(response);
    }

    public async Task<PhotoLibraryDto?> ConnectLocalLibraryAsync(Guid archiveId, ConnectLocalLibraryRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/media/libraries/local", request);
        return await ReadOrFailAsync<PhotoLibraryDto>(response);
    }

    public async Task<PhotoLibraryDto?> ConnectApplePhotosAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/media/libraries/apple", null);
        return await ReadOrFailAsync<PhotoLibraryDto>(response);
    }

    public async Task<PhotoLibraryDto?> TestPhotoLibraryAsync(Guid archiveId, string provider)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/media/libraries/{Uri.EscapeDataString(provider)}/test", null);
        return await ReadOrFailAsync<PhotoLibraryDto>(response);
    }

    public async Task<bool> DisconnectPhotoLibraryAsync(Guid archiveId, string provider)
    {
        await ApplyAuthAsync();
        var response = await _http.DeleteAsync($"/api/archives/{archiveId}/media/libraries/{Uri.EscapeDataString(provider)}");
        return response.IsSuccessStatusCode;
    }

    public async Task<GooglePickerStartResponse?> StartGooglePhotosPickerAsync(Guid archiveId, string? returnUrl = "/settings#photos")
    {
        await ApplyAuthAsync();
        var url = $"/api/archives/{archiveId}/media/libraries/google/picker";
        if (!string.IsNullOrWhiteSpace(returnUrl))
            url += "?returnUrl=" + Uri.EscapeDataString(returnUrl);
        var response = await _http.PostAsync(url, null);
        return await ReadOrFailAsync<GooglePickerStartResponse>(response);
    }

    public async Task<GooglePickerImportResponse?> ImportGooglePhotosAsync(Guid archiveId, string? sessionId = null)
    {
        await ApplyAuthAsync();
        var url = $"/api/archives/{archiveId}/media/libraries/google/import";
        if (!string.IsNullOrWhiteSpace(sessionId))
            url += "?sessionId=" + Uri.EscapeDataString(sessionId);
        var response = await _http.PostAsync(url, null);
        return await ReadOrFailAsync<GooglePickerImportResponse>(response);
    }

    /// <summary>One request per photo: several large photos in a single request go over the API's size limit.</summary>
    public async Task<IReadOnlyList<MediaAssetDto>> UploadMediaAsync(Guid archiveId, IReadOnlyList<(string FileName, string ContentType, byte[] Bytes)> files, string? provider = null)
    {
        await ApplyAuthAsync();
        var uploaded = new List<MediaAssetDto>();
        foreach (var file in files)
            uploaded.AddRange(await UploadOneAsync(archiveId, file, provider));
        return uploaded;
    }

    private async Task<IReadOnlyList<MediaAssetDto>> UploadOneAsync(Guid archiveId, (string FileName, string ContentType, byte[] Bytes) file, string? provider)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(file.Bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
        form.Add(part, "files", file.FileName);
        var url = $"/api/archives/{archiveId}/media/upload";
        if (!string.IsNullOrWhiteSpace(provider))
            url += "?provider=" + Uri.EscapeDataString(provider);
        var response = await _http.PostAsync(url, form);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<MediaAssetDto>>() ?? []
            : [];
    }

    public async Task<IReadOnlyList<KnowledgeGapDto>> GetGapsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<KnowledgeGapDto>($"/api/archives/{archiveId}/gaps");
    }

    public async Task<CoverageQueueDto?> GetCoverageQueueAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<CoverageQueueDto>($"/api/archives/{archiveId}/gaps/queue");
    }

    public async Task<KnowledgeGapDto?> GetGapAsync(Guid archiveId, Guid gapId)
    {
        await ApplyAuthAsync();
        return await GetJsonAsync<KnowledgeGapDto>($"/api/archives/{archiveId}/gaps/{gapId}");
    }

    public async Task<IReadOnlyList<SearchHitDto>> SearchAsync(
        Guid archiveId,
        string query,
        string? scope = null,
        string? entityType = null,
        int? decade = null)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/search",
            new SearchRequest(query, Scope: scope, EntityType: entityType, Decade: decade));
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Search failed ({(int)response.StatusCode}).");
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<SearchHitDto>>() ?? [];
    }

    public async Task<AskArchiveResponseDto?> AskArchiveAsync(Guid archiveId, string question)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/search/ask",
            new AskArchiveRequest(question));
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ask archive failed ({(int)response.StatusCode}).");
        return await response.Content.ReadFromJsonAsync<AskArchiveResponseDto>();
    }

    public async Task<NarrativeDto?> GenerateNarrativeAsync(Guid archiveId, GenerateNarrativeRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/narratives/generate", request);
        return await ReadOrFailAsync<NarrativeDto>(response);
    }

    public async Task<IReadOnlyList<NarrativeDto>> GetNarrativesAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<NarrativeDto>($"/api/archives/{archiveId}/narratives");
    }

    public async Task<IReadOnlyList<MemoryClusterDto>> GetStoryDraftClustersAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<MemoryClusterDto>($"/api/archives/{archiveId}/story-drafts/clusters");
    }

    public async Task<bool> StoryDraftThisWeekAvailableAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var dto = await GetJsonAsync<ThisWeekAvailableDto>($"/api/archives/{archiveId}/story-drafts/this-week/available");
        return dto?.Available == true;
    }

    public async Task<(StoryDraftDto? Draft, string? Error)> DraftChapterAsync(Guid archiveId, DraftChapterRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/story-drafts/chapter", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<StoryDraftDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<(StoryDraftDto? Draft, string? Error)> DraftThisWeekStoryAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/story-drafts/this-week", null);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<StoryDraftDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<(NarrativeDto? Narrative, string? Error)> AcceptStoryDraftAsync(Guid archiveId, AcceptStoryDraftRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/story-drafts/accept", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<NarrativeDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<(KidRetellingDraftDto? Draft, string? Error)> DraftKidRetellingAsync(
        Guid archiveId,
        KidRetellingDraftRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/kid-retellings/draft", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<KidRetellingDraftDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<(NarrativeDto? Narrative, string? Error)> AcceptKidRetellingAsync(
        Guid archiveId,
        AcceptKidRetellingRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/kid-retellings/accept", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<NarrativeDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    private sealed record ThisWeekAvailableDto(bool Available);

    public async Task<IReadOnlyList<MediaAssetDto>> SyncMediaAsync(Guid archiveId, int? year = null)
    {
        await ApplyAuthAsync();
        var url = year is null
            ? $"/api/archives/{archiveId}/media/sync"
            : $"/api/archives/{archiveId}/media/sync?year={year}";
        var response = await _http.PostAsync(url, null);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<IReadOnlyList<MediaAssetDto>>() ?? []
            : [];
    }

    public async Task<MediaAssetDto?> ImportMediaAsync(Guid archiveId, ImportMediaRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/media/import", request);
        return await ReadOrFailAsync<MediaAssetDto>(response);
    }

    public async Task<IReadOnlyList<MediaAssetDto>> GetMediaAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<MediaAssetDto>($"/api/archives/{archiveId}/media");
    }

    public async Task<(PhotoInferenceDto? Inference, string? Error)> InferPhotoAsync(Guid archiveId, Guid mediaId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/media/{mediaId}/infer", null);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<PhotoInferenceDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<(MediaAssetDto? Media, string? Error)> AcceptPhotoInferenceAsync(Guid archiveId, AcceptPhotoInferenceRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/media/infer/accept", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<MediaAssetDto>(), null);
        return (null, await ReadErrorAsync(response));
    }

    public async Task<IReadOnlyList<BeliefDto>> GetBeliefsAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<BeliefDto>($"/api/archives/{archiveId}/beliefs");
    }

    public async Task<IReadOnlyList<BeliefDto>> GetBeliefHistoryAsync(Guid archiveId, Guid beliefId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<BeliefDto>($"/api/archives/{archiveId}/beliefs/{beliefId}/history");
    }

    public async Task<BeliefDto?> CreateBeliefAsync(Guid archiveId, CreateBeliefRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs", request);
        return await ReadOrFailAsync<BeliefDto>(response);
    }

    public async Task<BeliefDto?> EvolveBeliefAsync(Guid archiveId, Guid beliefId, EvolveBeliefRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs/{beliefId}/evolve", request);
        return await ReadOrFailAsync<BeliefDto>(response);
    }

    public async Task<IReadOnlyList<PlaceDto>> GetPlacesAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await GetListAsync<PlaceDto>($"/api/archives/{archiveId}/places");
    }

    public async Task<PlaceDto?> CreatePlaceAsync(Guid archiveId, CreatePlaceRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/places", request);
        return await ReadOrFailAsync<PlaceDto>(response);
    }

    public async Task<IReadOnlyList<ExtractedFactDto>> GetFactsAsync(Guid archiveId, string? status = null)
    {
        await ApplyAuthAsync();
        var url = string.IsNullOrWhiteSpace(status)
            ? $"/api/archives/{archiveId}/facts"
            : $"/api/archives/{archiveId}/facts?status={Uri.EscapeDataString(status)}";
        return await GetListAsync<ExtractedFactDto>(url);
    }

    public async Task<(ExtractedFactDto? Fact, string? Error)> ReviewFactAsync(Guid archiveId, Guid factId, ReviewFactRequest request)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/facts/{factId}/review", request);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<ExtractedFactDto>(), null);

        return (null, await ReadErrorAsync(response) ?? $"Review failed ({(int)response.StatusCode})");
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
                return err.GetString();
            if (doc.RootElement.TryGetProperty("title", out var title))
                return title.GetString();
        }
        catch
        {
            // Non-JSON error bodies (rate limiter, reverse proxy, etc.).
        }

        return body.Length > 280 ? body[..280] : body;
    }

    public async Task<KnowledgeGapDto?> ResolveGapAsync(Guid archiveId, Guid gapId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/gaps/{gapId}/resolve", null);
        return await ReadOrFailAsync<KnowledgeGapDto>(response);
    }

    public async Task<KnowledgeGapDto?> DeferGapAsync(Guid archiveId, Guid gapId, bool deferred = true)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync($"/api/archives/{archiveId}/gaps/{gapId}/defer", new DeferGapRequest(deferred));
        return await ReadOrFailAsync<KnowledgeGapDto>(response);
    }

    public async Task<KnowledgeGapDto?> ScheduleGapReminderAsync(Guid archiveId, Guid gapId, DateTimeOffset when)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/gaps/{gapId}/reminder",
            new ScheduleGapReminderRequest(when));
        return await ReadOrFailAsync<KnowledgeGapDto>(response);
    }

    public async Task<GapInterviewStartDto?> StartGapInterviewAsync(Guid archiveId, Guid gapId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/gaps/{gapId}/start", null);
        return await ReadOrFailAsync<GapInterviewStartDto>(response);
    }

    public async Task<IReadOnlyList<KnowledgeGapDto>> ProcessGapRemindersAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsync($"/api/archives/{archiveId}/gaps/reminders/process", null);
        if (!response.IsSuccessStatusCode) return [];
        return await response.Content.ReadFromJsonAsync<List<KnowledgeGapDto>>() ?? [];
    }

    public async Task<bool> TestMediaProviderAsync()
    {
        await ApplyAuthAsync();
        var response = await _http.GetAsync("/api/media/provider/status");
        if (!response.IsSuccessStatusCode) return false;
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement.TryGetProperty("connected", out var c) && c.GetBoolean();
    }

    public async Task<string?> ExportAsync(Guid archiveId)
    {
        await ApplyAuthAsync();
        return await _http.GetStringAsync($"/api/archives/{archiveId}/export");
    }

    static string MemoirQuery(IEnumerable<Guid>? memoryIds = null, IEnumerable<Guid>? personIds = null, int? decade = null, string? topic = null)
    {
        var parts = new List<string>();
        if (memoryIds is not null)
        {
            var csv = string.Join(",", memoryIds.Where(id => id != Guid.Empty).Distinct());
            if (!string.IsNullOrWhiteSpace(csv)) parts.Add("memoryIds=" + Uri.EscapeDataString(csv));
        }
        if (personIds is not null)
        {
            var csv = string.Join(",", personIds.Where(id => id != Guid.Empty).Distinct());
            if (!string.IsNullOrWhiteSpace(csv)) parts.Add("personIds=" + Uri.EscapeDataString(csv));
        }
        if (decade is int d) parts.Add("decade=" + d);
        if (!string.IsNullOrWhiteSpace(topic)) parts.Add("topic=" + Uri.EscapeDataString(topic.Trim()));
        return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
    }

    public async Task<MemoirDocumentDto?> GetMemoirAsync(Guid archiveId, IEnumerable<Guid>? memoryIds = null, IEnumerable<Guid>? personIds = null, int? decade = null, string? topic = null)
    {
        await ApplyAuthAsync();
        var q = MemoirQuery(memoryIds, personIds, decade, topic);
        var response = await _http.GetAsync($"/api/archives/{archiveId}/memoir{q}");
        if (!response.IsSuccessStatusCode)
        {
            await DropIfUnauthorizedAsync(response);
            return null;
        }
        return await response.Content.ReadFromJsonAsync<MemoirDocumentDto>();
    }

    public async Task<byte[]?> DownloadMemoirPdfAsync(Guid archiveId, IEnumerable<Guid>? memoryIds = null, IEnumerable<Guid>? personIds = null, int? decade = null, string? topic = null)
    {
        await ApplyAuthAsync();
        var q = MemoirQuery(memoryIds, personIds, decade, topic);
        var response = await _http.GetAsync($"/api/archives/{archiveId}/memoir.pdf{q}");
        if (!response.IsSuccessStatusCode)
        {
            await DropIfUnauthorizedAsync(response);
            return null;
        }
        return await response.Content.ReadAsByteArrayAsync();
    }

    public async Task<string?> GetMemoirPrintHtmlAsync(Guid archiveId, IEnumerable<Guid>? memoryIds = null, IEnumerable<Guid>? personIds = null, int? decade = null, string? topic = null)
    {
        await ApplyAuthAsync();
        var q = MemoirQuery(memoryIds, personIds, decade, topic);
        var response = await _http.GetAsync($"/api/archives/{archiveId}/memoir/print{q}");
        if (!response.IsSuccessStatusCode)
        {
            await DropIfUnauthorizedAsync(response);
            return null;
        }
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// STT only. Pass <paramref name="conversationId"/> only for import-style
    /// uploads — the interview loop adds the user turn itself, so it must pass null
    /// or every spoken reply is stored twice (once as "[speech transcript]").
    /// </summary>
    public async Task<string?> TranscribeAsync(Guid archiveId, Guid? conversationId, byte[] audio, string fileName)
    {
        await ApplyAuthAsync();
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(audio), "file", fileName);
        var url = conversationId is Guid cid
            ? $"/api/archives/{archiveId}/speech/transcribe?conversationId={cid}"
            : $"/api/archives/{archiveId}/speech/transcribe";
        var response = await _http.PostAsync(url, content);
        if (!response.IsSuccessStatusCode)
        {
            await DropIfUnauthorizedAsync(response);
            return null;
        }
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement.TryGetProperty("transcript", out var t) ? t.GetString() : null;
    }

    public async Task<byte[]?> SynthesizeAsync(Guid archiveId, string text, string? voice = null)
    {
        await ApplyAuthAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var response = await _http.PostAsJsonAsync(
                $"/api/archives/{archiveId}/speech/synthesize",
                new SynthesizeSpeechRequest(text, voice),
                timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
                return [];
            if (!response.IsSuccessStatusCode)
            {
                await DropIfUnauthorizedAsync(response);
                return null;
            }
            return await response.Content.ReadAsByteArrayAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Browser speechSynthesis is the fallback; a hung Piper must not block the turn.
            return null;
        }
    }

    public async Task<LiveKitConnectionDto?> CreateLiveKitTokenAsync(Guid archiveId, Guid conversationId, string pass = "Seed")
    {
        await ApplyAuthAsync();
        var response = await _http.PostAsJsonAsync(
            $"/api/archives/{archiveId}/interview/livekit-token",
            new LiveKitTokenRequest(conversationId, pass));
        return await ReadOrFailAsync<LiveKitConnectionDto>(response);
    }
}
