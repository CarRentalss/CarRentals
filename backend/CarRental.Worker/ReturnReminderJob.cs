using CarRental.Api.Services;
using Microsoft.Extensions.Options;

namespace CarRental.Worker;

/// <summary>
/// Zadanie okresowe: raz dziennie, o godzinie Worker:ReminderHourUtc, wysyła przypomnienia o zwrocie
/// klientom, których wynajem kończy się jutro. Kto dostaje maila, decyduje ReturnReminderService.
/// Dzień ostatniej wysyłki trzymamy w pamięci, bo nie chcieliśmy nowej kolumny w bazie tylko do tego.
/// </summary>
public sealed class ReturnReminderJob(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkerOptions> options,
    TimeProvider clock,
    ILogger<ReturnReminderJob> logger) : BackgroundService
{
    private DateOnly? _lastRun;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (settings.ReminderHourUtc < 0)
        {
            logger.LogInformation("Przypomnienia o zwrocie są wyłączone (Worker:ReminderHourUtc < 0).");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(settings.ReminderCheckMinutes));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var now = clock.GetUtcNow();
                if (ReturnReminderSchedule.IsDue(now, settings.ReminderHourUtc, _lastRun))
                {
                    _lastRun = DateOnly.FromDateTime(now.UtcDateTime);
                    await SendOnceAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normalne zatrzymanie
        }
    }

    private async Task SendOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var reminders = scope.ServiceProvider.GetRequiredService<ReturnReminderService>();
            await reminders.SendForTomorrowAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Błąd przy wysyłce przypomnień o zwrocie.");
        }
    }
}
