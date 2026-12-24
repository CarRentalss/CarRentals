using Broker.Api.Options;
using Broker.Api.Services;
using Microsoft.Extensions.Options;

namespace Broker.Api.Background;

/// <summary>
/// Co kilkanaście sekund pyta wypożyczalnie o wnioski, które jeszcze czekają.
/// Prowadzący wymaga akceptacji wynajmu w krótkim czasie, a Broker akceptuje go przy sprawdzaniu statusu.
/// Bez tego procesu wynajem przepadał, gdy klient zamknął stronę przed potwierdzeniem.
/// </summary>
public sealed class PendingRentalWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<PendingRentalOptions> options,
    TimeProvider clock,
    ILogger<PendingRentalWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.PendingCheckEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.PendingCheckSeconds), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RentalService>().RefreshPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Nie udało się sprawdzić czekających wniosków, spróbujemy przy następnym cyklu.");
            }
        }
    }
}
