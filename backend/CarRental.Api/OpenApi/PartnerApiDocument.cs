using CarRental.Api.Controllers;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace CarRental.Api.OpenApi;

/// <summary>
/// Opis OpenAPI dla brokerów innych grup (/swagger/partner/swagger.json).
/// Ma tylko operacje, które działają z kluczem x-api-key. Panelu pracownika tu nie ma.
/// </summary>
public static class PartnerApiDocument
{
    public const string Name = "partner";

    /// <summary>Dokument v1 ma wszystko, dokument partner wszystko poza panelem pracownika.</summary>
    public static bool Includes(string documentName, ApiDescription description) =>
        documentName != Name || !IsEmployeePanel(ControllerOf(description));

    /// <summary>
    /// Nazwa metody w kontrolerze, a dla panelu pracownika z nazwą kontrolera na początku (np. EmployeeRentalsList),
    /// żeby nazwy się nie powtarzały.
    /// </summary>
    public static string? OperationId(ApiDescription description)
    {
        var action = ControllerOf(description);
        if (action is null)
        {
            return null;
        }

        return IsEmployeePanel(action) ? $"{action.ControllerName}{action.ActionName}" : action.ActionName;
    }

    private static bool IsEmployeePanel(ControllerActionDescriptor? action) =>
        action?.ControllerTypeInfo == typeof(EmployeeRentalsController)
        || action?.ControllerTypeInfo == typeof(EmployeeOffersController);

    private static ControllerActionDescriptor? ControllerOf(ApiDescription description) =>
        description.ActionDescriptor as ControllerActionDescriptor;
}
