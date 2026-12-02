using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Promotions;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Promo codes for an organizer's own event. Buyers use a code by sending
/// "promoCode" with POST /api/orders. Another organizer's event answers 404.
/// </summary>
[ApiController]
[Route("api/organizer/events/{eventId:guid}/promo-codes")]
[Authorize(Roles = Roles.Organizer)]
public class PromoCodesController : ControllerBase
{
    private readonly IPromoCodeService _promoCodes;

    public PromoCodesController(IPromoCodeService promoCodes) => _promoCodes = promoCodes;

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PromoCodeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(Guid eventId, CancellationToken cancellationToken)
    {
        var result = await _promoCodes.ListAsync(User.GetUserId(), eventId, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(PromoCodeDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(Guid eventId, PromoCodeRequest request, CancellationToken cancellationToken)
    {
        var result = await _promoCodes.CreateAsync(User.GetUserId(), eventId, request, cancellationToken);
        return result.Succeeded
            ? CreatedAtAction(nameof(List), new { eventId }, result.Value)
            : this.Failure(result);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(PromoCodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid eventId, Guid id, PromoCodeRequest request, CancellationToken cancellationToken)
    {
        var result = await _promoCodes.UpdateAsync(User.GetUserId(), eventId, id, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid eventId, Guid id, CancellationToken cancellationToken)
    {
        var result = await _promoCodes.DeleteAsync(User.GetUserId(), eventId, id, cancellationToken);
        return result.Succeeded ? NoContent() : this.Failure(result);
    }
}
