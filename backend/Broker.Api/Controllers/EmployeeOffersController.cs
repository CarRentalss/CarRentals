using Broker.Api.Auth;
using Broker.Api.Contracts;
using Broker.Api.Providers.OurCarRental;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Broker.Api.Controllers;

/// <summary>Zapytania i oferty naszej wypożyczalni w panelu pracownika. Broker sprawdza rolę i przekazuje wywołanie do Car Rental API.</summary>
[Route("api/v1/employee/offers")]
[Authorize(Policy = AuthSetup.EmployeePolicy)]
public sealed class EmployeeOffersController(OurEmployeeClient employeeClient) : ApiControllerBase
{
    /// <summary>Oferty od najnowszej, opcjonalnie po stanie (Active = ważne, Expired = wygasłe, Rented = wynajęte).</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<EmployeeOfferListItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<PagedResult<EmployeeOfferListItem>>> List(
        [FromQuery] EmployeeOfferQuery query, CancellationToken cancellationToken)
    {
        var result = await employeeClient.ListOffersAsync(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : ErrorResult(result.Error);
    }
}
