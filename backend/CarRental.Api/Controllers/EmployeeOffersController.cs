using CarRental.Api.Auth;
using CarRental.Api.Contracts;
using CarRental.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.Api.Controllers;

/// <summary>Zapytania brokerów i oferty, które na nie wystawiliśmy. Wymaga tokena z rolą Employee.</summary>
[Route("api/v1/employee/offers")]
[Authorize(Policy = AuthConstants.EmployeePolicy)]
public sealed class EmployeeOffersController(EmployeeOfferService employeeOffers) : ApiControllerBase
{
    /// <summary>Oferty od najnowszej, ze stanem (Active, Expired, Rented) i stronicowaniem.</summary>
    [HttpGet]
    [ProducesResponseType<EmployeeOfferPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<EmployeeOfferPage>> List([FromQuery] EmployeeOfferQuery query, CancellationToken cancellationToken) =>
        Ok(await employeeOffers.ListAsync(query, cancellationToken));
}
