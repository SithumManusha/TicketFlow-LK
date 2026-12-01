using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Bookings;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Buying tickets, step 1: reserve seats (they are held for 10 minutes while you pay).
/// Any logged-in user can buy. You can only see and cancel your own orders.
/// </summary>
[ApiController]
[Route("api/orders")]
[Authorize]
public class OrdersController : ControllerBase
{
    private readonly IBookingService _bookings;

    public OrdersController(IBookingService bookings)
    {
        _bookings = bookings;
    }

    /// <summary>Reserve tickets. Prices are taken from the server, not from the request.</summary>
    /// <response code="201">Seats held; the order is Pending until ExpiresAt.</response>
    /// <response code="400">Invalid items (empty, quantity out of range, more than 10, duplicates, mixed events).</response>
    /// <response code="404">Ticket type or event not found (or the event isn't published).</response>
    /// <response code="409">Sold out, already have a pending order for this event, event started, or too busy.</response>
    [HttpPost]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reserve(ReserveRequest request, CancellationToken cancellationToken)
    {
        var result = await _bookings.ReserveAsync(User.GetUserId(), request, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>One of my orders.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _bookings.GetAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Cancel a pending order; its seats go back on sale.</summary>
    /// <response code="204">Cancelled.</response>
    /// <response code="404">Not your order / doesn't exist.</response>
    /// <response code="409">The order isn't Pending any more.</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await _bookings.CancelAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? NoContent() : this.Failure(result);
    }
}
