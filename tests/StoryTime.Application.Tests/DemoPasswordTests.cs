using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using StoryTime.Infrastructure.Auth;

namespace StoryTime.Application.Tests;

public class DemoPasswordTests
{
    private static string Resolve(string environment, string? configured = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Seed:DemoPassword"] = configured })
            .Build();
        return DemoDataSeeder.ResolveDemoPassword(config, new Env { EnvironmentName = environment }, NullLogger.Instance);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Public_password_is_never_used_outside_local_environments(string environment)
    {
        var first = Resolve(environment);
        first.Should().NotBe(DemoDataSeeder.DevelopmentDemoPassword).And.HaveLength(55);
        Resolve(environment).Should().NotBe(first, "it is random");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Local_environments_use_the_documented_password(string environment)
        => Resolve(environment).Should().Be(DemoDataSeeder.DevelopmentDemoPassword);

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void Configured_password_wins(string environment)
        => Resolve(environment, "Configured!1").Should().Be("Configured!1");

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "";
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
