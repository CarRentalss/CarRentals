using CarRental.Api.Contracts;
using CarRental.Api.Data;
using CarRental.Api.Domain;
using CarRental.Api.Email;
using CarRental.Api.Invoices;
using CarRental.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Api.Services;

public sealed record AttachmentDownload(Stream Content, string ContentType, string FileName);

/// <summary>Operacje panelu pracownika naszej wypożyczalni (#100, #101, #126, #129).</summary>
public sealed class EmployeeRentalService(
    CarRentalDbContext db,
    IFileStorage storage,
    IEmailSender emailSender,
    TimeProvider clock,
    ILogger<EmployeeRentalService> logger)
{
    public async Task<IReadOnlyList<EmployeeRentalListItem>> ListAsync(RentalStatus? status, CancellationToken cancellationToken)
    {
        var query = db.Rentals.AsNoTracking();

        if (status is not null)
        {
            var wanted = status.Value;
            query = query.Where(r => r.Status == wanted);
        }

        var rows = await query
            .OrderBy(r => r.StartDate).ThenBy(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id,
                r.CarId,
                r.Car.Make,
                r.Car.Model,
                r.Car.Year,
                r.FirstName,
                r.LastName,
                r.Email,
                r.StartDate,
                r.EndDate,
                r.Status,
                r.TotalPrice
            })
            .ToListAsync(cancellationToken);

        // Tekst składamy już w pamięci, żeby nie zależeć od tego, jak baza łączy napisy z liczbami
        return rows
            .Select(r => new EmployeeRentalListItem(
                r.Id,
                r.CarId,
                $"{r.Make} {r.Model} ({r.Year})",
                $"{r.FirstName} {r.LastName}",
                r.Email,
                r.StartDate,
                r.EndDate,
                r.Status,
                r.TotalPrice))
            .ToList();
    }

    public async Task<EmployeeRentalDetails?> GetDetailsAsync(Guid rentalId, CancellationToken cancellationToken)
    {
        var rental = await db.Rentals.AsNoTracking()
            .Include(r => r.Car)
            .Include(r => r.Offer)
            .FirstOrDefaultAsync(r => r.Id == rentalId, cancellationToken);

        return rental is null ? null : ToDetails(rental);
    }

    public async Task<ServiceResult<RentalStatusChangedResponse>> ConfirmReturnAsync(
        Guid rentalId, string note, IFormFile file, string employeeName, CancellationToken cancellationToken)
    {
        // Oferta jest potrzebna do faktury (cena dzienna i ubezpieczenie)
        var rental = await db.Rentals
            .Include(r => r.Car)
            .Include(r => r.Offer)
            .FirstOrDefaultAsync(r => r.Id == rentalId, cancellationToken);

        if (rental is null)
        {
            return ServiceError.NotFound("Nie znaleziono wynajmu.");
        }

        if (!rental.CanConfirmReturn)
        {
            return ServiceError.Conflict(rental.Status == RentalStatus.Completed
                ? "Ten zwrot jest już potwierdzony. Odśwież stronę, żeby zobaczyć szczegóły."
                : "Zwrot można potwierdzić dopiero po tym, jak klient go zgłosi.");
        }

        var validation = await AttachmentValidator.ValidateAsync(file, cancellationToken);
        if (!validation.IsSuccess)
        {
            return validation.Error;
        }

        string key;
        await using (var content = file.OpenReadStream())
        {
            key = await storage.SaveAsync(content, validation.Value.Extension, cancellationToken);
        }

        rental.CompleteReturn(
            employeeName,
            note,
            key,
            validation.Value.ContentType,
            Path.GetFileName(file.FileName),
            clock.GetUtcNow().UtcDateTime);

        await db.SaveChangesAsync(cancellationToken);

        // Faktura PDF i mail do klienta z potwierdzeniem zwrotu (#82, #107, #108).
        // Zwrot jest zapisany, więc faktura powstaje także wtedy, gdy pracownik zamknie stronę.
        await SendInvoiceAsync(rental, CancellationToken.None);

        return new RentalStatusChangedResponse(rental.Id, rental.Status, rental.TotalPrice);
    }

    private async Task SendInvoiceAsync(Rental rental, CancellationToken cancellationToken)
    {
        try
        {
            var invoice = InvoiceData.From(rental);
            var pdf = InvoicePdf.Create(invoice);
            var file = new EmailFile(invoice.FileName, InvoicePdf.ContentType, pdf);

            // Zapis faktury w magazynie plików i wysyłka maila nie zależą od siebie, więc idą równolegle
            var save = SaveInvoiceAsync(pdf, cancellationToken);
            var send = emailSender.SendAsync(EmailTemplates.ReturnCompleted(RentalEmailData.From(rental), file), cancellationToken);
            try
            {
                await Task.WhenAll(save, send);
            }
            finally
            {
                // Numer faktury i klucz pliku zapisujemy w bazie także wtedy, gdy mail się nie wysłał
                if (save.IsCompletedSuccessfully)
                {
                    rental.SetInvoice(invoice.Number, save.Result, clock.GetUtcNow().UtcDateTime);
                    await db.SaveChangesAsync(cancellationToken);
                }
            }

            logger.LogInformation("Faktura {InvoiceNumber} do wynajmu {RentalId} zapisana ({InvoiceKey}) i przekazana do wysyłki.",
                invoice.Number, rental.Id, rental.InvoiceKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Zwrot jest już zapisany, pracownik nie powinien dostać błędu przez problem z fakturą albo mailem
            logger.LogError(ex, "Nie udało się zapisać albo wysłać faktury do wynajmu {RentalId}.", rental.Id);
        }
    }

    private async Task<string> SaveInvoiceAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        await using var content = new MemoryStream(pdf, writable: false);
        return await storage.SaveAsync(content, ".pdf", cancellationToken);
    }

    public async Task<ServiceResult<AttachmentDownload>> GetAttachmentAsync(Guid rentalId, CancellationToken cancellationToken)
    {
        var rental = await db.Rentals.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == rentalId, cancellationToken);

        if (rental?.AttachmentKey is null)
        {
            return ServiceError.NotFound("Brak załącznika dla tego wynajmu.");
        }

        var stream = await storage.OpenReadAsync(rental.AttachmentKey, cancellationToken);
        if (stream is null)
        {
            return ServiceError.NotFound("Plik załącznika nie istnieje.");
        }

        return new AttachmentDownload(
            stream,
            rental.AttachmentContentType ?? "application/octet-stream",
            rental.AttachmentFileName ?? "zalacznik");
    }

    private static EmployeeRentalDetails ToDetails(Rental r) => new(
        r.Id,
        r.CarId,
        $"{r.Car.Make} {r.Car.Model} ({r.Car.Year})",
        r.Car.Location,
        r.FirstName,
        r.LastName,
        r.Email,
        r.StartDate,
        r.EndDate,
        r.Status,
        r.Reason,
        r.TotalPrice,
        r.Offer.TotalPrice,
        r.BrokerName,
        AsUtc(r.CreatedAtUtc),
        r.ReturnRequestedAtUtc is null ? null : AsUtc(r.ReturnRequestedAtUtc.Value),
        r.CompletedAtUtc is null ? null : AsUtc(r.CompletedAtUtc.Value),
        r.CompletedBy,
        r.ReturnNote,
        r.AttachmentKey is not null);

    // Baza oddaje DateTime bez informacji o strefie, a my zawsze zapisujemy UTC
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
