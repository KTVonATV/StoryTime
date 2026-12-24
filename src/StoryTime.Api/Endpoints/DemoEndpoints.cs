using StoryTime.Application.Services;

namespace StoryTime.Api.Endpoints;

public static class DemoEndpoints
{
    public static IEndpointRouteBuilder MapDemoEndpoints(this IEndpointRouteBuilder app)
    {
        var demo = app.MapGroup("/api/demo")
            .AllowAnonymous()
            .RequireRateLimiting("api");

        demo.MapGet(string.Empty, async (PublicDemoService demoService) =>
        {
            var overview = await demoService.GetOverviewAsync();
            return overview is null ? Results.NotFound(new { error = "Demo archive is not available." }) : Results.Ok(overview);
        });

        demo.MapGet("/memories", async (PublicDemoService demoService) =>
            Results.Ok(await demoService.ListMemoriesAsync()));

        demo.MapGet("/memories/{id:guid}", async (Guid id, PublicDemoService demoService) =>
        {
            var memory = await demoService.GetMemoryAsync(id);
            return memory is null ? Results.NotFound() : Results.Ok(memory);
        });

        demo.MapGet("/people", async (PublicDemoService demoService) =>
            Results.Ok(await demoService.ListPeopleAsync()));

        demo.MapGet("/narratives", async (PublicDemoService demoService) =>
            Results.Ok(await demoService.ListNarrativesAsync()));

        demo.MapGet("/narratives/{id:guid}", async (Guid id, PublicDemoService demoService) =>
        {
            var narrative = await demoService.GetNarrativeAsync(id);
            return narrative is null ? Results.NotFound() : Results.Ok(narrative);
        });

        // Explicitly refuse writes — even if a client POSTs here.
        demo.MapMethods("/{**catch-all}", ["POST", "PUT", "PATCH", "DELETE"], () =>
            Results.StatusCode(StatusCodes.Status405MethodNotAllowed));

        return app;
    }
}
