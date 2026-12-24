using CarRental.Api.Contracts;
using CarRental.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Api.Services;

/// <summary>Zapytania i oferty wystawione przez naszą wypożyczalnię (panel pracownika).</summary>
public sealed class EmployeeOfferService(CarRentalDbContext db, TimeProvider clock)
{
    public async Task<EmployeeOfferPage> ListAsync(EmployeeOfferQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var now = clock.GetUtcNow().UtcDateTime;

        // Z jednej oferty może powstać najwyżej jeden wynajem (unikalny indeks na OfferId)
        var rows =
            from offer in db.Offers.AsNoTracking()
            join rental in db.Rentals.AsNoTracking() on offer.Id equals rental.OfferId into rentals
            from rental in rentals.DefaultIfEmpty()
            select new { Offer = offer, offer.Car, RentalId = rental == null ? (Guid?)null : rental.Id };

        rows = query.State switch
        {
            OfferState.Rented => rows.Where(r => r.RentalId != null),
            OfferState.Active => rows.Where(r => r.RentalId == null && r.Offer.ExpiresAtUtc >= now),
            OfferState.Expired => rows.Where(r => r.RentalId == null && r.Offer.ExpiresAtUtc < now),
            _ => rows
        };

        var totalCount = await rows.CountAsync(cancellationToken);
        var page = await rows
            .OrderByDescending(r => r.Offer.CreatedAtUtc).ThenBy(r => r.Offer.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(r => new
            {
                r.Offer.Id,
                r.Offer.CarId,
                r.Car.Make,
                r.Car.Model,
                r.Car.Year,
                r.Offer.BrokerName,
                r.Offer.DriverAge,
                r.Offer.LicenseYears,
                r.Offer.Location,
                r.Offer.StartDate,
                r.Offer.EndDate,
                r.Offer.DailyPrice,
                r.Offer.DailyInsurancePrice,
                r.Offer.TotalPrice,
                r.Offer.Currency,
                r.Offer.CreatedAtUtc,
                r.Offer.ExpiresAtUtc,
                r.RentalId
            })
            .ToListAsync(cancellationToken);

        var items = page
            .Select(r => new EmployeeOfferListItem(
                r.Id,
                r.CarId,
                $"{r.Make} {r.Model} ({r.Year})",
                r.BrokerName,
                r.DriverAge,
                r.LicenseYears,
                r.Location,
                r.StartDate,
                r.EndDate,
                r.DailyPrice,
                r.DailyInsurancePrice,
                r.TotalPrice,
                r.Currency,
                AsUtc(r.CreatedAtUtc),
                AsUtc(r.ExpiresAtUtc),
                r.RentalId is not null ? OfferState.Rented : r.ExpiresAtUtc < now ? OfferState.Expired : OfferState.Active,
                r.RentalId))
            .ToList();

        return new EmployeeOfferPage(items, query.Page, query.PageSize, totalCount, (int)Math.Ceiling(totalCount / (double)query.PageSize));
    }

    // Baza oddaje DateTime bez informacji o strefie, a my zawsze zapisujemy UTC
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
