using Broker.Api.Options;
using Broker.Api.Services;
using Microsoft.Extensions.Options;

namespace Broker.Api.Background;

/// <summary>
/// Pobiera katalog aut zaraz po starcie i odświeża go, zanim wygaśnie w cache.
/// Bez tego co kilka minut ktoś trafiał na pusty cache i czekał na odpowiedzi wszystkich wypożyczalni.
/// </summary>
public sealed class CatalogWarmupWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<CatalogOptions> options,
    TimeProvider clock,
    ILogger<CatalogWarmupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WarmupEnabled)
        {
            return;
        }

        // Odświeżamy po 80% czasu życia cache, żeby nowy katalog był przed wygaśnięciem starego
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.CacheMinutes * 0.8), clock);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CatalogService>().RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Nie udało się odświeżyć katalogu w tle.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
