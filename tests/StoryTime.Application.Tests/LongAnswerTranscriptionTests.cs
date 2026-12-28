using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure;

namespace StoryTime.Application.Tests;

public class LongAnswerTranscriptionTests
{
    /// <summary>
    /// The HTTP client's default gives up after 10 seconds, which lost answers that took longer to transcribe.
    /// </summary>
    [Fact]
    public async Task Transcription_that_takes_longer_than_ten_seconds_still_arrives()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        using var server = new HttpListener();
        server.Prefixes.Add(url);
        server.Start();
        var requests = 0;
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                var ctx = await server.GetContextAsync();
                Interlocked.Increment(ref requests);
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(11));
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("""{"text":"A long story."}"""));
                    ctx.Response.Close();
                });
            }
        });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Speech:SttBaseUrl"] = url, ["ConnectionStrings:Default"] = "Host=unused" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(config);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var stt = scope.ServiceProvider.GetRequiredService<ISpeechToTextProvider>();

        using var audio = new MemoryStream(new byte[64]);
        var text = await stt.TranscribeAsync(audio, "turn.webm");

        text.Should().Be("A long story.");
        requests.Should().Be(1);
        server.Stop();
        await serving.ContinueWith(_ => { });
    }
}
