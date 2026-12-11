using CarRental.Api.Contracts;
using CarRental.Api.Domain;
using CarRental.Api.Email;
using CarRental.Api.Messaging;
using CarRental.Api.Services;
using CarRental.Api.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Api.IntegrationTests;

/// <summary>
/// Dwa przekrojowe scenariusze na prawdziwym SQL Server (#50): wycena do potwierdzenia
/// i zgłoszenie zwrotu do potwierdzenia przez pracownika. Łączą kilka serwisów naraz,
/// bo pojedyncze testy serwisów tego nie łapią.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Db")]
public sealed class RentalFlowScenarioTests(SqlServerFixture sql)
{
    // Auto Id 1 (Toyota Corolla 2022, Warszawa) jest już w bazie z seeda migracji (HasData),
    // więc oferta na carId:1 trafia we flotę, a potwierdzenie je znajduje. Nie dodajemy auta ręcznie.
    private static CreateRentalRequest Request(Guid offerId) => new()
    {
        OfferId = offerId,
        FirstName = "Jan",
        LastName = "Kowalski",
        Email = "jan.kowalski@example.com"
    };

    [Fact]
    public async Task Scenario_QuoteToConfirmed_SavesConfirmedRentalAndSendsEmail()
    {
        await using var db = await sql.CreateDatabaseAsync();
        var offer = TestData.Offer(carId: 1);
        db.Offers.Add(offer);
        await db.SaveChangesAsync();

        var emails = new FakeEmailSender();
        var rentalService = new RentalService(db, TimeProvider.System, NullLogger<RentalService>.Instance, new InProcessRentalRequestPublisher(), emails);
        var processor = new RentalConfirmationProcessor(db, emails, TimeProvider.System, NullLogger<RentalConfirmationProcessor>.Instance);

        // Wynajem: najpierw Pending
        var created = await rentalService.CreateAsync(Request(offer.Id), "OurBroker", CancellationToken.None);
        Assert.True(created.IsSuccess);
        Assert.Equal(RentalStatus.Pending, created.Value!.Status);

        // Potwierdzenie w tle: Confirmed
        var status = await processor.ProcessAsync(created.Value.RentalId, CancellationToken.None);

        Assert.Equal(RentalStatus.Confirmed, status);
        var saved = await db.Rentals.AsNoTracking().SingleAsync(r => r.Id == created.Value.RentalId);
        Assert.Equal(RentalStatus.Confirmed, saved.Status);
        var mail = Assert.Single(emails.Sent);
        Assert.Equal("jan.kowalski@example.com", mail.To);
        Assert.Contains("potwierdzony", mail.Subject, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Scenario_ReturnRequestToConfirmedByEmployee_CompletesRentalWithAttachment()
    {
        await using var db = await sql.CreateDatabaseAsync();
        var offer = TestData.Offer(carId: 1);
        db.Offers.Add(offer);
        await db.SaveChangesAsync();

        var emails = new FakeEmailSender();
        var storage = new InMemoryFileStorage();
        var rentalService = new RentalService(db, TimeProvider.System, NullLogger<RentalService>.Instance, new InProcessRentalRequestPublisher(), emails);
        var processor = new RentalConfirmationProcessor(db, emails, TimeProvider.System, NullLogger<RentalConfirmationProcessor>.Instance);
        var employee = new EmployeeRentalService(db, storage, emails, TimeProvider.System, NullLogger<EmployeeRentalService>.Instance);

        // Wynajem potwierdzony, bo zwrot można zgłosić tylko dla Confirmed
        var created = await rentalService.CreateAsync(Request(offer.Id), "OurBroker", CancellationToken.None);
        await processor.ProcessAsync(created.Value!.RentalId, CancellationToken.None);
        var rentalId = created.Value.RentalId;

        // Klient zgłasza zwrot
        var returnRequested = await rentalService.RequestReturnAsync(rentalId, "jan.kowalski@example.com", "OurBroker", CancellationToken.None);
        Assert.True(returnRequested.IsSuccess);
        Assert.Equal(RentalStatus.ReturnRequested, returnRequested.Value!.Status);

        // Pracownik potwierdza zwrot ze zdjęciem (poprawny nagłówek jpg)
        var confirmed = await employee.ConfirmReturnAsync(rentalId, "Auto bez uszkodzeń.", JpegFile(), "Anna Pracownik", CancellationToken.None);

        Assert.True(confirmed.IsSuccess);
        Assert.Equal(RentalStatus.Completed, confirmed.Value!.Status);
        var saved = await db.Rentals.AsNoTracking().SingleAsync(r => r.Id == rentalId);
        Assert.Equal(RentalStatus.Completed, saved.Status);
        Assert.NotNull(saved.AttachmentKey);
        // Załącznik pracownika i faktura PDF
        Assert.Equal(2, storage.Files.Count);
        Assert.NotNull(emails.Sent[2].Attachment);
        // Trzy maile: potwierdzenie wynajmu, przyjęcie zgłoszenia zwrotu i potwierdzenie zwrotu
        Assert.Equal(3, emails.Sent.Count);
        Assert.Contains("Zgłoszenie zwrotu przyjęte", emails.Sent[1].Subject, StringComparison.Ordinal);
    }

    // Minimalny poprawny jpg: sama sygnatura FF D8 FF wystarcza walidatorowi (sprawdza pierwsze bajty)
    private static IFormFile JpegFile()
    {
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", "zwrot.jpg")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/jpeg"
        };
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var key = $"{Guid.NewGuid():N}{extension}";
            Files[key] = buffer.ToArray();
            return key;
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);
    }
}
