using System.Text.Json;
using CarRental.Api.OpenApi;

namespace CarRental.Api.Tests;

/// <summary>Opis API dla innych grup. Z niego generuje się klienta, więc pilnujemy nazw i tego, co jest w środku.</summary>
public class PartnerApiDocumentTests
{
    [Fact]
    public async Task PartnerDocument_HasOnlyBrokerOperations()
    {
        var operations = await GetOperationsAsync(PartnerApiDocument.Name);

        Assert.Equal(
            ["CreateOffer", "CreateRental", "GetCar", "GetCars", "GetRental", "RequestReturn"],
            operations.Select(o => o.Id).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(operations, o => o.Path.Contains("employee", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FullDocument_OperationIdsAreUnique()
    {
        var operations = await GetOperationsAsync("v1");

        Assert.Contains(operations, o => o.Path.Contains("employee", StringComparison.OrdinalIgnoreCase));
        Assert.All(operations, o => Assert.False(string.IsNullOrWhiteSpace(o.Id)));
        Assert.Equal(operations.Count, operations.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task PartnerDocument_HasServerAddressAndApiKeyScheme()
    {
        await using var factory = CreateFactory();
        using var document = await GetDocumentAsync(factory, PartnerApiDocument.Name);

        var server = document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString();
        Assert.StartsWith("http", server, StringComparison.Ordinal);

        var scheme = document.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
        Assert.Equal("x-api-key", scheme.GetProperty("name").GetString());
    }

    private static CarRentalApiFactory CreateFactory()
    {
        var factory = new CarRentalApiFactory();
        factory.Settings["Swagger:Enabled"] = "true";
        return factory;
    }

    private static async Task<JsonDocument> GetDocumentAsync(CarRentalApiFactory factory, string name)
    {
        var json = await factory.CreateClient().GetStringAsync($"/swagger/{name}/swagger.json");
        return JsonDocument.Parse(json);
    }

    private static async Task<List<(string Path, string? Id)>> GetOperationsAsync(string name)
    {
        await using var factory = CreateFactory();
        using var document = await GetDocumentAsync(factory, name);

        return document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject()
                .Select(operation => (
                    path.Name,
                    operation.Value.TryGetProperty("operationId", out var id) ? id.GetString() : null)))
            .ToList();
    }
}
