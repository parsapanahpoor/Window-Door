using Window.Application.Services.Interfaces;
using Window.Application.Services.Services;
namespace Window.Web;
public sealed class SmsNotificationWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<SmsNotificationWorker> logger) : BackgroundService
{
    public static async Task RunOnceAsync(IServiceProvider provider, CancellationToken ct)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SubscriptionReminderService>().EnqueueTodayAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ISmsNotificationQueue>().DispatchAsync("notification-pump", 100, ct);
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("SmsNotifications:WorkerEnabled")) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Notification pump failed with {ErrorType}", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
