using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Public event catalogue: anyone can browse published events, no login needed.
/// </summary>
[ApiController]
[Route("api/events")]
public class EventsController : ControllerBase
{
    private readonly IEventCatalogService _catalog;

    public EventsController(IEventCatalogService catalog)
    {
        _catalog = catalog;
    }

    /// <summary>
    /// Search upcoming published events, e.g. ?search=jazz&amp;city=Colombo&amp;categoryId=1&amp;page=1&amp;pageSize=12.
    /// Results are ordered by start time.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<EventSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] EventSearchQuery query, CancellationToken cancellationToken) =>
        Ok(await _catalog.SearchAsync(query, cancellationToken));

    /// <summary>One published event with its ticket types and seats left.</summary>
    /// <response code="404">Unknown id, or the event is not published.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _catalog.GetPublishedAsync(id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }
}
