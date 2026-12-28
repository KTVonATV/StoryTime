using Microsoft.AspNetCore.Mvc;
using StoryTime.Infrastructure.Ai;

namespace StoryTime.Api;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            if (context.Response.HasStarted)
                throw;

            var (status, title) = Map(ex);
            if (status >= 500)
                logger.LogError(ex, "Unhandled exception");
            else
                logger.LogWarning(ex, "Handled exception → {Status}", status);

            context.Response.Clear();
            context.Response.StatusCode = status;
            await Results.Problem(
                    detail: ex.Message,
                    statusCode: status,
                    title: title)
                .ExecuteAsync(context);
        }
    }

    private static (int Status, string Title) Map(Exception ex) => ex switch
    {
        AiSubscriptionRequiredException => (StatusCodes.Status402PaymentRequired, "AI subscription required"),
        UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "Forbidden"),
        KeyNotFoundException => (StatusCodes.Status404NotFound, "Not Found"),
        ArgumentException => (StatusCodes.Status400BadRequest, "Bad Request"),
        InvalidOperationException => (StatusCodes.Status400BadRequest, "Bad Request"),
        _ => (StatusCodes.Status500InternalServerError, "Server Error")
    };
}
