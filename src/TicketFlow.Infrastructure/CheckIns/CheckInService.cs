using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Observability;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.CheckIns;

/// <summary>
/// Gate check-in. The order of checks matters:
///  1. Verify the QR signature FIRST. Forged or garbage codes are rejected without
///     touching the database at all (cheap, and nothing to learn for an attacker).
///  2. Is this person allowed to scan for THIS event? (assigned staff / organizer / admin)
///  3. Load the ticket: right event? not cancelled? not already used?
///  4. Insert a check_ins row and mark the ticket used, in ONE transaction.
///     check_ins.TicketId is UNIQUE: if two gates scan the same ticket at the same
///     moment, the database lets exactly one insert succeed. The loser gets
///     "AlreadyUsed" instead of a second "Valid".
/// </summary>
public sealed class CheckInService : ICheckInService
{
    private readonly AppDbContext _db;
    private readonly IQrSigner _signer;
    private readonly IRealtimeNotifier _realtime;
    private readonly ILogger<CheckInService> _logger;

    public CheckInService(AppDbContext db, IQrSigner signer, IRealtimeNotifier realtime, ILogger<CheckInService> logger)
    {
        _db = db;
        _signer = signer;
        _realtime = realtime;
        _logger = logger;
    }

    public async Task<CheckInResponse> CheckInAsync(Guid staffUserId, bool isAdmin, CheckInRequest request, CancellationToken cancellationToken = default)
    {
        var response = await CheckInCoreAsync(staffUserId, isAdmin, request, cancellationToken);

        // Metric for the dashboard: how many scans, split by result (Valid, AlreadyUsed, ...).
        TicketFlowMetrics.CheckIns.Add(1,
            TicketFlowMetrics.Tag("result", response.Result.ToString()),
            TicketFlowMetrics.Tag("mode", "online"));
        return response;
    }

    private async Task<CheckInResponse> CheckInCoreAsync(Guid staffUserId, bool isAdmin, CheckInRequest request, CancellationToken cancellationToken)
    {
        // 1. Signature check: no database work for fakes.
        if (!_signer.TryVerify(request.QrPayload?.Trim(), out var ticketId))
        {
            return new CheckInResponse(CheckInResult.Invalid, "This is not a valid TicketFlow ticket.", null, null, null);
        }

        // 2. Permission for the event this gate is scanning.
        if (!await ScanPermissions.CanScanAsync(_db, staffUserId, isAdmin, request.EventId, cancellationToken))
        {
            return new CheckInResponse(CheckInResult.NotAllowed, "You are not assigned to scan tickets for this event.", null, null, null);
        }

        // 3. The ticket itself (tracked: we may mark it used).
        var ticket = await _db.Tickets.SingleOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            // Correctly signed but unknown here (e.g. from another environment).
            return new CheckInResponse(CheckInResult.Invalid, "Ticket not found.", null, null, null);
        }

        var details = await (
            from tt in _db.TicketTypes
            join u in _db.Users on ticket.UserId equals u.Id
            where tt.Id == ticket.TicketTypeId
            select new { TicketType = tt.Name, Holder = u.FullName }).SingleAsync(cancellationToken);

        if (ticket.EventId != request.EventId)
        {
            return new CheckInResponse(CheckInResult.WrongEvent, "This ticket is for a different event.", details.TicketType, details.Holder, null);
        }

        // The old QR of a ticket that was given to someone else (they have a new code).
        if (ticket.Status == TicketStatus.Transferred)
        {
            return new CheckInResponse(CheckInResult.Invalid, "Ticket was transferred", details.TicketType, details.Holder, null);
        }

        if (ticket.Status == TicketStatus.Cancelled)
        {
            return new CheckInResponse(CheckInResult.Invalid, "This ticket has been cancelled.", details.TicketType, details.Holder, null);
        }

        if (ticket.Status == TicketStatus.Used)
        {
            return AlreadyUsed(details.TicketType, details.Holder, ticket.UsedAt);
        }

        // 4. Record the check-in and mark the ticket used together.
        var now = DateTime.UtcNow;
        _db.CheckIns.Add(new CheckIn(ticket.Id, ticket.EventId, staffUserId, now));
        ticket.MarkUsed(now);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsDuplicateCheckIn(ex))
        {
            // Another gate won the race a moment ago. Report when THEY scanned it.
            _db.ChangeTracker.Clear();
            var firstScan = await _db.CheckIns.Where(c => c.TicketId == ticket.Id).Select(c => (DateTime?)c.ScannedAt).SingleOrDefaultAsync(cancellationToken);
            return AlreadyUsed(details.TicketType, details.Holder, firstScan);
        }

        _logger.LogInformation("Ticket {TicketId} checked in for event {EventId} by {StaffId}", ticket.Id, ticket.EventId, staffUserId);

        // Live counter on the organizer's dashboard (Day 19). Failing to notify must not
        // undo a successful check-in, so errors are only logged inside the notifier.
        var count = await _db.CheckIns.CountAsync(c => c.EventId == ticket.EventId, cancellationToken);
        await _realtime.CheckInCountChangedAsync(ticket.EventId, count, cancellationToken);

        return new CheckInResponse(CheckInResult.Valid, "Welcome! Ticket accepted.", details.TicketType, details.Holder, now);
    }

    public async Task<Result<CheckInCountDto>> GetCountForOrganizerAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default)
    {
        var owns = await _db.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);
        if (!owns)
        {
            return Result<CheckInCountDto>.Failure(ErrorType.NotFound, "Event not found.");
        }

        var checkedIn = await _db.CheckIns.CountAsync(c => c.EventId == eventId, cancellationToken);
        var issued = await _db.Tickets.CountAsync(t => t.EventId == eventId && t.Status != TicketStatus.Cancelled, cancellationToken);
        return Result<CheckInCountDto>.Success(new CheckInCountDto(eventId, checkedIn, issued));
    }

    public async Task<IReadOnlyList<ScannableEventDto>> ListScannableEventsAsync(Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        // Include events that started up to a day ago (doors open while the event runs).
        var from = DateTime.UtcNow.AddDays(-1);
        var events = _db.Events.AsNoTracking().Where(e => e.Status == EventStatus.Published && e.EndsAt >= from);

        if (!isAdmin)
        {
            events = events.Where(e =>
                e.OrganizerId == userId || _db.EventStaff.Any(s => s.EventId == e.Id && s.UserId == userId));
        }

        return await events
            .OrderBy(e => e.StartsAt)
            .Select(e => new ScannableEventDto(e.Id, e.Title, e.StartsAt, e.Venue, e.City))
            .ToListAsync(cancellationToken);
    }

    // ------------------------------------------------------------------ helpers

    internal static bool IsDuplicateCheckIn(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException ||
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static CheckInResponse AlreadyUsed(string ticketType, string holder, DateTime? usedAt) =>
        new(CheckInResult.AlreadyUsed,
            usedAt is null ? "This ticket was already used." : $"This ticket was already used at {usedAt:HH:mm} UTC.",
            ticketType, holder, usedAt);
}
