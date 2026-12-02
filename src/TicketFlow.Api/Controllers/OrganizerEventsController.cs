using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using TicketFlow.Application.Common;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Api.Contracts;
using TicketFlow.Api.Extensions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Application.Events;
using TicketFlow.Domain.Constants;

namespace TicketFlow.Api.Controllers;

/// <summary>
/// Event management for organizers. Only users with the Organizer role get in
/// (others: 401 without a token, 403 with a non-organizer token).
///
/// Ownership: an organizer can only see/change THEIR OWN events. If they ask
/// for another organizer's event we answer 404 Not Found rather than 403 Forbidden,
/// because 403 would confirm "this event id exists, it's just not yours" and leak
/// information (e.g. drafts that are not public yet).
/// </summary>
[ApiController]
[Route("api/organizer")]
[Authorize(Roles = Roles.Organizer)]
public class OrganizerEventsController : ControllerBase
{
    private readonly IOrganizerEventService _events;
    private readonly ICheckInService _checkIns;
    private readonly IOrganizerReportService _reports;

    public OrganizerEventsController(IOrganizerEventService events, ICheckInService checkIns, IOrganizerReportService reports)
    {
        _events = events;
        _checkIns = checkIns;
        _reports = reports;
    }

    /// <summary>Sales dashboard: totals, per ticket type, and sales per day (last 30 days, Sri Lanka time).</summary>
    [HttpGet("events/{id:guid}/stats")]
    [ProducesResponseType(typeof(EventStatsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Stats(Guid id, CancellationToken cancellationToken)
    {
        var result = await _reports.GetStatsAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Ticket holders, searchable by name/email, one page at a time.</summary>
    [HttpGet("events/{id:guid}/attendees")]
    [ProducesResponseType(typeof(PagedResult<AttendeeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Attendees(Guid id, [FromQuery] AttendeeQuery query, CancellationToken cancellationToken)
    {
        var result = await _reports.GetAttendeesAsync(User.GetUserId(), id, query, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>
    /// All ticket holders as a CSV file (opens in Excel). The file is STREAMED: rows are
    /// written to the response as they come out of the database, never all in memory.
    /// </summary>
    [HttpGet("events/{id:guid}/attendees.csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AttendeesCsv(Guid id, CancellationToken cancellationToken)
    {
        var export = await _reports.GetAttendeeExportAsync(User.GetUserId(), id, cancellationToken);
        if (!export.Succeeded)
        {
            return this.Failure(export);
        }

        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{export.Value!.FileName}\"";

        // UTF-8 "BOM" (3 bytes) first: without it Excel guesses the wrong encoding and
        // Sinhala/Tamil names turn into garbage characters.
        await Response.Body.WriteAsync(Encoding.UTF8.GetPreamble(), cancellationToken);

        await using var writer = new StreamWriter(Response.Body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        await writer.WriteAsync(Csv.Row("Holder name", "Email", "Ticket type", "Order id", "Ticket id", "Paid at (Sri Lanka time)", "Checked in at (Sri Lanka time)"));

        await foreach (var a in export.Value.Rows.WithCancellation(cancellationToken))
        {
            await writer.WriteAsync(Csv.Row(a.HolderName, a.Email, a.TicketType, a.OrderId.ToString(), a.TicketId.ToString(),
                FormatSriLanka(a.PaidAt), FormatSriLanka(a.CheckedInAt)));
        }

        await writer.FlushAsync(cancellationToken);
        return new EmptyResult(); // we already wrote the whole response
    }

    private static string FormatSriLanka(DateTime? utc) =>
        utc is null ? string.Empty : (utc.Value + SalesSeries.SriLankaOffset).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>How many people have been checked in so far (and how many tickets exist).</summary>
    [HttpGet("events/{id:guid}/checkins/count")]
    [ProducesResponseType(typeof(CheckInCountDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CheckInCount(Guid id, CancellationToken cancellationToken)
    {
        var result = await _checkIns.GetCountForOrganizerAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>All of my events (any status), soonest first.</summary>
    [HttpGet("events")]
    [ProducesResponseType(typeof(IReadOnlyList<EventSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMine(CancellationToken cancellationToken) =>
        Ok(await _events.ListMineAsync(User.GetUserId(), cancellationToken));

    /// <summary>One of my events, with its ticket types.</summary>
    [HttpGet("events/{id:guid}")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _events.GetMineAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Create a new event (status Draft).</summary>
    /// <response code="201">Created. The Location header points to GET /api/organizer/events/{id}.</response>
    /// <response code="400">Validation errors per field.</response>
    [HttpPost("events")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(CreateEventRequest request, CancellationToken cancellationToken)
    {
        var result = await _events.CreateAsync(User.GetUserId(), request, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        // 201 + Location header, the REST way to say "created, find it here".
        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>Edit an event's details (not allowed once cancelled).</summary>
    [HttpPut("events/{id:guid}")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, UpdateEventRequest request, CancellationToken cancellationToken)
    {
        var result = await _events.UpdateAsync(User.GetUserId(), id, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Publish a Draft (needs at least one ticket type and a future start time).</summary>
    /// <response code="409">Rule broken: not a Draft, no ticket types, or already started.</response>
    [HttpPost("events/{id:guid}/publish")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Publish(Guid id, CancellationToken cancellationToken)
    {
        var result = await _events.PublishAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Cancel an event.</summary>
    [HttpPost("events/{id:guid}/cancel")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await _events.CancelAsync(User.GetUserId(), id, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Add a ticket type to an event (name must be unique within the event).</summary>
    [HttpPost("events/{id:guid}/ticket-types")]
    [ProducesResponseType(typeof(TicketTypeDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddTicketType(Guid id, TicketTypeRequest request, CancellationToken cancellationToken)
    {
        var result = await _events.AddTicketTypeAsync(User.GetUserId(), id, request, cancellationToken);
        if (!result.Succeeded)
        {
            return this.Failure(result);
        }

        return CreatedAtAction(nameof(GetById), new { id }, result.Value);
    }

    /// <summary>Edit a ticket type. Capacity can't go below tickets already sold + held.</summary>
    [HttpPut("ticket-types/{id:guid}")]
    [ProducesResponseType(typeof(TicketTypeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateTicketType(Guid id, TicketTypeRequest request, CancellationToken cancellationToken)
    {
        var result = await _events.UpdateTicketTypeAsync(User.GetUserId(), id, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Upload or replace the event's cover image (JPG/PNG/WebP, max 2 MB).</summary>
    /// <response code="200">Saved; ImageUrl in the response points to the file.</response>
    /// <response code="400">Missing, too large, wrong extension, or not really an image.</response>
    [HttpPost("events/{id:guid}/image")]
    [Consumes("multipart/form-data")]
    // Hard cap on the whole request so nobody can stream gigabytes at us. The real
    // 2 MB rule is checked in the service and answered with a friendly 400.
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadImage(Guid id, [FromForm] EventImageUploadRequest request, CancellationToken cancellationToken)
    {
        await using var stream = request.File.OpenReadStream();
        var result = await _events.SetImageAsync(User.GetUserId(), id, stream,
            request.File.FileName, request.File.Length, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }

    /// <summary>Assign a registered user as gate staff for this event (gives them the GateStaff role). Safe to repeat.</summary>
    [HttpPost("events/{id:guid}/staff")]
    [ProducesResponseType(typeof(EventStaffDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignStaff(Guid id, AssignStaffRequest request, CancellationToken cancellationToken)
    {
        var result = await _events.AssignStaffAsync(User.GetUserId(), id, request, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : this.Failure(result);
    }
}
