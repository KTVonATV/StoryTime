using System.Text.Json;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.JSInterop;
using StoryTime.Application.DTOs;

namespace StoryTime.Web.Services;

/// <summary>
/// Auth session for Blazor Server. Prefers <see cref="ProtectedSessionStorage"/>;
/// falls back to plaintext sessionStorage so Playwright/UI tests can inject tokens.
/// Remember-me also writes <see cref="ProtectedLocalStorage"/> (and a localStorage
/// mirror) so the session survives closing the browser.
/// </summary>
public class AuthState
{
    private const string StorageKey = "storytime.auth";
    private readonly ProtectedSessionStorage _session;
    private readonly ProtectedLocalStorage _local;
    private readonly IJSRuntime _js;
    private bool _hydrated;

    public AuthState(ProtectedSessionStorage session, ProtectedLocalStorage local, IJSRuntime js)
    {
        _session = session;
        _local = local;
        _js = js;
    }

    public string? Token { get; private set; }
    public string? Email { get; private set; }
    public string? DisplayName { get; private set; }
    public Guid? ArchiveId { get; private set; }
    public string? ArchiveName { get; private set; }
    public string? ArchiveKind { get; private set; }
    public IReadOnlyList<string> Roles { get; private set; } = [];
    public bool RequiresTwoFactorSetup { get; private set; }
    public bool RememberMe { get; private set; }
    /// <summary>Set while the account waits to be deleted. Only /account-deletion works until it is restored.</summary>
    public DateTimeOffset? DeletionScheduledFor { get; private set; }
    public bool IsHydrated => _hydrated;
    public bool IsAuthenticated =>
        !string.IsNullOrWhiteSpace(Token) && !JwtExpiry.IsExpired(Token);
    public bool IsAdmin => Roles.Contains("Admin", StringComparer.OrdinalIgnoreCase);
    public bool IsPersonalArchive =>
        string.IsNullOrWhiteSpace(ArchiveKind)
        || string.Equals(ArchiveKind, "Personal", StringComparison.OrdinalIgnoreCase);

    public string? HighestFamilyRole { get; private set; }
    public bool PreferSharedFirst { get; private set; }
    public bool CanShareToFamily { get; private set; }
    public int PersonalMemoryCount { get; private set; }
    public bool SoftViewerNav =>
        string.Equals(HighestFamilyRole, "Viewer", StringComparison.OrdinalIgnoreCase)
        && PreferSharedFirst;
    public bool SoftViewerShowMemories => SoftViewerNav && PersonalMemoryCount > 0;

    public event Action? Changed;

    public async Task EnsureHydratedAsync()
    {
        if (_hydrated) return;
        try
        {
            var result = await _session.GetAsync<PersistedAuth>(StorageKey);
            if (await TryApplyAsync(result.Success ? result.Value : null, fromLocal: false))
                return;
        }
        catch
        {
            // Protected store unavailable during prerender.
        }

        try
        {
            if (await TryApplyAsync(await ReadJsStoreAsync("sessionStorage"), fromLocal: false))
                return;
        }
        catch
        {
            // JS unavailable — retry later.
            return;
        }

        try
        {
            var result = await _local.GetAsync<PersistedAuth>(StorageKey);
            if (await TryApplyAsync(result.Success ? result.Value : null, fromLocal: true))
                return;
        }
        catch
        {
            // Protected local store unavailable during prerender.
        }

        try
        {
            if (await TryApplyAsync(await ReadJsStoreAsync("localStorage"), fromLocal: true))
                return;
        }
        catch
        {
            return;
        }

        _hydrated = true;
        await WriteShellHintAsync(false);
    }

    public async Task SetAsync(AuthResponse response, bool? persistAcrossSessions = null)
    {
        Token = response.Token;
        Email = response.Email;
        DisplayName = response.DisplayName;
        ArchiveId = response.DefaultArchiveId;
        ArchiveName = null;
        ArchiveKind = "Personal";
        Roles = response.Roles?.ToList() ?? [];
        RequiresTwoFactorSetup = response.RequiresTwoFactorSetup;
        DeletionScheduledFor = response.DeletionScheduledFor;
        if (persistAcrossSessions.HasValue)
            RememberMe = persistAcrossSessions.Value;
        _hydrated = true;
        await PersistAsync();
        Changed?.Invoke();
    }

    public void Set(AuthResponse response) =>
        _ = SetAsync(response);

    public async Task SetArchiveAsync(Guid archiveId, string? archiveName = null, string? archiveKind = null)
    {
        ArchiveId = archiveId;
        if (!string.IsNullOrWhiteSpace(archiveName))
            ArchiveName = archiveName.Trim();
        if (!string.IsNullOrWhiteSpace(archiveKind))
            ArchiveKind = archiveKind.Trim();
        await PersistAsync();
        Changed?.Invoke();
    }

    public void SetArchive(Guid archiveId, string? archiveName = null, string? archiveKind = null) =>
        _ = SetArchiveAsync(archiveId, archiveName, archiveKind);

    public async Task SetDeletionScheduledAsync(DateTimeOffset? scheduledFor)
    {
        if (DeletionScheduledFor == scheduledFor) return;
        DeletionScheduledFor = scheduledFor;
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task ClearAsync()
    {
        DeletionScheduledFor = null;
        Token = null;
        Email = null;
        DisplayName = null;
        ArchiveId = null;
        ArchiveName = null;
        ArchiveKind = null;
        Roles = [];
        RequiresTwoFactorSetup = false;
        RememberMe = false;
        HighestFamilyRole = null;
        PreferSharedFirst = false;
        CanShareToFamily = false;
        PersonalMemoryCount = 0;
        _hydrated = true;
        try { await _session.DeleteAsync(StorageKey); } catch { /* ignore */ }
        try { await _local.DeleteAsync(StorageKey); } catch { /* ignore */ }
        try { await _js.InvokeVoidAsync("sessionStorage.removeItem", StorageKey); } catch { /* ignore */ }
        try { await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey); } catch { /* ignore */ }
        await WriteShellHintAsync(false);
        Changed?.Invoke();
    }

    public void Clear() => _ = ClearAsync();

    public void ApplyHomeContext(HomeFeedDto feed)
    {
        HighestFamilyRole = feed.HighestFamilyRole;
        PreferSharedFirst = feed.PreferSharedFirst;
        CanShareToFamily = feed.CanShareToFamily;
        PersonalMemoryCount = feed.PersonalMemoryCount;
        Changed?.Invoke();
    }

    private async Task<bool> TryApplyAsync(PersistedAuth? saved, bool fromLocal)
    {
        if (saved is null || string.IsNullOrWhiteSpace(saved.Token))
            return false;

        Apply(saved);
        if (fromLocal)
            RememberMe = true;
        if (JwtExpiry.IsExpired(Token))
        {
            await ClearAsync();
            _hydrated = true;
            return true;
        }

        _hydrated = true;
        if (fromLocal)
            await PersistAsync();
        Changed?.Invoke();
        return true;
    }

    private void Apply(PersistedAuth saved)
    {
        Token = saved.Token;
        Email = saved.Email;
        DisplayName = saved.DisplayName;
        ArchiveId = Guid.TryParse(saved.ArchiveId, out var archiveId) ? archiveId : null;
        ArchiveName = saved.ArchiveName;
        ArchiveKind = saved.ArchiveKind;
        Roles = saved.Roles ?? [];
        RequiresTwoFactorSetup = saved.RequiresTwoFactorSetup;
        DeletionScheduledFor = saved.DeletionScheduledFor;
        RememberMe = saved.RememberMe;
    }

    private async Task PersistAsync()
    {
        var payload = new PersistedAuth
        {
            Token = Token,
            Email = Email,
            DisplayName = DisplayName,
            ArchiveId = ArchiveId?.ToString("D"),
            ArchiveName = ArchiveName,
            ArchiveKind = ArchiveKind,
            Roles = Roles.ToList(),
            RequiresTwoFactorSetup = RequiresTwoFactorSetup,
            DeletionScheduledFor = DeletionScheduledFor,
            RememberMe = RememberMe
        };
        try { await _session.SetAsync(StorageKey, payload); } catch { /* ignore */ }
        try
        {
            // Keep plaintext mirror for Playwright inject/read compatibility.
            var json = JsonSerializer.Serialize(payload);
            await _js.InvokeVoidAsync("sessionStorage.setItem", StorageKey, json);
        }
        catch { /* ignore */ }

        if (RememberMe && !string.IsNullOrWhiteSpace(payload.Token))
        {
            try { await _local.SetAsync(StorageKey, payload); } catch { /* ignore */ }
            try
            {
                var json = JsonSerializer.Serialize(payload);
                await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, json);
            }
            catch { /* ignore */ }
        }
        else
        {
            try { await _local.DeleteAsync(StorageKey); } catch { /* ignore */ }
            try { await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey); } catch { /* ignore */ }
        }

        await WriteShellHintAsync(!string.IsNullOrWhiteSpace(payload.Token));
    }

    private async Task<PersistedAuth?> ReadJsStoreAsync(string store)
    {
        var json = await _js.InvokeAsync<string?>($"{store}.getItem", StorageKey);
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize<PersistedAuth>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    private async Task WriteShellHintAsync(bool present)
    {
        try
        {
            await _js.InvokeVoidAsync(present ? "storytimeShellHint.set" : "storytimeShellHint.clear");
        }
        catch
        {
            // JS unavailable during prerender/tests.
        }
    }

    private sealed class PersistedAuth
    {
        public string? Token { get; set; }
        public string? Email { get; set; }
        public string? DisplayName { get; set; }
        public string? ArchiveId { get; set; }
        public string? ArchiveName { get; set; }
        public string? ArchiveKind { get; set; }
        public List<string>? Roles { get; set; }
        public bool RequiresTwoFactorSetup { get; set; }
        public DateTimeOffset? DeletionScheduledFor { get; set; }
        public bool RememberMe { get; set; }
    }
}
