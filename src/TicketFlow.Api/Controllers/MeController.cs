using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Bookings;
using TicketFlow.Application.Tickets;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// "My stuff": the logged-in user's orders and tickets. The user id always comes
/// from the access token, never from the URL, so nobody can ask for someone else's.
/// </summary>
[ApiController]
[Route("api/me")]
[Authorize]
public class MeController : ControllerBase
{
    private readonly ITicketService _tickets;
    private readonly IBookingService _bookings;

    public MeController(ITicketService tickets, IBookingService bookings)
    {
        _tickets = tickets;
        _bookings = bookings;
    }

    /// <summary>My tickets (event title, date, venue, ticket type, status).</summary>
    [HttpGet("tickets")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Tickets(CancellationToken cancellationToken) =>
        Ok(await _tickets.ListMineAsync(User.GetUserId(), cancellationToken));

    /// <summary>The QR code of one of my tickets, as a PNG image to show at the gate.</summary>
    /// <response code="200">image/png</response>
    /// <response code="404">Not my ticket / doesn't exist.</response>
    [HttpGet("tickets/{id:guid}/qr")]
    [Produces("image/png")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TicketQr(Guid id, CancellationToken cancellationToken)
    {
        var result = await _tickets.GetQrPngAsync(User.GetUserId(), id, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        // The QR code IS the ticket: don't let browsers or proxies keep a copy.
        Response.Headers.CacheControl = "no-store";
        return File(result.Value!, "image/png");
    }

    /// <summary>My orders, newest first.</summary>
    [HttpGet("orders")]
    [ProducesResponseType(typeof(IReadOnlyList<OrderDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Orders(CancellationToken cancellationToken) =>
        Ok(await _bookings.ListMineAsync(User.GetUserId(), cancellationToken));

    /// <summary>
    /// Give one of my tickets to another registered (confirmed) user by email.
    /// The old QR stops working; the recipient gets a new ticket and both get an email.
    /// </summary>
    /// <response code="200">Transferred.</response>
    /// <response code="404">Not my ticket, or no confirmed account with that email.</response>
    /// <response code="409">Already used/transferred, transferred twice already, or the event started.</response>
    [HttpPost("tickets/{id:guid}/transfer")]
    [ProducesResponseType(typeof(TransferResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> TransferTicket(Guid id, TransferTicketRequest request, CancellationToken cancellationToken)
    {
        var result = await _tickets.TransferAsync(User.GetUserId(), id, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }
}