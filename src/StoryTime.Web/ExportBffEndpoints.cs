namespace StoryTime.Web;

public static class ExportBffEndpoints
{
    /// <summary>
    /// Same-origin account export, streamed API → browser. Sending it over the Blazor circuit
    /// would hold every photo in this server's memory and hit the circuit's message limits.
    /// </summary>
    public static IEndpointRouteBuilder MapExportBff(this IEndpointRouteBuilder app)
    {
        app.MapPost("/bff/export", async (HttpContext http, IHttpClientFactory factory) =>
        {
            var ct = http.RequestAborted;
            var authHeader = http.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader))
                return Results.Json(new { error = "Missing bearer token." }, statusCode: 401);

            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me/export");
            request.Headers.TryAddWithoutValidation("Authorization", authHeader);

            HttpResponseMessage response;
            try
            {
                response = await factory.CreateClient(SpeechBffEndpoints.ApiClientName)
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException)
            {
                return Results.Json(new { error = "Export is unavailable." }, statusCode: 502);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Json(new { error = "Export timed out." }, statusCode: 504);
            }

            http.Response.RegisterForDispose(response);
            if (!response.IsSuccessStatusCode)
                return Results.StatusCode((int)response.StatusCode);

            http.Response.Headers.CacheControl = "no-store";
            return Results.Stream(await response.Content.ReadAsStreamAsync(ct), "application/zip");
        });
        return app;
    }
}
