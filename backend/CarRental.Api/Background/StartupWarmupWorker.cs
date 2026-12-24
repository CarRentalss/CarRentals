using Azure.Messaging.ServiceBus;
using CarRental.Api.Auth;
using CarRental.Api.Contracts;
using CarRental.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace CarRental.Api.Background;

/// <summary>
/// Rozgrzewka po starcie na Azure: klucze Entra ID, zapytania panelu pracownika i połączenie z kolejką.
/// Bez niej pierwsze wejście pracownika po wdrożeniu trwało kilkanaście sekund (plan B1 ma jeden rdzeń).
/// Tylko czyta. Błąd niczego nie psuje, najwyżej pierwsze żądanie będzie wolniejsze.
/// </summary>
public sealed class StartupWarmupWorker(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<JwtBearerOptions> jwtOptions,
    ILogger<StartupWarmupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(StartDelay, stoppingToken);

        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;

        await TryAsync("klucze Entra ID", async () =>
        {
            if (jwtOptions.Get(AuthConstants.EntraScheme).ConfigurationManager is { } keys)
            {
                await keys.GetConfigurationAsync(stoppingToken);
            }
        });
        await TryAsync("wynajmy", () => services.GetRequiredService<EmployeeRentalService>().ListAsync(null, stoppingToken));
        await TryAsync("oferty", () => services.GetRequiredService<EmployeeOfferService>().ListAsync(new EmployeeOfferQuery(), stoppingToken));
        await TryAsync("kolejka", async () =>
        {
            if (services.GetService<ServiceBusSender>() is { } sender)
            {
                // Pusta paczka nic nie wysyła, tylko otwiera połączenie
                using var batch = await sender.CreateMessageBatchAsync(stoppingToken);
            }
        });
    }

    private async Task TryAsync(string what, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Rozgrzewka po starcie nie wyszła: {What}.", what);
        }
    }
}
