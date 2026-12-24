using Microsoft.Extensions.Options;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

public class SiteBrandService
{
    private readonly ISystemSettingRepository _settings;
    private readonly SiteOptions _options;

    public SiteBrandService(ISystemSettingRepository settings, IOptions<SiteOptions> options)
    {
        _settings = settings;
        _options = options.Value;
    }

    public async Task<SiteBrandSnapshot> GetAsync(CancellationToken ct = default)
    {
        var name = FirstNonEmpty(await ReadAsync(SiteBrand.SettingKeys.Name, ct), _options.Name);
        var domain = SiteBrand.NormalizeDomain(
            FirstNonEmpty(await ReadAsync(SiteBrand.SettingKeys.Domain, ct), _options.Domain));
        var tagline = SiteBrand.ResolveTagline(
            FirstNonEmpty(await ReadAsync(SiteBrand.SettingKeys.Tagline, ct), _options.Tagline));

        return new SiteBrandSnapshot(SiteBrand.ResolveName(name, domain), domain, tagline);
    }

    private async Task<string?> ReadAsync(string key, CancellationToken ct)
    {
        var setting = await _settings.GetByKeyAsync(key, ct);
        if (setting is null)
            return null;
        var value = SiteBrand.ReadSettingString(setting.ValueJson);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
