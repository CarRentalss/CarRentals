using System.ComponentModel.DataAnnotations;
using CarRental.Api.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.Api.Contracts;

// Modele zapytań i odpowiedzi zgodne ze szkieletem kontraktu (#26).
// Pola z wymagań są zawsze, kilka dodatkowych (np. totalPrice) ułatwia życie brokerowi.

/// <summary>
/// Auto z katalogu (GET /api/v1/cars). ImageUrl: pełny adres zdjęcia albo null, ImageCredit: autor i licencja zdjęcia albo null.
/// </summary>
public sealed record CarResponse(
    int Id,
    string Make,
    string Model,
    int Year,
    string Location,
    bool Available,
    string? ImageUrl = null,
    string? ImageCredit = null);

/// <summary>Zapytanie o ofertę (POST /api/v1/offers).</summary>
public sealed class CreateOfferRequest
{
    [Required]
    public int? CarId { get; init; }

    /// <summary>Wiek kierowcy.</summary>
    [Required, Range(18, 99)]
    public int? Age { get; init; }

    /// <summary>Ile lat kierowca ma prawo jazdy.</summary>
    [Required, Range(0, 81)]
    public int? LicenseYears { get; init; }

    /// <summary>Miasto odbioru auta.</summary>
    [Required, StringLength(100, MinimumLength = 2)]
    public string? Location { get; init; }

    [Required]
    public DateOnly? StartDate { get; init; }

    [Required]
    public DateOnly? EndDate { get; init; }
}

/// <summary>Oferta (odpowiedź POST /api/v1/offers).</summary>
public sealed record OfferResponse(
    Guid OfferId,
    int CarId,
    decimal DailyPrice,
    decimal DailyInsurancePrice,
    decimal TotalPrice,
    string Currency,
    DateOnly StartDate,
    DateOnly EndDate,
    int Days,
    DateTime ExpiresAt);

/// <summary>Wniosek o wynajem (POST /api/v1/rentals).</summary>
public sealed class CreateRentalRequest
{
    [Required]
    public Guid? OfferId { get; init; }

    [Required, StringLength(100, MinimumLength = 1)]
    public string? FirstName { get; init; }

    [Required, StringLength(100, MinimumLength = 1)]
    public string? LastName { get; init; }

    [Required, EmailAddress, StringLength(254)]
    public string? Email { get; init; }
}

/// <summary>
/// Odpowiedź po złożeniu wniosku albo zmianie statusu. TotalPrice to cena z oferty,
/// a po zgłoszeniu wcześniejszego zwrotu cena za faktyczne dni (co najmniej 1).
/// </summary>
public sealed record RentalStatusChangedResponse(Guid RentalId, RentalStatus Status, decimal TotalPrice);

/// <summary>Status wynajmu (GET /api/v1/rentals/{rentalId}). Po wcześniejszym zwrocie TotalPrice to cena za faktyczne dni.</summary>
public sealed record RentalStatusResponse(
    Guid RentalId,
    RentalStatus Status,
    string? Reason,
    int CarId,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalPrice);

/// <summary>Zgłoszenie zwrotu (POST /api/v1/rentals/{rentalId}/return).</summary>
public sealed class ReturnRequest
{
    /// <summary>Email klienta, sprawdzamy czy to jego wynajem.</summary>
    [Required, EmailAddress, StringLength(254)]
    public string? Email { get; init; }
}

/// <summary>Wiersz na liście wynajmów w panelu pracownika.</summary>
public sealed record EmployeeRentalListItem(
    Guid RentalId,
    int CarId,
    string Car,
    string CustomerName,
    string Email,
    DateOnly StartDate,
    DateOnly EndDate,
    RentalStatus Status,
    decimal TotalPrice);

/// <summary>Szczegóły wynajmu w panelu pracownika. OfferPrice to cena z oferty, inna niż TotalPrice po wcześniejszym zwrocie.</summary>
public sealed record EmployeeRentalDetails(
    Guid RentalId,
    int CarId,
    string Car,
    string Location,
    string FirstName,
    string LastName,
    string Email,
    DateOnly StartDate,
    DateOnly EndDate,
    RentalStatus Status,
    string? Reason,
    decimal TotalPrice,
    decimal OfferPrice,
    string BrokerName,
    DateTime CreatedAt,
    DateTime? ReturnRequestedAt,
    DateTime? CompletedAt,
    string? CompletedBy,
    string? ReturnNote,
    bool HasAttachment);

/// <summary>Stan oferty: ważna, wygasła albo już wynajęta.</summary>
public enum OfferState
{
    Active,
    Expired,
    Rented
}

/// <summary>Filtr i stronicowanie listy ofert w panelu pracownika.</summary>
public sealed class EmployeeOfferQuery
{
    [FromQuery(Name = "state")]
    public OfferState? State { get; init; }

    [FromQuery(Name = "page"), Range(1, 100_000)]
    public int Page { get; init; } = 1;

    [FromQuery(Name = "pageSize"), Range(1, 50)]
    public int PageSize { get; init; } = 20;
}

/// <summary>Zapytanie brokera (auto, kierowca, termin) i oferta, którą na nie wystawiliśmy.</summary>
public sealed record EmployeeOfferListItem(
    Guid OfferId,
    int CarId,
    string Car,
    string BrokerName,
    int DriverAge,
    int LicenseYears,
    string Location,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal DailyPrice,
    decimal DailyInsurancePrice,
    decimal TotalPrice,
    string Currency,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    OfferState State,
    Guid? RentalId);

/// <summary>Jedna strona ofert.</summary>
public sealed record EmployeeOfferPage(IReadOnlyList<EmployeeOfferListItem> Items, int Page, int PageSize, int TotalCount, int TotalPages);

/// <summary>Formularz potwierdzenia zwrotu (multipart/form-data).</summary>
public sealed class ConfirmReturnForm
{
    /// <summary>Krótka notatka o stanie auta.</summary>
    [Required, StringLength(1000, MinimumLength = 3)]
    public string? Note { get; init; }

    /// <summary>Zdjęcie (jpg, png) albo PDF, do 10 MB.</summary>
    [Required]
    public IFormFile? File { get; init; }
}
