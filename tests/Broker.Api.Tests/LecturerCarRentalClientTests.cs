using System.Net;
using System.Text.Json;
using Broker.Api.Contracts;
using Broker.Api.Providers;
using Broker.Api.Providers.Generic;
using Broker.Api.Providers.LecturerApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broker.Api.Tests;

/// <summary>
/// Adapter do API prowadzącego na fałszywym serwerze: OAuth2, lista aut, wycena (cena za okres albo za dobę),
/// wynajem z akceptacją i zwrot. Prawdziwego API testy nie dotykają.
/// </summary>
public sealed class LecturerCarRentalClientTests
{
    private const string CarId = "0c1f5a52-7d0b-4d39-9c59-2b1f1f0a1111";
    private const string QuoteId = "3f1c2f6e-9a53-4e0c-8a55-6b0e3a2f2222";
    private const string RentId = "9d2b7c11-4f5e-4b7a-9f0a-7c5d4e3b3333";
    private const string AcceptCode = "5a6b7c8d-1e2f-4a3b-8c4d-9e0f1a2b4444";

    private static readonly DateOnly Start = new(2027, 1, 10);

    [Fact]
    public async Task GetCarsAsync_MapsVehiclesAndUsesOAuthToken()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request)
            ? Token()
            : StubHttpHandler.Json(HttpStatusCode.OK, $$"""
                {"vehiclesCount":2,"vehicles":[
                  {"id":"{{CarId}}","brandName":"Toyota","modelName":"Corolla","year":2021,"enginePower":120},
                  {"id":"","brandName":"Bez","modelName":"Id","year":2020}]}
                """));
        var client = Create(handler, "https://rent1.test");

        var cars = await client.GetCarsAsync(CancellationToken.None);

        var car = Assert.Single(cars);
        Assert.Equal(CarId, car.CarId);
        Assert.Equal("Toyota", car.Make);
        Assert.Equal("Corolla", car.Model);
        Assert.Equal(2021, car.Year);
        Assert.Null(car.Location);
        Assert.True(car.Available);
        var api = handler.Requests.Single(r => r.Uri.Host == "rent1.test");
        Assert.Equal("https://rent1.test/vehicles", api.Uri.ToString());
        Assert.Equal("Bearer token-1", api.Headers["Authorization"]);
        var token = handler.Requests.Single(r => r.Uri.Host == "login.test");
        Assert.Contains("client_id=team", token.Body, StringComparison.Ordinal);
        Assert.Contains("scope=rent.api", token.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateOfferAsync_PriceForWholePeriod_SplitsIntoDailyPriceAndRemembersIt()
    {
        var handler = new StubHttpHandler((request, body) =>
        {
            if (IsToken(request))
            {
                return Token();
            }

            var days = JsonDocument.Parse(body!).RootElement.GetProperty("rentDuration").GetInt32();
            return Price(days == 1 ? 100m : 90m * days);
        });
        var client = Create(handler, "https://rent2.test");
        var query = new OfferQuery(CarId, 30, 8, "Warszawa", Start, Start.AddDays(3));

        var offer = await client.CreateOfferAsync(query, CancellationToken.None);
        await client.CreateOfferAsync(query, CancellationToken.None);

        Assert.Equal(270m, offer.TotalPrice);
        Assert.Equal(90m, offer.DailyPrice);
        Assert.Equal(0m, offer.DailyInsurancePrice);
        Assert.Equal(3, offer.Days);
        Assert.Equal("PLN", offer.Currency);
        Assert.Equal($"{QuoteId}@2027-01-10", offer.OfferId);
        Assert.True(offer.ExpiresAtUtc > DateTime.UtcNow);

        // Pierwsza wycena pyta dodatkowo o jeden dzień, druga już nie
        var calls = handler.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/GetPrice", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, calls.Count);
        Assert.Equal($"https://rent2.test/vehicle/{CarId}/GetPrice", calls[0].Uri.ToString());
        using var sent = JsonDocument.Parse(calls[0].Body!);
        Assert.Equal(30, sent.RootElement.GetProperty("age").GetInt32());
        Assert.Equal(8, sent.RootElement.GetProperty("yearsOfHavingDriverLicense").GetInt32());
        Assert.Equal(3, sent.RootElement.GetProperty("rentDuration").GetInt32());
        Assert.Equal("Warszawa", sent.RootElement.GetProperty("location").GetString());
    }

    [Fact]
    public async Task CreateOfferAsync_PricePerDay_MultipliesByDays()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request) ? Token() : Price(95m));
        var client = Create(handler, "https://rent3.test");

        var offer = await client.CreateOfferAsync(new OfferQuery(CarId, 30, 8, "Warszawa", Start, Start.AddDays(4)), CancellationToken.None);

        Assert.Equal(95m, offer.DailyPrice);
        Assert.Equal(380m, offer.TotalPrice);
    }

    [Fact]
    public async Task CreateOfferAsync_OneDay_UsesPriceAsIsWithoutSecondCall()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request) ? Token() : Price(120m));
        var client = Create(handler, "https://rent4.test");

        var offer = await client.CreateOfferAsync(new OfferQuery(CarId, 30, 8, "Warszawa", Start, Start.AddDays(1)), CancellationToken.None);

        Assert.Equal(120m, offer.TotalPrice);
        Assert.Equal(120m, offer.DailyPrice);
        Assert.Single(handler.Requests, r => r.Uri.Host == "rent4.test");
    }

    [Fact]
    public async Task CreateOfferAsync_Provider404_ThrowsRejectedWithDetail()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request)
            ? Token()
            : StubHttpHandler.Json(HttpStatusCode.NotFound, """{"title":"Not Found","detail":"Vehicle not found","status":404}"""));
        var client = Create(handler, "https://rent5.test");

        var ex = await Assert.ThrowsAsync<ProviderRejectedException>(() =>
            client.CreateOfferAsync(new OfferQuery(CarId, 30, 8, "Warszawa", Start, Start.AddDays(1)), CancellationToken.None));

        Assert.Equal(404, ex.StatusCode);
        Assert.Equal("Vehicle not found", ex.Message);
    }

    [Fact]
    public async Task CreateRentalAsync_SendsStartDateAndReturnsBothIds()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request)
            ? Token()
            : StubHttpHandler.Json(HttpStatusCode.OK, $$"""{"rentId":"{{RentId}}","timestamp":"2027-01-01T10:00:00Z","status":"InProgress"}"""));
        var client = Create(handler, "https://rent6.test");

        var rental = await client.CreateRentalAsync(
            new RentalOrder($"{QuoteId}@2027-01-10", "Jan", "Kowalski", "jan@example.com"), CancellationToken.None);

        Assert.Equal($"{QuoteId}|{RentId}", rental.RentalId);
        Assert.Equal(RentalStatus.Pending, rental.Status);
        var call = handler.Requests.Single(r => r.Uri.Host == "rent6.test");
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal($"https://rent6.test/vehicles/Quote/{QuoteId}/Rent", call.Uri.ToString());
        using var sent = JsonDocument.Parse(call.Body!);
        // Bez strefy: na datę z "Z" API prowadzącego odpowiada 500
        Assert.Equal("2027-01-10T00:00:00", sent.RootElement.GetProperty("startDate").GetString());
    }

    [Fact]
    public async Task CreateRentalAsync_Provider500_RetriesOnceWithTimeZone()
    {
        var handler = new StubHttpHandler((request, body) =>
        {
            if (IsToken(request))
            {
                return Token();
            }

            return body!.Contains("T00:00:00Z", StringComparison.Ordinal)
                ? StubHttpHandler.Json(HttpStatusCode.OK, $$"""{"rentId":"{{RentId}}","status":"InProgress"}""")
                : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var client = Create(handler, "https://rent9500.test");

        var rental = await client.CreateRentalAsync(
            new RentalOrder($"{QuoteId}@2027-01-10", "Jan", "Kowalski", "jan@example.com"), CancellationToken.None);

        Assert.Equal($"{QuoteId}|{RentId}", rental.RentalId);
        var calls = handler.Requests.Where(r => r.Uri.Host == "rent9500.test").ToList();
        Assert.Equal(2, calls.Count);
        using var sent = JsonDocument.Parse(calls[1].Body!);
        Assert.Equal("2027-01-10T00:00:00Z", sent.RootElement.GetProperty("startDate").GetString());
    }

    [Fact]
    public async Task CreateRentalAsync_BadOfferId_ThrowsRejectedWithoutCallingApi()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request) ? Token() : new HttpResponseMessage(HttpStatusCode.OK));
        var client = Create(handler, "https://rent7.test");

        var ex = await Assert.ThrowsAsync<ProviderRejectedException>(() =>
            client.CreateRentalAsync(new RentalOrder("zly-numer", "Jan", "Kowalski", "jan@example.com"), CancellationToken.None));

        Assert.Equal(400, ex.StatusCode);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetRentalAsync_WaitingForDecision_AcceptsOnOurHostAndReturnsConfirmed()
    {
        var accepted = false;
        var handler = new StubHttpHandler((request, _) =>
        {
            if (IsToken(request))
            {
                return Token();
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/Accept", StringComparison.Ordinal))
            {
                accepted = true;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            // Link w odpowiedzi celowo prowadzi pod obcy adres: adapter ma wziąć z niego tylko kod
            var status = accepted ? "Completed" : "WaitingForDecision";
            return StubHttpHandler.Json(HttpStatusCode.OK, $$"""
                {"rentId":"{{RentId}}","quoteId":"{{QuoteId}}","status":"{{status}}",
                 "acceptanceLink":"https://obcy.test/vehicles/Quote/x/Rent/y/Accept?code={{AcceptCode}}"}
                """);
        });
        var client = Create(handler, "https://rent8.test");

        var rental = await client.GetRentalAsync($"{QuoteId}|{RentId}", CancellationToken.None);

        Assert.NotNull(rental);
        Assert.Equal(RentalStatus.Confirmed, rental.Status);
        Assert.Equal($"{QuoteId}|{RentId}", rental.RentalId);
        var accept = handler.Requests.Single(r => r.Uri.AbsolutePath.EndsWith("/Accept", StringComparison.Ordinal));
        Assert.Equal($"https://rent8.test/vehicles/Quote/{QuoteId}/Rent/{RentId}/Accept?code={AcceptCode}", accept.Uri.ToString());
        Assert.DoesNotContain(handler.Requests, r => r.Uri.Host == "obcy.test");
    }

    [Theory]
    [InlineData("\"InProgress\"", RentalStatus.Pending)]
    [InlineData("\"Completed\"", RentalStatus.Confirmed)]
    [InlineData("\"Expired\"", RentalStatus.Rejected)]
    [InlineData("\"Rejected\"", RentalStatus.Rejected)]
    [InlineData("2", RentalStatus.Confirmed)]
    [InlineData("4", RentalStatus.Rejected)]
    public async Task GetRentalAsync_MapsProcessStatus(string status, RentalStatus expected)
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request)
            ? Token()
            : StubHttpHandler.Json(HttpStatusCode.OK, $$"""{"rentId":"{{RentId}}","quoteId":"{{QuoteId}}","status":{{status}}}"""));
        var client = Create(handler, "https://rent9.test");

        var rental = await client.GetRentalAsync($"{QuoteId}|{RentId}", CancellationToken.None);

        Assert.Equal(expected, rental!.Status);
        Assert.Equal(expected == RentalStatus.Rejected, rental.Reason is not null);
    }

    [Fact]
    public async Task GetRentalAsync_Provider404_ReturnsNull()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request) ? Token() : new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = Create(handler, "https://rent10.test");

        Assert.Null(await client.GetRentalAsync($"{QuoteId}|{RentId}", CancellationToken.None));
    }

    [Fact]
    public async Task RequestReturnAsync_Ok_CompletesRental()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request) ? Token() : new HttpResponseMessage(HttpStatusCode.OK));
        var client = Create(handler, "https://rent11.test");

        var rental = await client.RequestReturnAsync($"{QuoteId}|{RentId}", "jan@example.com", CancellationToken.None);

        Assert.Equal(RentalStatus.Completed, rental.Status);
        var call = handler.Requests.Single(r => r.Uri.Host == "rent11.test");
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal($"https://rent11.test/vehicles/Return/{RentId}", call.Uri.ToString());
    }

    [Fact]
    public async Task RequestReturnAsync_Provider409_ThrowsRejected()
    {
        var handler = new StubHttpHandler((request, _) => IsToken(request)
            ? Token()
            : StubHttpHandler.Json(HttpStatusCode.Conflict, """{"title":"Conflict","detail":"Rent already ended","status":409}"""));
        var client = Create(handler, "https://rent12.test");

        var ex = await Assert.ThrowsAsync<ProviderRejectedException>(() =>
            client.RequestReturnAsync($"{QuoteId}|{RentId}", "jan@example.com", CancellationToken.None));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("Rent already ended", ex.Message);
    }

    [Fact]
    public async Task Unauthorized_GetsNewTokenOnceThenFails()
    {
        var tokenCalls = 0;
        var handler = new StubHttpHandler((request, _) =>
        {
            if (IsToken(request))
            {
                tokenCalls++;
                return Token();
            }

            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });
        var client = Create(handler, "https://rent13.test");

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetCarsAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal(2, tokenCalls);
    }

    [Theory]
    [InlineData(100, 270, 3, true)]
    [InlineData(100, 95, 3, false)]
    [InlineData(100, 100, 2, false)]
    [InlineData(100, 180, 2, true)]
    public void IsTotalPrice_ComparesPeriodWithOneDay(int oneDay, int period, int days, bool expected)
    {
        Assert.Equal(expected, LecturerCarRentalClient.IsTotalPrice(oneDay, period, days));
    }

    [Theory]
    [InlineData("https://x.test/a/Accept?code=5a6b7c8d-1e2f-4a3b-8c4d-9e0f1a2b4444", "5a6b7c8d-1e2f-4a3b-8c4d-9e0f1a2b4444")]
    [InlineData("https://x.test/a/Accept?other=1&CODE=5a6b7c8d-1e2f-4a3b-8c4d-9e0f1a2b4444", "5a6b7c8d-1e2f-4a3b-8c4d-9e0f1a2b4444")]
    [InlineData("https://x.test/a/Accept?code=nie-guid", null)]
    [InlineData("https://x.test/a/Accept", null)]
    [InlineData(null, null)]
    public void ReadCode_TakesOnlyGuidFromLink(string? link, string? expected)
    {
        Assert.Equal(expected, LecturerCarRentalClient.ReadCode(link));
    }

    [Fact]
    public void AddConfiguredProviders_TypeLecturer_RegistersLecturerAdapter()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Providers:Lecturer:Type"] = "Lecturer",
            ["Providers:Lecturer:Code"] = "lecturer",
            ["Providers:Lecturer:Enabled"] = "true",
            ["Providers:Lecturer:DisplayName"] = "Wypożyczalnia prowadzącego",
            ["Providers:Lecturer:BaseUrl"] = "https://rent.test",
            ["Providers:Lecturer:Auth:Type"] = "OAuth2",
            ["Providers:Lecturer:Auth:TokenUrl"] = "https://login.test/connect/token",
            ["Providers:Lecturer:Auth:ClientId"] = "team",
            ["Providers:Lecturer:Auth:ClientSecret"] = "secret",
            ["Providers:OtherGroup:Type"] = "Lecturer",
            ["Providers:OtherGroup:Enabled"] = "true",
            ["Providers:OtherGroup:BaseUrl"] = "https://rent.test",
            ["Providers:OtherGroup:Auth:Type"] = "OAuth2"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddConfiguredProviders(configuration);
        using var provider = services.BuildServiceProvider();

        var providers = provider.GetServices<ICarRentalProvider>().OrderBy(p => p.Code).ToList();

        Assert.Equal(2, providers.Count);
        Assert.All(providers, p => Assert.IsType<LecturerCarRentalClient>(p));
        Assert.Equal("lecturer", providers[0].Code);
        Assert.Equal("Wypożyczalnia prowadzącego", providers[0].DisplayName);
        Assert.True(providers[0].IsEnabled);
        Assert.True(providers[0].IsConfigured);
        // Bez ClientId i ClientSecret adapter nie jest skonfigurowany, więc Broker go nie pyta
        Assert.False(providers[1].IsConfigured);
    }

    private static bool IsToken(HttpRequestMessage request) => request.RequestUri!.Host == "login.test";

    private static HttpResponseMessage Token() =>
        StubHttpHandler.Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}""");

    private static HttpResponseMessage Price(decimal price) =>
        StubHttpHandler.Json(HttpStatusCode.OK, $$"""
            {"price":{{price.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"currency":"PLN",
             "generatedAt":"2027-01-01T10:00:00Z","expiredAt":"2099-01-01T10:10:00Z","quotaId":"{{QuoteId}}"}
            """);

    /// <summary>Adapter z ustawień jak z App Settings. Każdy test ma własny adres, bo rodzaj ceny pamiętamy per adres.</summary>
    private static LecturerCarRentalClient Create(HttpMessageHandler handler, string baseUrl)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Providers:Lecturer:Type"] = "Lecturer",
            ["Providers:Lecturer:Code"] = "lecturer",
            ["Providers:Lecturer:Enabled"] = "true",
            ["Providers:Lecturer:BaseUrl"] = baseUrl,
            ["Providers:Lecturer:Auth:Type"] = "OAuth2",
            ["Providers:Lecturer:Auth:TokenUrl"] = "https://login.test/connect/token",
            ["Providers:Lecturer:Auth:ClientId"] = "team",
            ["Providers:Lecturer:Auth:ClientSecret"] = "secret",
            ["Providers:Lecturer:Auth:Scope"] = "rent.api"
        }).Build();
        var settings = configuration.GetSection("Providers:Lecturer").Get<GenericProviderOptions>()!;
        var tokens = new OAuthTokenCache(new HandlerHttpClientFactory(handler), TimeProvider.System, NullLogger<OAuthTokenCache>.Instance);
        return new LecturerCarRentalClient("Lecturer", settings, new HttpClient(handler), tokens, TimeProvider.System,
            NullLogger<LecturerCarRentalClient>.Instance);
    }
}
