using System.Globalization;
using System.Net;
using CarRental.Api.Domain;

namespace CarRental.Api.Email;

/// <summary>Dane wynajmu potrzebne w mailu (bez encji EF, żeby mail dało się złożyć po zamknięciu transakcji).</summary>
public sealed record RentalEmailData(
    Guid RentalId,
    string Email,
    string FirstName,
    string Car,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalPrice,
    RentalStatus Status,
    string? Reason)
{
    /// <summary>Cena z oferty, gdy klient oddał auto wcześniej i płaci mniej. W innych przypadkach null.</summary>
    public decimal? PriceBeforeEarlyReturn { get; init; }

    public static RentalEmailData From(Rental rental) => new(
        rental.Id,
        rental.Email,
        rental.FirstName,
        $"{rental.Car.Make} {rental.Car.Model} ({rental.Car.Year})",
        rental.StartDate,
        rental.EndDate,
        rental.TotalPrice,
        rental.Status,
        rental.Reason)
    {
        PriceBeforeEarlyReturn = rental.Offer is { } offer && offer.TotalPrice > rental.TotalPrice ? offer.TotalPrice : null,
    };
}

/// <summary>Proste szablony maili po polsku. Dane od klienta zawsze przez HtmlEncode.</summary>
public static class EmailTemplates
{
    private static readonly CultureInfo Pl = PolishCulture();

    /// <param name="d">Dane wynajmu.</param>
    /// <param name="rentalsUrl">Adres strony z wynajmami (Email:RentalsUrl). Bez niego mail odsyła tylko do zakładki.</param>
    public static EmailMessage RentalConfirmed(RentalEmailData d, string? rentalsUrl = null) => Build(
        d,
        "Wynajem potwierdzony",
        $"Twój wynajem auta {d.Car} jest potwierdzony.",
        string.IsNullOrWhiteSpace(rentalsUrl)
            ? "Auto czeka na Ciebie w wybranym terminie. Szczegóły i zgłoszenie zwrotu znajdziesz w zakładce Moje wypożyczenia."
            : $"Auto czeka na Ciebie w wybranym terminie. Wynajmem zarządzasz i zwrot zgłaszasz tutaj: {rentalsUrl.Trim()}");

    public static EmailMessage RentalRejected(RentalEmailData d) => Build(
        d,
        "Wynajem odrzucony",
        $"Niestety nie możemy potwierdzić wynajmu auta {d.Car}.",
        $"Powód: {d.Reason ?? "brak"}. Wybierz inne auto albo inny termin i poproś o nową ofertę.");

    public static EmailMessage ReturnRequested(RentalEmailData d) => Build(
        d,
        "Zgłoszenie zwrotu przyjęte",
        $"Przyjęliśmy zgłoszenie zwrotu auta {d.Car}.",
        EarlyReturnNote(d) + "Pracownik obejrzy auto i potwierdzi zwrot. Wtedy dostaniesz kolejną wiadomość z fakturą.");

    /// <summary>Mail okresowy: dzień przed końcem wynajmu (ReturnReminderService).</summary>
    public static EmailMessage ReturnReminder(RentalEmailData d, string? rentalsUrl = null) => Build(
        d,
        "Przypomnienie o zwrocie",
        $"Jutro kończy się Twój wynajem auta {d.Car}.",
        string.IsNullOrWhiteSpace(rentalsUrl)
            ? "Zwrot zgłosisz w zakładce Moje wypożyczenia. Potem pracownik obejrzy auto i potwierdzi zwrot."
            : $"Zwrot zgłosisz tutaj: {rentalsUrl.Trim()} Potem pracownik obejrzy auto i potwierdzi zwrot.");

    /// <param name="d">Dane wynajmu.</param>
    /// <param name="invoice">Faktura PDF dołączana do maila.</param>
    public static EmailMessage ReturnCompleted(RentalEmailData d, EmailFile? invoice = null) => Build(
        d,
        "Zwrot auta potwierdzony",
        $"Pracownik potwierdził zwrot auta {d.Car}. Wynajem jest zakończony.",
        EarlyReturnNote(d) + (invoice is null
            ? "Dziękujemy, że skorzystałeś z naszej wypożyczalni."
            : "Fakturę za wynajem znajdziesz w załączniku. Dziękujemy, że skorzystałeś z naszej wypożyczalni.")) with
    {
        Attachment = invoice,
    };

    // Bez tego zdania klient widziałby inną cenę niż w ofercie i nie wiedział dlaczego
    private static string EarlyReturnNote(RentalEmailData d) => d.PriceBeforeEarlyReturn is { } before
        ? $"Auto wraca przed końcem terminu, więc płacisz tylko za faktyczne dni (co najmniej jeden): {Money(d.TotalPrice)} zamiast {Money(before)}. "
        : string.Empty;

    private static string Money(decimal amount) => amount.ToString("N2", Pl) + " PLN";

    private static EmailMessage Build(RentalEmailData d, string title, string lead, string footer)
    {
        var subject = $"Car Rentals: {title} ({d.Car})";
        var dates = $"{d.StartDate.ToString("d MMMM yyyy", Pl)} - {d.EndDate.ToString("d MMMM yyyy", Pl)}";
        var price = Money(d.TotalPrice);
        var number = d.RentalId.ToString();

        string E(string s) => WebUtility.HtmlEncode(s);

        var html = $"""
            <!DOCTYPE html>
            <html lang="pl">
            <body style="font-family: Arial, sans-serif; color: #1f2933; line-height: 1.5;">
              <h1 style="font-size: 20px;">{E(title)}</h1>
              <p>Dzień dobry {E(d.FirstName)},</p>
              <p>{E(lead)}</p>
              <table style="border-collapse: collapse;">
                <tr><td style="padding: 2px 12px 2px 0;">Auto</td><td><strong>{E(d.Car)}</strong></td></tr>
                <tr><td style="padding: 2px 12px 2px 0;">Termin</td><td>{E(dates)}</td></tr>
                <tr><td style="padding: 2px 12px 2px 0;">Cena</td><td>{E(price)}</td></tr>
                <tr><td style="padding: 2px 12px 2px 0;">Numer wynajmu</td><td>{E(number)}</td></tr>
              </table>
              <p>{E(footer)}</p>
              <p style="color: #6b7280; font-size: 12px;">Wiadomość wysłana automatycznie, nie odpowiadaj na nią.</p>
            </body>
            </html>
            """;

        var text = $"""
            {title}

            Dzień dobry {d.FirstName},
            {lead}

            Auto: {d.Car}
            Termin: {dates}
            Cena: {price}
            Numer wynajmu: {number}

            {footer}
            """;

        return new EmailMessage(d.Email, subject, html, text);
    }

    // Obraz bez ICU (tryb invariant) nie zna pl-PL, wtedy daty wyjdą po angielsku, ale mail i tak pójdzie
    private static CultureInfo PolishCulture()
    {
        try
        {
            return CultureInfo.GetCultureInfo("pl-PL");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}
