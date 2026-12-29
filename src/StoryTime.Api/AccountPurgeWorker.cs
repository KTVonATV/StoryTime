using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Stories;

namespace StoryTime.Api;

/// <summary>Once an hour, permanently removes accounts and stories whose 30-day hold has passed.</summary>
public class AccountPurgeWorker(IServiceScopeFactory scopes, ILogger<AccountPurgeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                await RunAsync<AccountDeletionService>("accounts", s => s.PurgeDueAsync(stoppingToken));
                await RunAsync<StoryDeletionService>("stories", s => s.PurgeDueAsync(stoppingToken));
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunAsync<T>(string what, Func<T, Task> purge) where T : notnull
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await purge(scope.ServiceProvider.GetRequiredService<T>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Checking for {What} to delete failed. It will be tried again in an hour.", what);
        }
    }
}
