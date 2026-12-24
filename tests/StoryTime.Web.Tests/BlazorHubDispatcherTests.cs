using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace StoryTime.Web.Tests;

public class BlazorHubDispatcherTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly StoryTimeWebFactory _factory;

    public BlazorHubDispatcherTests(StoryTimeWebFactory factory) => _factory = factory;

    [Fact]
    public void BlazorHub_LongPolls_Finish_Before_Public_Proxy_Timeout()
    {
        _ = _factory.Services;
        var options = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(endpoint => endpoint.Metadata.GetMetadata<HttpConnectionDispatcherOptions>())
            .FirstOrDefault(dispatcher => dispatcher is not null);

        options.Should().NotBeNull("the Blazor hub must expose HttpConnectionDispatcherOptions");
        options!.LongPolling.PollTimeout.Should().Be(TimeSpan.FromSeconds(15));
        options.ApplicationMaxBufferSize.Should().Be(8 * 1024 * 1024);
        options.TransportMaxBufferSize.Should().Be(8 * 1024 * 1024);
    }
}
