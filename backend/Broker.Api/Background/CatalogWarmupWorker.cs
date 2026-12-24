using Broker.Api.Options;
using Broker.Api.Services;
using Microsoft.Extensions.Options;

namespace Broker.Api.Background;

/// <summary>
/// Pobiera katalog aut zaraz po starcie i odświeża go, zanim wygaśnie w cache.
/// Bez tego co kilka minut ktoś trafiał na pusty cache i czekał na odpowiedzi wszystkich wypożyczalni.
/// Gdy któraś wypożyczalnia nie odpowie, próbujemy jeszcze raz po pół minuty, a nie dopiero przy następnym odświeżeniu.
/// </summary>
public sealed class CatalogWarmupWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<CatalogOptions> options,
    TimeProvider clock,
    ILogger<CatalogWarmupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WarmupEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var complete = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var snapshot = await scope.ServiceProvider.GetRequiredService<CatalogService>().RefreshAsync(stoppingToken);
                complete = snapshot.Skipped.Count == 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Nie udało się odświeżyć katalogu w tle.");
            }

            var pause = complete ? TimeSpan.FromMinutes(options.Value.RefreshMinutes) : RetryPause;
            await Task.Delay(pause, clock, stoppingToken);
        }
    }
}
