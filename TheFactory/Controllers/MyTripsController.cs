using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheFactory.Contracts;
using TheFactory.Services;

namespace TheFactory.Controllers;

/// <summary>Provides read-only past trips for the authenticated traveler.</summary>
[ApiController]
[Authorize]
[Route("api/me/trips")]
public sealed class MyTripsController(
    IPastTripService pastTripService,
    IScheduleSettingsService scheduleSettingsService) : ControllerBase
{
    /// <summary>Returns the authenticated traveler's past trips, or an admin-filtered history.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PastTripResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<PastTripResponse>>> GetPastTrips(
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] int? userId,
        [FromQuery] int? operatorId,
        [FromQuery] bool includeAll,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var authenticatedUserId) ||
            authenticatedUserId <= 0)
        {
            return Unauthorized();
        }

        if ((userId.HasValue && userId <= 0) || (operatorId.HasValue && operatorId <= 0))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid history filter",
                Detail = "User and operator filters must be positive IDs."
            });
        }

        if (includeAll && userId.HasValue)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Conflicting history filters",
                Detail = "Do not combine includeAll with a userId filter."
            });
        }

        var requiresAdminScope = includeAll || userId.HasValue || operatorId.HasValue;
        if (requiresAdminScope &&
            !await scheduleSettingsService.IsSystemAdminAsync(authenticatedUserId, cancellationToken))
        {
            return Forbid();
        }

        var today = DateTime.UtcNow.Date;
        var rangeStart = (fromDate ?? today.AddYears(-10)).Date;
        var rangeEnd = (toDate ?? today).Date;
        if (rangeStart > rangeEnd ||
            rangeEnd > today ||
            (rangeEnd - rangeStart).TotalDays > 3660)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid history date range",
                Detail = "Choose a range ending no later than today and spanning no more than ten years."
            });
        }

        var trips = await pastTripService.GetPastTripsAsync(
            userId ?? (includeAll || operatorId.HasValue ? null : authenticatedUserId),
            operatorId,
            rangeStart,
            rangeEnd,
            cancellationToken);
        return Ok(trips);
    }
}
