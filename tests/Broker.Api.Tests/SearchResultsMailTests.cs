using System.Net;
using System.Net.Http.Json;
using Broker.Api.Contracts;
using Broker.Api.Mailing;
using Microsoft.EntityFrameworkCore;

namespace Broker.Api.Tests;

/// <summary>
/// Wymaganie: gdy znamy adres email, użytkownik dostaje link do wyników wyszukiwania ważny 10 minut.
/// Anonim adresu nie podaje, więc maila nie dostaje.
/// </summary>
public sealed class SearchResultsMailTests : IAsyncLifetime
{
    private readonly FakeCarRentalHandler _carRental = new();
    private readonly BrokerApiFactory _factory;

    public SearchResultsMailTests()
    {
        _factory = new BrokerApiFactory(() => new ForwardingHandler(_carRental));
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task PostOffers_LoggedIn_SendsMailWithLinkToResults()
    {
        using var client = _factory.CreateBrowserClient();
        await BrokerApiFactory.LoginAsync(client, "jan");

        var offer = await CreateQuoteAsync(client);

        var mail = await _factory.Emails.WaitForSingleAsync();
        Assert.Contains("@", mail.To, StringComparison.Ordinal);
        Assert.Contains("wyniki wyszukiwania", mail.Subject, StringComparison.Ordinal);
        var link = $"https://localhost/cars/our/1?{SearchResultsMailer.LinkParameter}={offer.QuoteId}";
        Assert.Contains(link, mail.PlainText, StringComparison.Ordinal);
        Assert.Contains(link, mail.Html, StringComparison.Ordinal);
        Assert.Contains("10 minut", mail.PlainText, StringComparison.Ordinal);
        Assert.Contains(offer.ProviderName, mail.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostOffers_Anonymous_SendsNoMail()
    {
        using var client = _factory.CreateBrowserClient();

        await CreateQuoteAsync(client);

        Assert.Empty(_factory.Emails.Sent);
    }

    [Fact]
    public async Task GetSaved_FreshQuote_ReturnsSameOfferWithoutLogin()
    {
        using var client = _factory.CreateBrowserClient();
        await BrokerApiFactory.LoginAsync(client, "jan");
        var offer = await CreateQuoteAsync(client);
        using var anonymous = _factory.CreateBrowserClient();

        using var response = await anonymous.GetAsync($"/api/v1/offers/saved?ids={offer.QuoteId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<QuoteResult>(BrokerApiFactory.Json);
        var saved = Assert.Single(result!.Offers);
        Assert.Equal(offer.QuoteId, saved.QuoteId);
        Assert.Equal(offer.TotalPrice, saved.TotalPrice);
        Assert.Equal(offer.DailyPrice, saved.DailyPrice);
        Assert.Equal(offer.ProviderName, saved.ProviderName);
        Assert.Equal(offer.Days, saved.Days);
    }

    [Fact]
    public async Task GetSaved_AfterTenMinutes_Returns410()
    {
        using var client = _factory.CreateBrowserClient();
        var offer = await CreateQuoteAsync(client);
        _factory.WithDb(db =>
        {
            var quote = db.Quotes.Single(q => q.Id == offer.QuoteId);
            quote.CreatedAtUtc = DateTime.UtcNow.AddMinutes(-SearchResultsMailer.LinkMinutes - 1);
            return db.SaveChanges();
        });

        using var response = await client.GetAsync($"/api/v1/offers/saved?ids={offer.QuoteId}");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("to-nie-jest-guid", HttpStatusCode.BadRequest)]
    [InlineData("7d4b2f0e-6a3c-4c58-9d0b-2f1f3c5a9e11", HttpStatusCode.NotFound)]
    public async Task GetSaved_BadOrUnknownIds_ReturnsError(string ids, HttpStatusCode expected)
    {
        using var client = _factory.CreateBrowserClient();

        using var response = await client.GetAsync($"/api/v1/offers/saved?ids={ids}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public void BuildLink_JoinsIdsAndTrimsSlash()
    {
        var first = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var second = Guid.Parse("22222222-2222-2222-2222-222222222222");

        var link = SearchResultsMailer.BuildLink("https://example.test/", "other-group", "A 7", [first, second]);

        Assert.Equal($"https://example.test/cars/other-group/A%207?wyniki={first},{second}", link);
    }

    private static async Task<ProviderOffer> CreateQuoteAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/offers", new
        {
            provider = "our",
            carId = "1",
            startDate = Today.AddDays(7),
            endDate = Today.AddDays(10),
            age = 30,
            licenseYears = 8,
            location = "Warszawa"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<QuoteResult>(BrokerApiFactory.Json);
        return Assert.Single(result!.Offers);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();
}
