using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>A save that fails must say why and keep what was typed, also when the API does not answer at all.</summary>
public class FailedSaveTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000777");
    static readonly Guid MemoryId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000777");

    Func<HttpRequestMessage, HttpResponseMessage> _api = _ => new(HttpStatusCode.NotFound);

    sealed class StubHandler(FailedSaveTests owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(owner._api(request));
    }

    sealed class NeverAnswers : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }

    public FailedSaveTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddScoped<BrowserTimeZone>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new ApiUnavailableHandler { InnerHandler = new StubHandler(this) }) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        Services.AddScoped<SiteBrandState>();
    }

    Task SignInAsync() => Services.GetRequiredService<AuthState>()
        .SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"]));

    [Fact]
    public async Task Goal_form_shows_the_reason_and_keeps_the_text()
    {
        await SignInAsync();
        _api = r => r.Method == HttpMethod.Post
            ? new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "Title is too long." }) }
            : new(HttpStatusCode.NotFound);

        var cut = Render<Goals>();
        cut.WaitForElement("form input").Input("Learn to sail");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => cut.Find("form .error").TextContent.Should().Be("Title is too long."));
        cut.Find("form input").GetAttribute("value").Should().Be("Learn to sail");
    }

    [Fact]
    public async Task Goal_form_survives_an_api_that_is_down()
    {
        await SignInAsync();
        _api = r => r.Method == HttpMethod.Post ? throw new HttpRequestException("refused") : new(HttpStatusCode.NotFound);

        var cut = Render<Goals>();
        cut.WaitForElement("form input").Input("Learn to sail");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => cut.Find("form .error").TextContent.Should().Be(ApiUnavailableHandler.UnreachableMessage));
        cut.Find("form input").GetAttribute("value").Should().Be("Learn to sail");
    }

    [Fact]
    public async Task A_timeout_is_an_ordinary_failed_response_but_a_cancel_by_the_caller_is_not()
    {
        using var client = new HttpClient(new ApiUnavailableHandler
        {
            InnerHandler = new NeverAnswers(),
            Timeout = TimeSpan.FromMilliseconds(50),
        });
        using var response = await client.GetAsync("http://localhost/slow");
        response.StatusCode.Should().Be(HttpStatusCode.GatewayTimeout);
        (await response.Content.ReadAsStringAsync()).Should().Contain(ApiUnavailableHandler.TimedOutMessage);

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var act = () => client.GetAsync("http://localhost/slow", canceled.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Story_text_can_be_corrected_and_an_unchanged_year_is_not_sent()
    {
        await SignInAsync();
        var content = "We saled to the harbor.";
        UpdateMemoryRequest? sent = null;
        _api = r =>
        {
            var path = r.RequestUri!.AbsolutePath;
            if (path != $"/api/archives/{ArchiveId}/memories/{MemoryId}")
                return new(HttpStatusCode.NotFound);
            if (r.Method == HttpMethod.Put)
            {
                sent = r.Content!.ReadFromJsonAsync<UpdateMemoryRequest>().Result;
                content = sent!.Content!;
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { Id = MemoryId, Title = sent.Title, Content = content }),
                };
            }
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new MemoryDetailDto(MemoryId, "Harbor", content, null, "1961", null,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], [], null, null, [], [], null, null)),
            };
        };

        var cut = Render<Memories>(p => p.Add(x => x.MemoryId, MemoryId));
        cut.WaitForAssertion(() => cut.Find(".memory-story"));
        cut.FindAll("button").Single(b => b.TextContent == "Edit story").Click();
        cut.Find(".memory-detail textarea").Input("We sailed to the harbor.");
        cut.Find(".memory-detail form").Submit();

        cut.WaitForAssertion(() => cut.Find(".memory-story").TextContent.Should().Be("We sailed to the harbor."));
        sent!.Title.Should().Be("Harbor");
        sent.Year.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_a_story_asks_first_keeps_it_on_failure_and_can_be_undone()
    {
        await SignInAsync();
        var works = false;
        var deleted = false;
        var root = $"/api/archives/{ArchiveId}/memories";
        var story = new MemoryDetailDto(MemoryId, "Harbor", "We sailed.", null, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], [], null, null, [], [], null, null);
        var held = new DeletedStoryDto(MemoryId, "Harbor", DateTimeOffset.UtcNow.AddDays(30));
        _api = r =>
        {
            var path = r.RequestUri!.AbsolutePath;
            if (r.Method == HttpMethod.Delete)
            {
                if (!works) return new(HttpStatusCode.InternalServerError);
                deleted = true;
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(held) };
            }
            if (path == $"{root}/{MemoryId}/restore")
            {
                deleted = false;
                return new(HttpStatusCode.NoContent);
            }
            if (path == $"{root}/deleted")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(deleted ? new[] { held } : []) };
            return path == $"{root}/{MemoryId}" && !deleted
                ? new(HttpStatusCode.OK) { Content = JsonContent.Create(story) }
                : new(HttpStatusCode.NotFound);
        };

        var cut = Render<Memories>(p => p.Add(x => x.MemoryId, MemoryId));
        cut.WaitForAssertion(() => cut.Find(".memory-story"));
        void Click(string text) => cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click();

        Click("Delete story…");
        cut.Markup.Should().Contain("restore it for 30 days");
        Click("Delete story");
        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().NotBeEmpty());
        cut.Find(".memory-story");

        works = true;
        Click("Delete story");
        cut.Render(p => p.Add(x => x.MemoryId, (Guid?)null));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Recently deleted"));

        Click("Undo");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("is back in your archive").And.NotContain("Recently deleted"));
    }
}
