using CarRental.Api.Domain;

namespace CarRental.Api.Tests;

/// <summary>Testy metod domenowych (przejścia statusów wynajmu, ważność oferty).</summary>
public class DomainTests
{
    private static readonly DateTime Now = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private static Offer NewOffer() => new()
    {
        Id = Guid.NewGuid(),
        CarId = 3,
        StartDate = new DateOnly(2026, 11, 10),
        EndDate = new DateOnly(2026, 11, 13),
        DailyPrice = 130m,
        DailyInsurancePrice = 30m,
        TotalPrice = 480m,
        BrokerName = "OurBroker",
        CreatedAtUtc = Now,
        ExpiresAtUtc = Now.AddMinutes(10)
    };

    // Serwis wczytuje ofertę razem z wynajmem (Include), bo z niej są ceny dzienne do rozliczenia zwrotu
    private static Rental NewConfirmedRental()
    {
        var offer = NewOffer();
        var rental = offer.CreateRental("Jan", "Kowalski", "jan@example.com", Now);
        rental.Offer = offer;
        rental.Process(carIsActive: true, Now);
        return rental;
    }

    [Fact]
    public void IsExpired_ExactlyAtExpiry_ReturnsFalse()
    {
        var offer = NewOffer();

        Assert.False(offer.IsExpired(offer.ExpiresAtUtc));
        Assert.True(offer.IsExpired(offer.ExpiresAtUtc.AddSeconds(1)));
    }

    [Fact]
    public void CreateRental_FromOffer_CopiesTermsAndStartsPending()
    {
        var offer = NewOffer();

        var rental = offer.CreateRental(" Jan ", "Kowalski", "jan@example.com ", Now);

        Assert.Equal(offer.Id, rental.OfferId);
        Assert.Equal(offer.CarId, rental.CarId);
        Assert.Equal(offer.StartDate, rental.StartDate);
        Assert.Equal(offer.EndDate, rental.EndDate);
        Assert.Equal(offer.TotalPrice, rental.TotalPrice);
        Assert.Equal("OurBroker", rental.BrokerName);
        Assert.Equal("Jan", rental.FirstName);
        Assert.Equal("jan@example.com", rental.Email);
        Assert.Equal(RentalStatus.Pending, rental.Status);
        Assert.NotEqual(Guid.Empty, rental.Id);
    }

    [Fact]
    public void Process_InactiveCar_RejectsWithReason()
    {
        var rental = NewOffer().CreateRental("Jan", "Kowalski", "jan@example.com", Now);

        rental.Process(carIsActive: false, Now.AddSeconds(10));

        Assert.Equal(RentalStatus.Rejected, rental.Status);
        Assert.False(string.IsNullOrWhiteSpace(rental.Reason));
        Assert.False(rental.BlocksCar);
    }

    [Fact]
    public void Process_CarTakenInThatTime_RejectsWithReason()
    {
        var rental = NewOffer().CreateRental("Jan", "Kowalski", "jan@example.com", Now);

        rental.Process(carIsActive: true, carIsFree: false, Now.AddSeconds(10));

        Assert.Equal(RentalStatus.Rejected, rental.Status);
        Assert.Contains("wynajęty", rental.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void RequestReturn_ConfirmedRental_SetsReturnRequested()
    {
        var rental = NewConfirmedRental();
        Assert.True(rental.CanRequestReturn);

        rental.RequestReturn(Now.AddDays(1));

        Assert.Equal(RentalStatus.ReturnRequested, rental.Status);
        Assert.Equal(Now.AddDays(1), rental.ReturnRequestedAtUtc);
        Assert.True(rental.CanConfirmReturn);
        Assert.True(rental.BlocksCar);
    }

    // Wynajem 10.11 - 13.11 (3 dni po 160 zł). Zwrot przed początkiem i w pierwszym dniu to minimum, czyli jeden dzień.
    [Theory]
    [InlineData("2026-11-02T09:00:00", 1, 160)]
    [InlineData("2026-11-10T18:00:00", 1, 160)]
    [InlineData("2026-11-11T08:00:00", 1, 160)]
    [InlineData("2026-11-12T23:59:59", 2, 320)]
    [InlineData("2026-11-13T10:00:00", 3, 480)]
    [InlineData("2026-11-20T10:00:00", 3, 480)]
    public void RequestReturn_DifferentDays_ChargesActualDaysBetweenOneAndPlanned(string returnedAt, int days, int price)
    {
        var rental = NewConfirmedRental();
        Assert.Equal(3, rental.BilledDays);

        rental.RequestReturn(DateTime.Parse(returnedAt, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(days, rental.BilledDays);
        Assert.Equal(price, rental.TotalPrice);
        Assert.Equal(480m, rental.Offer.TotalPrice);
    }

    [Fact]
    public void CompleteReturn_EmployeeConfirmsDaysLater_ChargesDaysUntilCustomerRequest()
    {
        var rental = NewConfirmedRental();
        rental.RequestReturn(new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc));

        rental.CompleteReturn("anna", "Bez rys.", "abc.pdf", "application/pdf", "protokol.pdf", new DateTime(2026, 11, 13, 9, 0, 0, DateTimeKind.Utc));

        Assert.Equal(160m, rental.TotalPrice);
    }

    [Fact]
    public void RequestReturn_PendingRental_Throws()
    {
        var rental = NewOffer().CreateRental("Jan", "Kowalski", "jan@example.com", Now);

        Assert.Throws<InvalidOperationException>(() => rental.RequestReturn(Now));
    }

    [Fact]
    public void CompleteReturn_ReturnRequestedRental_SetsCompletedAndAttachment()
    {
        var rental = NewConfirmedRental();
        rental.RequestReturn(Now);

        rental.CompleteReturn("anna", " Bez rys. ", "abc.pdf", "application/pdf", "protokol.pdf", Now.AddHours(1));

        Assert.Equal(RentalStatus.Completed, rental.Status);
        Assert.Equal("anna", rental.CompletedBy);
        Assert.Equal("Bez rys.", rental.ReturnNote);
        Assert.Equal("abc.pdf", rental.AttachmentKey);
        Assert.False(rental.BlocksCar);
    }

    [Theory]
    [InlineData("JAN@example.com ", true)]
    [InlineData("inny@example.com", false)]
    public void HasCustomerEmail_VariousEmails_ComparesIgnoringCase(string email, bool expected)
    {
        var rental = NewOffer().CreateRental("Jan", "Kowalski", "jan@example.com", Now);

        Assert.Equal(expected, rental.HasCustomerEmail(email));
    }

    [Fact]
    public void IsAvailableIn_DifferentCase_ReturnsTrue()
    {
        var car = new Car { Location = "Warszawa" };

        Assert.True(car.IsAvailableIn(" warszawa"));
        Assert.False(car.IsAvailableIn("Kraków"));
    }
}
