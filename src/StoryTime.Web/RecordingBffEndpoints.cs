namespace StoryTime.Web;

public static class RecordingBffEndpoints
{
    /// <summary>
    /// Same-origin copy of an imported recording, streamed API → browser. The public host does not
    /// route /api, and the file is too large to send over the Blazor circuit.
    /// </summary>
    public static IEndpointRouteBuilder MapRecordingBff(this IEndpointRouteBuilder app)
    {
        app.MapGet("/bff/archives/{archiveId:guid}/memories/{memoryId:guid}/recordings/{recordingId:guid}", async (
            Guid archiveId, Guid memoryId, Guid recordingId, HttpContext http, IHttpClientFactory factory) =>
        {
            var ct = http.RequestAborted;
            var authHeader = http.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader))
                return Results.Json(new { error = "Missing bearer token." }, statusCode: 401);

            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/archives/{archiveId:D}/memories/{memoryId:D}/recordings/{recordingId:D}");
            request.Headers.TryAddWithoutValidation("Authorization", authHeader);

            HttpResponseMessage response;
            try
            {
                response = await factory.CreateClient(SpeechBffEndpoints.ApiClientName)
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException)
            {
                return Results.Json(new { error = "Recording is unavailable." }, statusCode: 502);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Json(new { error = "Recording timed out." }, statusCode: 504);
            }

            http.Response.RegisterForDispose(response);
            if (!response.IsSuccessStatusCode)
                return Results.Json(new { error = "Recording is unavailable." }, statusCode: (int)response.StatusCode);

            http.Response.Headers.CacheControl = "no-store";
            return Results.Stream(
                await response.Content.ReadAsStreamAsync(ct),
                response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        });
        return app;
    }
}
