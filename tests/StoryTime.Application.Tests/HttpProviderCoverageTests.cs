using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Application.Tests;

public class HttpProviderCoverageTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            : this((req, _) => Task.FromResult(responder(req))) { }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _responder(request, cancellationToken);
    }

    [Fact]
    public async Task OpenAiCompatible_Complete_And_Embed_With_Fallback()
    {
        var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("embeddings"))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            var json = """{"choices":[{"message":{"content":"hello from openai"}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var options = Options.Create(new AiOptions { Provider = "OpenAI", ApiKey = "sk-test", ChatModel = "gpt", EmbeddingModel = "emb" });
        var provider = new OpenAiCompatibleAiProvider(http, options, NullLogger<OpenAiCompatibleAiProvider>.Instance);

        (await provider.CompleteAsync("sys", "user")).Should().Be("hello from openai");
        var emb = await provider.EmbedAsync("fallback text");
        emb.Should().HaveCount(256);
        provider.ProviderName.Should().Be("ChatGPT (OpenAI)");
    }

    [Fact]
    public async Task OpenAiCompatible_Sends_Interview_Turns_As_Chat_Messages()
    {
        string? body = null;
        var handler = new StubHandler(req =>
        {
            body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            var json = """{"choices":[{"message":{"content":"Who helped you pack the truck?"}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var provider = new OpenAiCompatibleAiProvider(
            http,
            Options.Create(new AiOptions { Provider = "OpenAI", ChatModel = "gpt" }),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

        var reply = await provider.CompleteAsync(
            "sys",
            [
                ("assistant", "When did you last move?"),
                ("user", "We left Oak Street in 1987."),
                ("user", "Ask one follow-up that stays inside that same event.")
            ]);
        reply.Should().Be("Who helped you pack the truck?");
        body.Should().Contain("\"role\":\"system\"");
        body.Should().Contain("When did you last move?");
        body.Should().Contain("We left Oak Street in 1987.");
        body.Should().Contain("stays inside that same event");
        body.Should().Contain("\"role\":\"assistant\"");
    }

    [Fact]
    public async Task OpenAiCompatible_Embed_Success()
    {
        var handler = new StubHandler(_ =>
        {
            var json = """{"data":[{"embedding":[0.1,0.2,0.3]}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var provider = new OpenAiCompatibleAiProvider(http, Options.Create(new AiOptions()), NullLogger<OpenAiCompatibleAiProvider>.Instance);
        (await provider.EmbedAsync("x")).Should().Equal(0.1f, 0.2f, 0.3f);
    }

    [Fact]
    public async Task Ollama_Complete_And_Embed_Paths()
    {
        var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("embeddings"))
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            var json = """{"message":{"content":"ollama says hi"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var provider = new OllamaAiProvider(http, Options.Create(new AiOptions { ChatModel = "llama", EmbeddingModel = "nomic" }));
        (await provider.CompleteAsync("s", "u")).Should().Be("ollama says hi");
        (await provider.EmbedAsync("text")).Should().HaveCount(256);

        var okEmbed = new StubHandler(_ =>
        {
            var json = """{"embedding":[1,2,3]}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
        var ollama2 = new OllamaAiProvider(new HttpClient(okEmbed) { BaseAddress = new Uri("http://localhost/") }, Options.Create(new AiOptions()));
        (await ollama2.EmbedAsync("ok")).Should().Equal(1f, 2f, 3f);
    }

    [Fact]
    public async Task Whisper_Placeholder_And_Success()
    {
        var empty = new WhisperCompatibleSttProvider(
            new HttpClient(),
            Options.Create(new SpeechOptions { SttBaseUrl = "" }));
        await using (var ms = File.OpenRead(TestAudio.JfkWavPath))
        {
            (await empty.TranscribeAsync(ms, "jfk.wav")).Should().Contain("unavailable");
        }

        long? uploadedBytes = null;
        string? uploadedPayload = null;
        var handler = new StubHandler(async (req, ct) =>
        {
            req.Content.Should().NotBeNull();
            var payload = await req.Content!.ReadAsByteArrayAsync(ct);
            uploadedBytes = payload.LongLength;
            uploadedPayload = Encoding.UTF8.GetString(payload);
            var json = """{"text":"And so my fellow Americans ask not what your country can do for you"}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
        var stt = new WhisperCompatibleSttProvider(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") },
            Options.Create(new SpeechOptions { SttBaseUrl = "http://localhost" }));
        await using (var ms2 = File.OpenRead(TestAudio.JfkWavPath))
        {
            var text = await stt.TranscribeAsync(ms2, "jfk.wav");
            text.Should().ContainEquivalentOf(TestAudio.ExpectedPhrase);
        }

        uploadedPayload.Should().Contain("jfk.wav");
        uploadedBytes.Should().BeGreaterThan(10_000);
    }

    [Fact]
    public async Task Immich_Disabled_And_Enabled_Paths()
    {
        var disabled = new ImmichMediaProvider(
            new HttpClient(),
            Options.Create(new ImmichOptions { Enabled = false }),
            NullLogger<ImmichMediaProvider>.Instance);
        (await disabled.TestConnectionAsync()).Should().BeFalse();
        (await disabled.SearchAsync(new MediaSearchQuery())).Should().BeEmpty();
        (await disabled.GetAsync("x")).Should().BeNull();

        var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("ping"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath.Contains("assets/"))
            {
                var asset = """{"id":"a1","originalFileName":"pic.jpg","type":"IMAGE","fileCreatedAt":"1999-06-15T12:00:00Z"}""";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(asset, Encoding.UTF8, "application/json") };
            }
            if (req.Method == HttpMethod.Post)
            {
                var search = """{"assets":{"items":[{"id":"a1","originalFileName":"pic.jpg","type":"IMAGE","fileCreatedAt":"1999-06-15T12:00:00Z"},{"id":"a2","originalFileName":"other.jpg","type":"IMAGE","fileCreatedAt":"2001-01-01T00:00:00Z"}]}}""";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(search, Encoding.UTF8, "application/json") };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var immich = new ImmichMediaProvider(
            new HttpClient(handler) { BaseAddress = new Uri("http://immich/") },
            Options.Create(new ImmichOptions { Enabled = true, BaseUrl = "http://immich", ApiKey = "key" }),
            NullLogger<ImmichMediaProvider>.Instance);

        (await immich.TestConnectionAsync()).Should().BeTrue();
        var items = await immich.SearchAsync(new MediaSearchQuery(Year: 1999, Take: 10));
        items.Should().ContainSingle(i => i.ExternalId == "a1");
        var got = await immich.GetAsync("a1");
        got.Should().NotBeNull();
        got!.Title.Should().Be("pic.jpg");
    }

    [Fact]
    public async Task Immich_Error_Paths_Return_Empty()
    {
        var failHandler = new StubHandler(_ => throw new HttpRequestException("down"));
        var immich = new ImmichMediaProvider(
            new HttpClient(failHandler) { BaseAddress = new Uri("http://immich/") },
            Options.Create(new ImmichOptions { Enabled = true, BaseUrl = "http://immich" }),
            NullLogger<ImmichMediaProvider>.Instance);
        (await immich.TestConnectionAsync()).Should().BeFalse();
        (await immich.SearchAsync(new MediaSearchQuery())).Should().BeEmpty();
        (await immich.GetAsync("x")).Should().BeNull();

        var badStatus = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var immich2 = new ImmichMediaProvider(
            new HttpClient(badStatus) { BaseAddress = new Uri("http://immich/") },
            Options.Create(new ImmichOptions { Enabled = true, BaseUrl = "http://immich" }),
            NullLogger<ImmichMediaProvider>.Instance);
        (await immich2.SearchAsync(new MediaSearchQuery())).Should().BeEmpty();
        (await immich2.GetAsync("x")).Should().BeNull();
    }

    [Fact]
    public async Task LocalDemo_Get_Works()
    {
        var local = new LocalDemoMediaProvider();
        var item = await local.GetAsync("local-1");
        item!.ExternalId.Should().Be("local-1");
    }
}
