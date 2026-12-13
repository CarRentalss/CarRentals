using CarRental.Api.Data;
using CarRental.Api.Domain;
using CarRental.Api.Email;
using CarRental.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Api.Tests;

/// <summary>
/// Mail okresowy: przypomnienie o zwrocie dzień przed końcem wynajmu.
/// Wynajem z TestApi trwa od 10 do 13 listopada 2026, zegar testowy startuje 2 listopada o 9:00 UTC.
/// </summary>
public class ReturnReminderTests
{
    private static async Task<Guid> CreateRentalAsync(CarRentalApiFactory factory, RentalStatus status)
    {
        var broker = factory.CreateBrokerClient();
        var offer = await TestApi.CreateOfferAsync(broker, TestApi.OfferBody());
        var rental = await TestApi.CreateRentalAsync(broker, offer.OfferId);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CarRentalDbContext>();
        var entity = await db.Rentals.SingleAsync(r => r.Id == rental.RentalId);
        entity.Status = status;
        await db.SaveChangesAsync();
        return rental.RentalId;
    }

    private static async Task<int> SendAsync(CarRentalApiFactory factory, string? rentalsUrl = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CarRentalDbContext>();
        var options = rentalsUrl is null
            ? null
            : Microsoft.Extensions.Options.Options.Create(new EmailOptions { RentalsUrl = rentalsUrl });
        var service = new ReturnReminderService(db, factory.Emails, factory.Clock, NullLogger<ReturnReminderService>.Instance, options);
        return await service.SendForTomorrowAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Send_DayBeforeEnd_SendsReminderToCustomer()
    {
        await using var factory = new CarRentalApiFactory();
        var rentalId = await CreateRentalAsync(factory, RentalStatus.Confirmed);
        factory.Clock.Advance(TimeSpan.FromDays(10)); // 12 listopada, wynajem kończy się 13

        var sent = await SendAsync(factory, "https://example.test/rentals");

        Assert.Equal(1, sent);
        var mail = Assert.Single(factory.Emails.Sent);
        Assert.Equal("jan.kowalski@example.com", mail.To);
        Assert.Contains("Przypomnienie o zwrocie", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("Toyota Corolla (2022)", mail.Html, StringComparison.Ordinal);
        Assert.Contains(rentalId.ToString(), mail.PlainText, StringComparison.Ordinal);
        Assert.Contains("https://example.test/rentals", mail.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_OtherDay_SendsNothing()
    {
        await using var factory = new CarRentalApiFactory();
        await CreateRentalAsync(factory, RentalStatus.Confirmed);
        factory.Clock.Advance(TimeSpan.FromDays(8)); // 10 listopada, do końca jeszcze 3 dni

        var sent = await SendAsync(factory);

        Assert.Equal(0, sent);
        Assert.Empty(factory.Emails.Sent);
    }

    [Theory]
    [InlineData(RentalStatus.Pending)]
    [InlineData(RentalStatus.ReturnRequested)]
    [InlineData(RentalStatus.Completed)]
    [InlineData(RentalStatus.Rejected)]
    public async Task Send_RentalNotConfirmed_SendsNothing(RentalStatus status)
    {
        await using var factory = new CarRentalApiFactory();
        await CreateRentalAsync(factory, status);
        factory.Clock.Advance(TimeSpan.FromDays(10));

        var sent = await SendAsync(factory);

        Assert.Equal(0, sent);
        Assert.Empty(factory.Emails.Sent);
    }

    [Fact]
    public void Schedule_OnlyOncePerDayInConfiguredHour()
    {
        var atSeven = new DateTimeOffset(2026, 12, 14, 7, 20, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(atSeven.UtcDateTime);

        Assert.True(ReturnReminderSchedule.IsDue(atSeven, 7, lastRun: null));
        Assert.True(ReturnReminderSchedule.IsDue(atSeven, 7, lastRun: today.AddDays(-1)));
        Assert.False(ReturnReminderSchedule.IsDue(atSeven, 7, lastRun: today));
        Assert.False(ReturnReminderSchedule.IsDue(atSeven.AddHours(2), 7, lastRun: null));
        Assert.False(ReturnReminderSchedule.IsDue(atSeven, -1, lastRun: null));
    }
}
