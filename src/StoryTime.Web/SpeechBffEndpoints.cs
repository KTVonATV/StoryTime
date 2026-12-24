using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Features;

namespace StoryTime.Web;

public static class SpeechBffEndpoints
{
    public const string ApiClientName = "StoryTime.Api";

    public static void AddSpeechBff(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = 25 * 1024 * 1024;
        });
        services.AddHttpClient(ApiClientName, client =>
        {
            client.BaseAddress = new Uri(config["ApiBaseUrl"] ?? "http://localhost:5080");
            client.Timeout = TimeSpan.FromMinutes(2);
        });
    }

    /// <summary>
    /// Same-origin multipart upload so interview recordings do not travel
    /// Browser → SignalR JSON → API (the WhatsApp/Telegram pattern).
    /// </summary>
    public static IEndpointRouteBuilder MapSpeechBff(this IEndpointRouteBuilder app)
    {
        app.MapPost("/bff/transcribe", async (HttpContext http) =>
        {
            var factory = http.RequestServices.GetRequiredService<IHttpClientFactory>();
            return await TranscribeCoreAsync(http, factory, http.RequestAborted);
        });
        return app;
    }

    private static async Task<IResult> TranscribeCoreAsync(
        HttpContext http,
        IHttpClientFactory httpFactory,
        CancellationToken ct)
    {
        if (!http.Request.Headers.TryGetValue("Authorization", out var authHeader)
            || string.IsNullOrWhiteSpace(authHeader))
            return Results.Json(new { error = "Missing bearer token." }, statusCode: 401);

        IFormCollection form;
        try
        {
            form = await http.Request.ReadFormAsync(ct);
        }
        catch
        {
            return Results.BadRequest(new { error = "Expected multipart form audio." });
        }

        if (!Guid.TryParse(form["archiveId"].ToString(), out var archiveId))
            return Results.BadRequest(new { error = "archiveId is required." });

        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length <= 0)
            return Results.BadRequest(new { error = "Audio file is required." });
        if (file.Length > 25 * 1024 * 1024)
            return Results.BadRequest(new { error = "Audio file must be 25 MB or smaller." });

        var client = httpFactory.CreateClient(ApiClientName);
        using var outgoing = new MultipartFormDataContent();
        await using var stream = file.OpenReadStream();
        var part = new StreamContent(stream);
        var rawType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType.Trim();
        if (!MediaTypeHeaderValue.TryParse(rawType, out var parsedType) || string.IsNullOrWhiteSpace(parsedType.MediaType))
            parsedType = new MediaTypeHeaderValue("application/octet-stream");
        part.Headers.ContentType = parsedType;
        outgoing.Add(part, "file", string.IsNullOrWhiteSpace(file.FileName) ? "turn.webm" : file.FileName);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/archives/{archiveId:D}/speech/transcribe")
        {
            Content = outgoing
        };
        request.Headers.TryAddWithoutValidation("Authorization", authHeader.ToString());

        HttpResponseMessage? response = null;
        try
        {
            response = await client.SendAsync(request, ct);
            var payload = await response.Content.ReadAsStringAsync(ct);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            return Results.Content(payload, contentType, statusCode: (int)response.StatusCode);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "Transcription service is unavailable." }, statusCode: 502);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.Json(new { error = "Transcription timed out." }, statusCode: 504);
        }
        finally
        {
            response?.Dispose();
        }
    }
}
