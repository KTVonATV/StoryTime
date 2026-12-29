using System.Net;
using System.Net.Http.Json;

namespace StoryTime.Web.Services;

/// <summary>
/// Turns "the API did not answer" into an ordinary failed response. Without this, a dropped connection or a
/// timeout while saving is an unhandled exception, which ends the page and loses what the person typed.
/// </summary>
public sealed class ApiUnavailableHandler : DelegatingHandler
{
    public const string UnreachableMessage = "Could not reach the server. Try again in a moment.";
    public const string TimedOutMessage = "The server took too long to answer. Try again in a moment.";

    /// <summary>The client's own timeout must be off, because that one can only throw.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(100);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        HttpResponseMessage? response = null;
        try
        {
            response = await base.SendAsync(request, limit.Token);
            // Read the body here too, so that a connection lost halfway counts as unreachable.
            await response.Content.LoadIntoBufferAsync(limit.Token);
            return response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            response?.Dispose();
            return Failed(request, HttpStatusCode.GatewayTimeout, TimedOutMessage);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            response?.Dispose();
            return Failed(request, HttpStatusCode.ServiceUnavailable, UnreachableMessage);
        }
    }

    private static HttpResponseMessage Failed(HttpRequestMessage request, HttpStatusCode status, string error) =>
        new(status) { RequestMessage = request, Content = JsonContent.Create(new { error }) };
}
