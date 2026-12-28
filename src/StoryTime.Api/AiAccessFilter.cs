using StoryTime.Infrastructure.Ai;

namespace StoryTime.Api;

/// <summary>Refuses endpoints that only make sense with AI when the account has no AI access.</summary>
public static class AiAccessFilter
{
    public static async ValueTask<object?> RequireAi(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var access = context.HttpContext.RequestServices.GetRequiredService<AiAccessService>();
        return await access.IsAllowedAsync(context.HttpContext.RequestAborted)
            ? await next(context)
            : Results.Json(
                new { error = AiAccessService.RequiredMessage, code = "ai_subscription_required" },
                statusCode: StatusCodes.Status402PaymentRequired);
    }
}
