using System.Net;
using System.Net.Http.Json;
using CarRental.Api.Contracts;

namespace CarRental.Api.Tests;

/// <summary>Zapytania i oferty wystawione przez naszą wypożyczalnię, widok dla pracownika.</summary>
public class EmployeeOffersTests
{
    private const string Url = "/api/v1/employee/offers";

    private static async Task<EmployeeOfferPage> GetPageAsync(HttpClient employee, string query = "") =>
        (await employee.GetFromJsonAsync<EmployeeOfferPage>(Url + query, CarRentalApiFactory.Json))!;

    [Fact]
    public async Task List_WithBrokerKeyOnly_Returns401()
    {
        await using var factory = new CarRentalApiFactory();

        var response = await factory.CreateBrokerClient().GetAsync(Url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task List_LoggedInWithoutEmployeeRole_Returns403()
    {
        await using var factory = new CarRentalApiFactory();

        var response = await factory.CreateEmployeeClient(roles: "Customer").GetAsync(Url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task List_Employee_SeesOffersOfAllBrokersNewestFirst()
    {
        await using var factory = new CarRentalApiFactory();
        var first = await TestApi.CreateOfferAsync(factory.CreateBrokerClient());
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await TestApi.CreateOfferAsync(
            factory.CreateBrokerClient(CarRentalApiFactory.OtherBrokerKey), TestApi.OfferBody(carId: 2, age: 25, licenseYears: 3));

        var page = await GetPageAsync(factory.CreateEmployeeClient());

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(new[] { second.OfferId, first.OfferId }, page.Items.Select(o => o.OfferId));
        var newest = page.Items[0];
        Assert.Equal("OtherGroupBroker", newest.BrokerName);
        Assert.Equal(25, newest.DriverAge);
        Assert.Equal(3, newest.LicenseYears);
        Assert.Equal(second.TotalPrice, newest.TotalPrice);
        Assert.Equal(OfferState.Active, newest.State);
        Assert.Equal("Toyota Corolla (2022)", page.Items[1].Car);
    }

    [Fact]
    public async Task List_FilterByState_SplitsActiveExpiredAndRented()
    {
        await using var factory = new CarRentalApiFactory();
        var broker = factory.CreateBrokerClient();
        var employee = factory.CreateEmployeeClient();

        var rented = await TestApi.CreateOfferAsync(broker);
        var rental = await TestApi.CreateRentalAsync(broker, rented.OfferId);
        var expired = await TestApi.CreateOfferAsync(broker, TestApi.OfferBody(carId: 2));
        factory.Clock.Advance(TimeSpan.FromHours(1));
        var active = await TestApi.CreateOfferAsync(broker, TestApi.OfferBody(carId: 3));

        var activeItem = Assert.Single((await GetPageAsync(employee, "?state=Active")).Items);
        var expiredItem = Assert.Single((await GetPageAsync(employee, "?state=Expired")).Items);
        var rentedItem = Assert.Single((await GetPageAsync(employee, "?state=Rented")).Items);

        Assert.Equal(active.OfferId, activeItem.OfferId);
        Assert.Null(activeItem.RentalId);
        Assert.Equal(expired.OfferId, expiredItem.OfferId);
        Assert.Equal(OfferState.Expired, expiredItem.State);
        Assert.Equal(rented.OfferId, rentedItem.OfferId);
        Assert.Equal(rental.RentalId, rentedItem.RentalId);
    }

    [Fact]
    public async Task List_SecondPage_ReturnsRestOfOffers()
    {
        await using var factory = new CarRentalApiFactory();
        var broker = factory.CreateBrokerClient();
        for (var carId = 1; carId <= 3; carId++)
        {
            await TestApi.CreateOfferAsync(broker, TestApi.OfferBody(carId: carId));
        }

        var page = await GetPageAsync(factory.CreateEmployeeClient(), "?page=2&pageSize=2");

        Assert.Single(page.Items);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=51")]
    [InlineData("?state=Nieznany")]
    public async Task List_WrongQuery_Returns400(string query)
    {
        await using var factory = new CarRentalApiFactory();

        var response = await factory.CreateEmployeeClient().GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
