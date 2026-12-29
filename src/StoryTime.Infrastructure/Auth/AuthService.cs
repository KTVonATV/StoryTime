using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

public class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "StoryTime";
    public string Audience { get; set; } = "StoryTime";
    public string SigningKey { get; set; } = "CHANGE_ME_TO_A_LONG_RANDOM_SECRET_KEY_32+";
    public int ExpiryHours { get; set; } = 12;
    public int RememberMeExpiryDays { get; set; } = 30;
}

public class AuthService
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        AuthRoles.Admin
    };

    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly RoleManager<IdentityRole> _roles;
    private readonly JwtOptions _jwt;
    private readonly AuthFeatureOptions _authFeatures;
    private readonly IHostEnvironment _env;
    private readonly IArchiveRepository _archives;
    private readonly IPersonRepository _people;
    private readonly IUserSettingsRepository _userSettings;
    private readonly ISystemSettingRepository _systemSettings;
    private readonly IFamilyMembershipRepository _memberships;
    private readonly IEmailSender _email;
    private readonly IEmailSettingsProvider _emailSettings;
    private readonly IDistributedCache _cache;
    private readonly SiteOptions _site;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn,
        RoleManager<IdentityRole> roles,
        IOptions<JwtOptions> jwt,
        IOptions<AuthFeatureOptions> authFeatures,
        IHostEnvironment env,
        IArchiveRepository archives,
        IPersonRepository people,
        IUserSettingsRepository userSettings,
        ISystemSettingRepository systemSettings,
        IFamilyMembershipRepository memberships,
        IEmailSender email,
        IEmailSettingsProvider emailSettings,
        IDistributedCache cache,
        IOptions<SiteOptions> site,
        ILogger<AuthService> logger)
    {
        _users = users;
        _signIn = signIn;
        _roles = roles;
        _jwt = jwt.Value;
        _authFeatures = authFeatures.Value;
        _env = env;
        _archives = archives;
        _people = people;
        _userSettings = userSettings;
        _systemSettings = systemSettings;
        _memberships = memberships;
        _email = email;
        _emailSettings = emailSettings;
        _cache = cache;
        _site = site.Value;
        _logger = logger;
    }

    public async Task<(AuthResponse? Response, string? Error)> RegisterAsync(AuthRegisterRequest request, CancellationToken ct = default)
    {
        if (!await IsRegistrationOpenAsync(ct))
            return (null, "Registration is currently closed.");

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return (null, "Email and password are required.");

        if (request.Password.Length < 10)
            return (null, "Password must be at least 10 characters.");

        var username = request.Username.Trim().ToLowerInvariant();
        if (await _users.FindByNameAsync(username) is not null)
            return (null, "Username is already taken.");

        var firstName = request.FirstName.Trim();
        var lastName = request.LastName.Trim();
        var displayName = $"{firstName} {lastName}".Trim();

        var user = new ApplicationUser
        {
            UserName = username,
            Email = request.Email.Trim().ToLowerInvariant(),
            PhoneNumber = request.Phone.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? request.Email.Trim() : displayName,
            EmailConfirmed = false
        };

        var result = await _users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return (null, string.Join("; ", result.Errors.Select(e => e.Description)));

        await EnsurePersonalArchiveAndSettingsAsync(user, firstName, lastName, ct);

        var confirmationToken = await SendConfirmationEmailAsync(user, ct);

        var includeToken = IncludeDevTokens();
        return (new AuthResponse(
            Token: string.Empty,
            Email: user.Email!,
            DisplayName: user.DisplayName,
            DefaultArchiveId: user.DefaultArchiveId,
            Roles: [],
            TwoFactorEnabled: false,
            RequiresEmailConfirmation: true,
            EmailConfirmationToken: includeToken ? confirmationToken : null), null);
    }

    public async Task<(AuthResponse? Response, string? Error)> ConfirmEmailAsync(
        ConfirmEmailRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Token))
            return (null, "Email and token are required.");

        var user = await _users.FindByEmailAsync(request.Email.Trim().ToLowerInvariant());
        if (user is null)
            return (null, "Invalid confirmation link.");

        var result = await _users.ConfirmEmailAsync(user, request.Token);
        if (!result.Succeeded)
            return (null, string.Join("; ", result.Errors.Select(e => e.Description)));

        await EnsurePersonalArchiveAndSettingsAsync(user, ct: ct);
        return (await BuildPostAuthResponseAsync(user, ct), null);
    }

    public async Task<ResendConfirmationResponse> ResendConfirmationAsync(
        ResendConfirmationRequest request,
        CancellationToken ct = default)
    {
        const string message = "If an account exists for that email and still needs confirmation, we sent a new link.";

        var email = request.Email.Trim().ToLowerInvariant();
        var cacheKey = ResendCooldownKey(email);
        var throttled = await _cache.GetStringAsync(cacheKey, ct);
        if (!string.IsNullOrEmpty(throttled))
            return new ResendConfirmationResponse(message);

        // Same cooldown for unknown, confirmed, and unconfirmed so the response never enumerates.
        await _cache.SetStringAsync(
            cacheKey,
            "1",
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) },
            ct);

        var user = await _users.FindByEmailAsync(email);
        if (user is null || user.EmailConfirmed)
            return new ResendConfirmationResponse(message);

        var token = await SendConfirmationEmailAsync(user, ct);
        return new ResendConfirmationResponse(message, IncludeDevTokens() ? token : null);
    }

    private static string ResendCooldownKey(string email) => $"auth:resend-confirmation:{email}";

    public async Task<ForgotPasswordResponse> RequestPasswordResetAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        const string message = "If an account exists for that email, we sent password reset instructions.";

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await _users.FindByEmailAsync(email);
        // Still send for unconfirmed accounts — they often never got the original confirmation mail.
        if (user is null)
            return new ForgotPasswordResponse(message);

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var emailOptions = await _emailSettings.GetEffectiveAsync(ct);
        var siteName = emailOptions.ResolveFromName(_site.Name, _site.Domain);
        var resetUrl = EmailComposer.PasswordResetUrl(
            emailOptions.ResolvePublicWebUrl(_site.Domain),
            user.Email!,
            token);
        var sent = await _email.SendAsync(
            EmailComposer.PasswordReset(user.Email!, siteName, resetUrl),
            ct);
        if (!sent)
        {
            _logger.LogWarning(
                "Password reset email was not delivered to {Email}. Set Email:SmtpHost (SMTP) or read the logged body in Development.",
                user.Email);
        }

        var includeToken = IncludeDevTokens();
        return new ForgotPasswordResponse(message, includeToken ? token : null);
    }

    public async Task<(bool Ok, string? Error)> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Token) || string.IsNullOrWhiteSpace(request.NewPassword))
            return (false, "Email, token, and new password are required.");

        if (request.NewPassword.Length < 10)
            return (false, "Password must be at least 10 characters.");

        var user = await _users.FindByEmailAsync(request.Email.Trim().ToLowerInvariant());
        if (user is null)
            return (false, "Invalid or expired reset link.");

        var result = await _users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            // Password rules are only checked once the link itself is valid.
            var badLink = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken));
            return (false, badLink
                ? "Invalid or expired reset link."
                : string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await _users.UpdateAsync(user);
        }

        if (await _users.IsLockedOutAsync(user))
            await _users.SetLockoutEndDateAsync(user, null);

        return (true, null);
    }

    public async Task<(AuthResponse? Response, string? Error)> LoginAsync(AuthLoginRequest request, CancellationToken ct = default)
    {
        var user = await _users.FindByEmailAsync(request.Email.Trim().ToLowerInvariant());
        if (user is null)
            return (null, "Invalid credentials.");

        var result = await _signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
            return (null, result.IsLockedOut ? "Account locked. Try again later." : "Invalid credentials.");

        if (!user.EmailConfirmed)
            return (null, "Confirm your email.");

        if (AccountDeletionService.IsDue(user))
            return (null, "Invalid credentials.");

        await EnsurePersonalArchiveAndSettingsAsync(user, ct: ct);
        return (await BuildPostAuthResponseAsync(user, ct, request.RememberMe), null);
    }

    public async Task<(AuthResponse? Response, string? Error)> VerifyTwoFactorAsync(
        string userId,
        string code,
        bool rememberMe = false,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (null, "Invalid credentials.");

        var valid = await _users.VerifyTwoFactorTokenAsync(
            user, _users.Options.Tokens.AuthenticatorTokenProvider, code.Trim());
        if (!valid)
            return (null, "Invalid authenticator code.");

        var roles = (await _users.GetRolesAsync(user)).ToList();
        var token = CreateToken(user, roles, mfaCompleted: true, limited: false, rememberMe);
        return (new AuthResponse(token, user.Email!, user.DisplayName, user.DefaultArchiveId,
            Roles: roles, TwoFactorEnabled: true,
            DeletionScheduledFor: AccountDeletionService.ScheduledFor(user)), null);
    }

    public async Task<(AuthResponse? Response, string? Error)> RedeemRecoveryCodeAsync(
        string userId,
        string recoveryCode,
        bool rememberMe = false,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (null, "Invalid credentials.");

        var result = await _users.RedeemTwoFactorRecoveryCodeAsync(user, recoveryCode.Trim());
        if (!result.Succeeded)
            return (null, "Invalid recovery code.");

        var roles = (await _users.GetRolesAsync(user)).ToList();
        var token = CreateToken(user, roles, mfaCompleted: true, limited: false, rememberMe);
        return (new AuthResponse(token, user.Email!, user.DisplayName, user.DefaultArchiveId,
            Roles: roles, TwoFactorEnabled: true,
            DeletionScheduledFor: AccountDeletionService.ScheduledFor(user)), null);
    }

    public async Task<(TwoFactorSetupResponse? Response, string? Error)> BeginTwoFactorSetupAsync(
        string userId,
        string? currentPassword = null,
        string? currentCode = null,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (null, "User not found.");

        if (await _users.GetTwoFactorEnabledAsync(user))
        {
            var passwordOk = !string.IsNullOrWhiteSpace(currentPassword)
                && await _users.CheckPasswordAsync(user, currentPassword);
            var codeOk = !string.IsNullOrWhiteSpace(currentCode)
                && await _users.VerifyTwoFactorTokenAsync(
                    user, _users.Options.Tokens.AuthenticatorTokenProvider, currentCode.Trim());
            if (!passwordOk && !codeOk)
                return (null, "Current password or authenticator code required to reset two-factor authentication.");
        }

        await _users.ResetAuthenticatorKeyAsync(user);
        var key = await _users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrWhiteSpace(key))
            return (null, "Unable to generate authenticator key.");

        var email = user.Email ?? user.UserName ?? userId;
        var uri = GenerateQrCodeUri(email, key);
        var codes = await _users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? [];
        return (new TwoFactorSetupResponse(key, uri, codes.ToList()), null);
    }

    public async Task<(AuthResponse? Response, string? Error)> ConfirmTwoFactorSetupAsync(string userId, TwoFactorConfirmRequest request, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (null, "User not found.");

        var valid = await _users.VerifyTwoFactorTokenAsync(
            user, _users.Options.Tokens.AuthenticatorTokenProvider, request.Code.Trim());
        if (!valid)
            return (null, "Invalid authenticator code.");

        await _users.SetTwoFactorEnabledAsync(user, true);
        var roles = (await _users.GetRolesAsync(user)).ToList();
        var token = CreateToken(user, roles, mfaCompleted: true, limited: false);
        return (new AuthResponse(token, user.Email!, user.DisplayName, user.DefaultArchiveId,
            Roles: roles, TwoFactorEnabled: true,
            DeletionScheduledFor: AccountDeletionService.ScheduledFor(user)), null);
    }

    public async Task<(AuthResponse? Response, string? Error)> ExternalLoginOrCreateAsync(
        string provider,
        string providerKey,
        string email,
        string displayName,
        CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await _users.FindByLoginAsync(provider, providerKey);
        if (user is null)
        {
            user = await _users.FindByEmailAsync(normalizedEmail);
            if (user is null)
            {
                if (!await IsRegistrationOpenAsync(ct))
                    return (null, "Registration is currently closed.");

                user = new ApplicationUser
                {
                    UserName = normalizedEmail,
                    Email = normalizedEmail,
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedEmail : displayName.Trim(),
                    EmailConfirmed = true
                };
                var created = await _users.CreateAsync(user);
                if (!created.Succeeded)
                    return (null, string.Join("; ", created.Errors.Select(e => e.Description)));
            }
            else if (!user.EmailConfirmed)
            {
                return (null, "An account with this email exists but is not verified / cannot auto-link.");
            }

            var addLogin = await _users.AddLoginAsync(user, new UserLoginInfo(provider, providerKey, provider));
            if (!addLogin.Succeeded && !addLogin.Errors.Any(e => e.Code == "LoginAlreadyAssociated"))
                return (null, string.Join("; ", addLogin.Errors.Select(e => e.Description)));
        }

        if (AccountDeletionService.IsDue(user))
            return (null, "This account is being deleted.");

        await EnsurePersonalArchiveAndSettingsAsync(user, ct: ct);
        return (await BuildPostAuthResponseAsync(user, ct), null);
    }

    public async Task<(bool Ok, string? Error)> LinkLoginAsync(string userId, string provider, string providerKey, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (false, "User not found.");
        var result = await _users.AddLoginAsync(user, new UserLoginInfo(provider, providerKey, provider));
        return result.Succeeded ? (true, null) : (false, string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    public async Task<(bool Ok, string? Error)> UnlinkLoginAsync(string userId, string provider, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (false, "User not found.");
        var logins = await _users.GetLoginsAsync(user);
        var login = logins.FirstOrDefault(l => l.LoginProvider == provider);
        if (login is null) return (false, "Login not linked.");
        var result = await _users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
        return result.Succeeded ? (true, null) : (false, string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    public async Task SetDefaultArchiveAsync(string userId, Guid archiveId, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return;
        user.DefaultArchiveId = archiveId;
        await _users.UpdateAsync(user);
    }

    public async Task<IReadOnlyList<AdminUserDto>> ListUsersAsync(CancellationToken ct = default)
    {
        var users = await _users.Users.OrderBy(u => u.Email).ToListAsync(ct);
        var result = new List<AdminUserDto>();
        foreach (var user in users)
            result.Add(await ToAdminDtoAsync(user));
        return result;
    }

    public async Task<(AdminUserDto? User, string? Error)> ConfirmEmailByAdminAsync(
        string userId,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null)
            return (null, "User not found.");

        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            var updated = await _users.UpdateAsync(user);
            if (!updated.Succeeded)
                return (null, string.Join("; ", updated.Errors.Select(e => e.Description)));
        }

        return (await ToAdminDtoAsync(user), null);
    }

    public async Task<(AdminUserDto? User, string? Error)> SetAiSubscriptionAsync(
        string userId,
        bool subscribed,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null)
            return (null, "User not found.");

        user.AiSubscribed = subscribed;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return (null, string.Join("; ", updated.Errors.Select(e => e.Description)));

        return (await ToAdminDtoAsync(user), null);
    }

    public async Task<(bool Ok, string? Error)> ResendConfirmationByAdminAsync(
        string userId,
        CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null)
            return (false, "User not found.");
        if (user.EmailConfirmed)
            return (false, "Email is already confirmed.");
        if (string.IsNullOrWhiteSpace(user.Email))
            return (false, "User has no email address.");

        await SendConfirmationEmailAsync(user, ct);
        return (true, null);
    }

    public async Task<(AdminUserDto? User, string? Error)> UpdateRolesAsync(string userId, UpdateUserRolesRequest request, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user is null) return (null, "User not found.");

        var desired = request.Roles
            .Select(r => r.Trim())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var unknown = desired.Where(r => !AllowedRoles.Contains(r)).ToList();
        if (unknown.Count > 0)
            return (null, $"Unknown role(s): {string.Join(", ", unknown)}. Allowed: {string.Join(", ", AllowedRoles)}.");

        foreach (var role in desired)
        {
            if (!await _roles.RoleExistsAsync(role))
                await _roles.CreateAsync(new IdentityRole(role));
        }

        var current = await _users.GetRolesAsync(user);
        var toRemove = current.Where(r => !desired.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
        var toAdd = desired.Where(r => !current.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();

        if (toRemove.Count > 0)
            await _users.RemoveFromRolesAsync(user, toRemove);
        if (toAdd.Count > 0)
            await _users.AddToRolesAsync(user, toAdd);

        // Never leave the system with zero admins. One whose account is being deleted does not count.
        if (toRemove.Contains(AuthRoles.Admin, StringComparer.OrdinalIgnoreCase))
        {
            var admins = await _users.GetUsersInRoleAsync(AuthRoles.Admin);
            if (admins.All(a => a.DeletionRequestedAt is not null))
            {
                await _users.AddToRoleAsync(user, AuthRoles.Admin);
                return (null, "Cannot demote the last Admin.");
            }
        }

        return (await ToAdminDtoAsync(user), null);
    }

    public async Task<UserSettingsDto> GetUserSettingsAsync(string userId, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId) ?? throw new InvalidOperationException("User not found.");
        var settings = await _userSettings.GetByUserIdAsync(userId, ct) ?? UserSettings.CreateDefault(userId);
        if (await _userSettings.GetByUserIdAsync(userId, ct) is null)
        {
            await _userSettings.AddAsync(settings, ct);
            await _userSettings.SaveChangesAsync(ct);
        }

        var logins = await _users.GetLoginsAsync(user);
        return new UserSettingsDto(
            settings.DefaultInterviewPass,
            settings.TtsVoice,
            settings.CognitiveSupportDefault,
            settings.EmailNotificationsEnabled,
            settings.AiShareSuggestionsEnabled,
            await _users.GetTwoFactorEnabledAsync(user),
            logins.Any(l => l.LoginProvider == "Google"),
            user.DisplayName,
            user.Email ?? "",
            settings.ElderModeEnabled,
            settings.CaptionsEnabled,
            settings.ReadAloudEnabled);
    }

    public async Task<UserSettingsDto> UpdateUserSettingsAsync(string userId, UpdateUserSettingsRequest request, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId) ?? throw new InvalidOperationException("User not found.");
        if (!string.IsNullOrWhiteSpace(request.DisplayName))
        {
            user.DisplayName = request.DisplayName.Trim();
            await _users.UpdateAsync(user);
        }

        var settings = await _userSettings.GetByUserIdAsync(userId, ct);
        if (settings is null)
        {
            settings = UserSettings.CreateDefault(userId);
            await _userSettings.AddAsync(settings, ct);
        }

        settings.Update(
            request.DefaultInterviewPass ?? settings.DefaultInterviewPass,
            request.TtsVoice ?? settings.TtsVoice,
            request.CognitiveSupportDefault ?? settings.CognitiveSupportDefault,
            request.EmailNotificationsEnabled ?? settings.EmailNotificationsEnabled,
            request.AiShareSuggestionsEnabled ?? settings.AiShareSuggestionsEnabled,
            request.ElderModeEnabled ?? settings.ElderModeEnabled,
            request.CaptionsEnabled ?? settings.CaptionsEnabled,
            request.ReadAloudEnabled ?? settings.ReadAloudEnabled);
        await _userSettings.SaveChangesAsync(ct);
        return await GetUserSettingsAsync(userId, ct);
    }

    public async Task EnsurePersonalArchiveAndSettingsAsync(
        ApplicationUser user,
        string? givenName = null,
        string? familyName = null,
        CancellationToken ct = default)
    {
        var personal = await _archives.GetPersonalForOwnerAsync(user.Id, ct);
        if (personal is null)
        {
            personal = Archive.Create($"{user.DisplayName}'s Life", user.Id, user.DisplayName, kind: ArchiveKind.Personal);
            await _archives.AddAsync(personal, ct);
            await _people.AddAsync(
                Person.Create(personal.Id, user.DisplayName, isSubject: true, givenName, familyName),
                ct);
            await _archives.SaveChangesAsync(ct);
        }

        if (user.DefaultArchiveId is null || user.DefaultArchiveId != personal.Id)
        {
            user.DefaultArchiveId = personal.Id;
            await _users.UpdateAsync(user);
        }

        if (await _userSettings.GetByUserIdAsync(user.Id, ct) is null)
        {
            await _userSettings.AddAsync(UserSettings.CreateDefault(user.Id), ct);
            await _userSettings.SaveChangesAsync(ct);
        }
    }

    private bool IncludeDevTokens() =>
        _env.IsDevelopment() || _env.IsEnvironment("Testing");

    private async Task<AdminUserDto> ToAdminDtoAsync(ApplicationUser user)
    {
        var roles = await _users.GetRolesAsync(user);
        return new AdminUserDto(
            user.Id,
            user.Email ?? "",
            user.DisplayName,
            roles.ToList(),
            user.DefaultArchiveId,
            user.EmailConfirmed,
            user.AiSubscribed,
            user.AiTrialStartedAt + AiAccessService.TrialLength);
    }

    private async Task<string> SendConfirmationEmailAsync(ApplicationUser user, CancellationToken ct)
    {
        var token = await _users.GenerateEmailConfirmationTokenAsync(user);
        var emailOptions = await _emailSettings.GetEffectiveAsync(ct);
        var siteName = emailOptions.ResolveFromName(_site.Name, _site.Domain);
        var confirmUrl = EmailComposer.ConfirmationUrl(
            emailOptions.ResolvePublicWebUrl(_site.Domain),
            user.Email!,
            token);
        var sent = await _email.SendAsync(
            EmailComposer.Confirmation(user.Email!, siteName, confirmUrl),
            ct);
        if (!sent)
        {
            _logger.LogWarning(
                "Confirmation email was not delivered to {Email}. Set Email:SmtpHost (SMTP) or read the logged body in Development.",
                user.Email);
        }

        return token;
    }

    private async Task<AuthResponse> BuildPostAuthResponseAsync(
        ApplicationUser user,
        CancellationToken ct,
        bool rememberMe = false)
    {
        var roles = (await _users.GetRolesAsync(user)).ToList();
        var twoFactorEnabled = await _users.GetTwoFactorEnabledAsync(user);
        var require2fa = await IsRequire2faAsync(ct);

        if (twoFactorEnabled)
        {
            var partial = CreateToken(user, roles, mfaCompleted: false, limited: true);
            return new AuthResponse(partial, user.Email!, user.DisplayName, user.DefaultArchiveId,
                RequiresTwoFactor: true, Roles: roles, TwoFactorEnabled: true);
        }

        if (require2fa)
        {
            var partial = CreateToken(user, roles, mfaCompleted: false, limited: true);
            return new AuthResponse(partial, user.Email!, user.DisplayName, user.DefaultArchiveId,
                RequiresTwoFactorSetup: true, Roles: roles, TwoFactorEnabled: false);
        }

        var token = CreateToken(user, roles, mfaCompleted: true, limited: false, rememberMe);
        return new AuthResponse(token, user.Email!, user.DisplayName, user.DefaultArchiveId,
            Roles: roles, TwoFactorEnabled: false,
            DeletionScheduledFor: AccountDeletionService.ScheduledFor(user));
    }

    private async Task<bool> IsRegistrationOpenAsync(CancellationToken ct)
    {
        var setting = await _systemSettings.GetByKeyAsync(SystemSettingKeys.RegistrationOpen, ct);
        if (setting is null) return true;
        return !string.Equals(setting.ValueJson, "false", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> IsRequire2faAsync(CancellationToken ct = default)
    {
        var setting = await _systemSettings.GetByKeyAsync(SystemSettingKeys.AuthRequire2fa, ct);
        if (setting is not null)
            return string.Equals(setting.ValueJson, "true", StringComparison.OrdinalIgnoreCase);
        return _authFeatures.Require2fa;
    }

    private string CreateToken(
        ApplicationUser user,
        IList<string> roles,
        bool mfaCompleted,
        bool limited,
        bool rememberMe = false)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new("display_name", user.DisplayName),
            new(ClaimTypes.NameIdentifier, user.Id)
        };

        if (user.DefaultArchiveId is Guid archiveId)
            claims.Add(new Claim("archive_id", archiveId.ToString()));

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
            claims.Add(new Claim("role", role));
        }

        if (mfaCompleted)
            claims.Add(new Claim("amr", "mfa"));
        if (limited)
            claims.Add(new Claim("auth_limited", "true"));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        DateTime expires;
        if (limited)
            expires = DateTime.UtcNow.AddHours(Math.Min(1, _jwt.ExpiryHours));
        else if (rememberMe)
            expires = DateTime.UtcNow.AddDays(Math.Max(1, _jwt.RememberMeExpiryDays));
        else
            expires = DateTime.UtcNow.AddHours(_jwt.ExpiryHours);
        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: expires,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string GenerateQrCodeUri(string email, string key)
    {
        const string issuer = "StoryTime";
        return string.Format(
            "otpauth://totp/{0}:{1}?secret={2}&issuer={0}&digits=6",
            UrlEncoder.Default.Encode(issuer),
            UrlEncoder.Default.Encode(email),
            key);
    }
}
