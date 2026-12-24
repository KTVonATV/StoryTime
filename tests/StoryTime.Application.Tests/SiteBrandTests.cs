using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StoryTime.Application;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Repositories;

namespace StoryTime.Application.Tests;

public class SiteBrandTests
{
    [Theory]
    [InlineData("storiesbycampfire.com", "storiesbycampfire.com")]
    [InlineData("https://www.StoriesByCampfire.com/path", "storiesbycampfire.com")]
    [InlineData("http://storiesbycampfire.com:8080", "storiesbycampfire.com:8080")]
    [InlineData("  STORIESBYCAMPFIRE.COM/ ", "storiesbycampfire.com")]
    public void NormalizeDomain_Strips_Scheme_Www_And_Path(string input, string expected) =>
        SiteBrand.NormalizeDomain(input).Should().Be(expected);

    [Fact]
    public void ResolveName_Prefers_Explicit_Name() =>
        SiteBrand.ResolveName("Stories by Campfire", "storiesbycampfire.com")
            .Should().Be("Stories by Campfire");

    [Fact]
    public void ResolveName_Uses_Domain_When_Name_Is_Empty() =>
        SiteBrand.ResolveName("  ", "storiesbycampfire.com")
            .Should().Be("storiesbycampfire.com");

    [Fact]
    public void ResolveName_Falls_Back_To_StoryTime() =>
        SiteBrand.ResolveName(null, null).Should().Be(SiteBrand.DefaultName);

    [Fact]
    public void CorsOriginsForDomain_Includes_Http_Https_And_Www()
    {
        SiteBrand.CorsOriginsForDomain("storiesbycampfire.com").Should().BeEquivalentTo(
            "https://storiesbycampfire.com",
            "http://storiesbycampfire.com",
            "https://www.storiesbycampfire.com",
            "http://www.storiesbycampfire.com");
    }

    [Fact]
    public async Task SiteBrandService_Prefers_Stored_Name_Over_Config_Domain()
    {
        var services = new ServiceCollection();
        services.AddDbContext<StoryTimeDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        services.AddScoped<IPhotoLibraryConnectionRepository, PhotoLibraryConnectionRepository>();
        services.AddOptions();
        services.Configure<SiteOptions>(o => o.Domain = "from-config.example");
        services.AddScoped<SiteBrandService>();
        await using var sp = services.BuildServiceProvider();

        var settings = sp.GetRequiredService<ISystemSettingRepository>();
        await settings.AddAsync(SystemSetting.Create(SiteBrand.SettingKeys.Name, "\"Campfire Stories\""));
        await settings.AddAsync(SystemSetting.Create(SiteBrand.SettingKeys.Domain, "\"storiesbycampfire.com\""));
        await settings.SaveChangesAsync();

        var brand = await sp.GetRequiredService<SiteBrandService>().GetAsync();
        brand.Name.Should().Be("Campfire Stories");
        brand.Domain.Should().Be("storiesbycampfire.com");
    }
}
