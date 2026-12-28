using Microsoft.Extensions.Configuration;
using StoryTime.Application;
using StoryTime.Application.DTOs;

namespace StoryTime.Web.Services;

public class SiteBrandState
{
    private readonly ApiClient _api;
    private bool _loaded;

    public SiteBrandState(ApiClient api, IConfiguration config)
    {
        _api = api;
        Domain = SiteBrand.NormalizeDomain(config["Site:Domain"]);
        Name = SiteBrand.ResolveName(config["Site:Name"], Domain);
        Tagline = SiteBrand.ResolveTagline(config["Site:Tagline"]);
    }

    public string Name { get; private set; }
    public string Tagline { get; private set; }
    public string? Domain { get; private set; }
    /// <summary>AI is a paid extra on this site after a free trial.</summary>
    public bool AiRequiresSubscription { get; private set; }

    public event Action? Changed;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded) return;
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var features = await _api.GetAuthFeaturesAsync();
        if (features is not null)
            Apply(features);
        _loaded = true;
        Changed?.Invoke();
    }

    private void Apply(AuthFeaturesDto features)
    {
        if (!string.IsNullOrWhiteSpace(features.SiteName))
            Name = features.SiteName;
        if (!string.IsNullOrWhiteSpace(features.Tagline))
            Tagline = features.Tagline;
        Domain = string.IsNullOrWhiteSpace(features.SiteDomain)
            ? Domain
            : SiteBrand.NormalizeDomain(features.SiteDomain);
        AiRequiresSubscription = features.AiRequiresSubscription;
    }
}
