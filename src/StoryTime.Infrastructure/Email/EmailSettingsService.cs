using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StoryTime.Application.Email;
using StoryTime.Domain.Repositories;

namespace StoryTime.Infrastructure.Email;

/// <summary>
/// Resolves effective SMTP settings from admin system settings, falling back to appsettings/env.
/// </summary>
public sealed class EmailSettingsService : IEmailSettingsProvider
{
    private readonly IConfiguration _configuration;
    private readonly ISystemSettingRepository _settings;

    public EmailSettingsService(IConfiguration configuration, ISystemSettingRepository settings)
    {
        _configuration = configuration;
        _settings = settings;
    }

    public async Task<EmailOptions> GetEffectiveAsync(CancellationToken ct = default)
    {
        var fromConfig = _configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        var stored = await _settings.ListAsync(ct);
        var map = stored.ToDictionary(s => s.Key, s => UnquoteJson(s.ValueJson), StringComparer.Ordinal);

        return new EmailOptions
        {
            SmtpHost = Pick(map, EmailSettingKeys.SmtpHost, fromConfig.SmtpHost),
            SmtpPort = PickInt(map, EmailSettingKeys.SmtpPort, fromConfig.SmtpPort),
            UseSsl = PickBool(map, EmailSettingKeys.UseSsl, fromConfig.UseSsl),
            Username = Pick(map, EmailSettingKeys.Username, fromConfig.Username),
            Password = Pick(map, EmailSettingKeys.Password, fromConfig.Password),
            FromAddress = Pick(map, EmailSettingKeys.FromAddress, fromConfig.FromAddress),
            FromName = Pick(map, EmailSettingKeys.FromName, fromConfig.FromName),
            PublicWebUrl = PickPublicOrigin(map, EmailSettingKeys.PublicWebUrl, fromConfig.PublicWebUrl)
        };
    }

    private static string? PickPublicOrigin(IReadOnlyDictionary<string, string> map, string key, string? fallback)
    {
        map.TryGetValue(key, out var stored);
        if (EmailOptions.IsPublicOrigin(stored))
            return stored!.Trim().TrimEnd('/');
        if (EmailOptions.IsPublicOrigin(fallback))
            return fallback!.Trim().TrimEnd('/');
        return Pick(map, key, fallback);
    }

    private static string? Pick(IReadOnlyDictionary<string, string> map, string key, string? fallback) =>
        map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static int PickInt(IReadOnlyDictionary<string, string> map, string key, int fallback)
    {
        if (!map.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            return fallback;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ? port : fallback;
    }

    private static bool PickBool(IReadOnlyDictionary<string, string> map, string key, bool fallback)
    {
        if (!map.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            return fallback;
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static string UnquoteJson(string valueJson)
    {
        var trimmed = valueJson?.Trim() ?? "";
        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            try
            {
                return JsonSerializer.Deserialize<string>(trimmed) ?? "";
            }
            catch
            {
                return trimmed.Trim('"');
            }
        }

        return trimmed;
    }
}
