using CarRental.Api.Data;
using CarRental.Api.Domain;
using CarRental.Api.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CarRental.Api.Services;

/// <summary>
/// Mail okresowy: przypomnienie o zwrocie dzień przed końcem wynajmu.
/// Raz dziennie woła to CarRental.Worker (ReturnReminderJob).
/// Plik jest linkowany do projektu CarRental.Worker, więc bez typów z ASP.NET Core.
/// </summary>
public sealed class ReturnReminderService(
    CarRentalDbContext db,
    IEmailSender emailSender,
    TimeProvider clock,
    ILogger<ReturnReminderService> logger,
    IOptions<EmailOptions>? emailOptions = null)
{
    /// <summary>
    /// Wysyła przypomnienie do klientów, których potwierdzony wynajem kończy się jutro.
    /// Wynajmy po zgłoszeniu zwrotu, zakończone i odrzucone pomijamy. Zwraca liczbę wysłanych maili.
    /// </summary>
    public async Task<int> SendForTomorrowAsync(CancellationToken cancellationToken)
    {
        var tomorrow = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(1);

        var rentals = await db.Rentals.AsNoTracking()
            .Include(r => r.Car)
            .Where(r => r.Status == RentalStatus.Confirmed && r.EndDate == tomorrow)
            .OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var rental in rentals)
        {
            try
            {
                var message = EmailTemplates.ReturnReminder(RentalEmailData.From(rental), emailOptions?.Value.RentalsUrl);
                await emailSender.SendAsync(message, cancellationToken);
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Jeden zły adres nie blokuje pozostałych przypomnień
                logger.LogError(ex, "Nie udało się wysłać przypomnienia dla wynajmu {RentalId}.", rental.Id);
            }
        }

        logger.LogInformation("Przypomnienia o zwrocie na {Date}: wysłano {Sent} z {All}.", tomorrow, sent, rentals.Count);
        return sent;
    }
}

/// <summary>Kiedy puszczać przypomnienia: raz dziennie, w ustawionej godzinie (UTC).</summary>
public static class ReturnReminderSchedule
{
    /// <param name="now">Aktualny czas.</param>
    /// <param name="hourUtc">Godzina wysyłki (0-23). Wartość ujemna wyłącza przypomnienia.</param>
    /// <param name="lastRun">Dzień ostatniej wysyłki w tym procesie albo null.</param>
    public static bool IsDue(DateTimeOffset now, int hourUtc, DateOnly? lastRun)
    {
        if (hourUtc < 0)
        {
            return false;
        }

        var utc = now.UtcDateTime;
        // Tylko w tej jednej godzinie. Dzięki temu restart Workera o innej porze nie wyśle maili drugi raz.
        return utc.Hour == hourUtc && lastRun != DateOnly.FromDateTime(utc);
    }
}
