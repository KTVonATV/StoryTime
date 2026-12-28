using Microsoft.AspNetCore.Http.Features;

namespace StoryTime.Api;

public static class ZipDownload
{
    /// <summary>A ZIP written straight to the response, never held whole in memory and never cached.</summary>
    public static IResult Stream(HttpContext http, Func<Stream, Task> write, string fileName)
    {
        http.Response.Headers.CacheControl = "no-store";
        // ZipArchive still closes each entry with a small synchronous write, even through its async API.
        // The photo bytes themselves are written asynchronously.
        if (http.Features.Get<IHttpBodyControlFeature>() is { } body)
            body.AllowSynchronousIO = true;
        return Results.Stream(write, "application/zip", fileName);
    }
}
