using System.Globalization;
using System.Net;
using System.Text;
using Broker.Api.Contracts;
using Microsoft.Extensions.Options;

namespace Broker.Api.Mailing;

/// <summary>
/// Mail z linkiem do wyników wyszukiwania. Idzie tylko do zalogowanego użytkownika, bo tylko wtedy znamy adres.
/// Link działa 10 minut, tak jak wyniki wyceny.
/// </summary>
public sealed class SearchResultsMailer(
    IBrokerEmailSender sender,
    IOptions<BrokerEmailOptions> options,
    ILogger<SearchResultsMailer> logger)
{
    /// <summary>Nazwa parametru w adresie strony auta z identyfikatorami zapisanych ofert.</summary>
    public const string LinkParameter = "wyniki";

    /// <summary>Ile minut działa link do wyników.</summary>
    public const int LinkMinutes = 10;

    /// <summary>Wysyła mail. Błąd wysyłki trafia tylko do logu, bo wycena i tak jest już na ekranie.</summary>
    public async Task SendAsync(
        string to,
        string? firstName,
        string providerCode,
        string carId,
        IReadOnlyList<ProviderOffer> offers,
        string? requestBaseUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offers);

        if (offers.Count == 0 || string.IsNullOrWhiteSpace(to))
        {
            return;
        }

        var configured = options.Value.PublicUrl;
        var baseUrl = string.IsNullOrWhiteSpace(configured) ? requestBaseUrl : configured;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            logger.LogWarning("Nie wysyłamy maila z wynikami, bo nie znamy adresu strony (Email:PublicUrl).");
            return;
        }

        try
        {
            var link = BuildLink(baseUrl, providerCode, carId, offers.Select(o => o.QuoteId));
            await sender.SendAsync(Build(to.Trim(), firstName, offers, link), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Nie udało się wysłać maila z linkiem do wyników wyszukiwania.");
        }
    }

    internal static string BuildLink(string baseUrl, string providerCode, string carId, IEnumerable<Guid> quoteIds)
    {
        var ids = string.Join(',', quoteIds.Select(id => id.ToString("D")));
        return $"{baseUrl.Trim().TrimEnd('/')}/cars/{Uri.EscapeDataString(providerCode)}/{Uri.EscapeDataString(carId)}?{LinkParameter}={ids}";
    }

    internal static BrokerEmailMessage Build(string to, string? firstName, IReadOnlyList<ProviderOffer> offers, string link)
    {
        var first = offers[0];
        var greeting = string.IsNullOrWhiteSpace(firstName) ? "Dzień dobry," : $"Dzień dobry {firstName.Trim()},";
        var intro = $"Oto wyniki wyszukiwania dla auta {first.CarLabel} w terminie {Date(first.StartDate)} - {Date(first.EndDate)}.";
        var validity = $"Link działa przez {LinkMinutes} minut. Po tym czasie sprawdź cenę jeszcze raz na stronie auta.";

        var plain = new StringBuilder()
            .AppendLine(greeting)
            .AppendLine()
            .AppendLine(intro)
            .AppendLine();
        var rows = new StringBuilder();

        foreach (var offer in offers)
        {
            var total = Money(offer.TotalPrice, offer.Currency);
            var daily = Money(offer.DailyPrice, offer.Currency);
            var insurance = Money(offer.DailyInsurancePrice, offer.Currency);

            plain.AppendLine(CultureInfo.InvariantCulture, $"- {offer.ProviderName}: {daily} za dzień, ubezpieczenie {insurance} za dzień, razem {total}");
            rows.Append(CultureInfo.InvariantCulture, $"<li><strong>{Html(offer.ProviderName)}</strong>: {Html(daily)} za dzień, ubezpieczenie {Html(insurance)} za dzień, razem <strong>{Html(total)}</strong></li>");
        }

        plain.AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Wróć do wyników: {link}")
            .AppendLine(validity)
            .AppendLine()
            .AppendLine("Car Rentals");

        var html = $"""
            <!DOCTYPE html>
            <html lang="pl">
            <body style="font-family: Arial, sans-serif; color: #1a2433;">
            <p>{Html(greeting)}</p>
            <p>{Html(intro)}</p>
            <ul>{rows}</ul>
            <p><a href="{Html(link)}">Wróć do wyników wyszukiwania</a></p>
            <p>{Html(validity)}</p>
            <p>Car Rentals</p>
            </body>
            </html>
            """;

        return new BrokerEmailMessage(to, $"Car Rentals: wyniki wyszukiwania ({first.CarLabel})", html, plain.ToString());
    }

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    // Kwota po polsku (przecinek), bez zależności od kultur zainstalowanych na serwerze
    private static string Money(decimal value, string currency) =>
        string.Create(CultureInfo.InvariantCulture, $"{value:0.00} {currency}").Replace('.', ',');

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}
