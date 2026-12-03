using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.CheckIns;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Observability;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.CheckIns;

/// <summary>
/// Offline gate scanning, server side: builds the hash manifest and applies uploaded scans.
///
/// RULES FOR UPLOADED SCANS
///  - Every scan is checked like an online one (signature, event, ticket status).
///  - Uploading the same scan again (same device + same time) changes nothing:
///    "AlreadySynced". So a scanner can safely retry after a timeout.
///  - FIRST SCAN WINS: if a ticket was scanned twice (two offline gates, or an offline
///    gate and an online one), the EARLIEST scan becomes the official check-in, whatever
///    order the uploads arrive in. The other scan is reported back as a Conflict so the
///    staff can see that two people may have entered on one ticket.
/// </summary>
public sealed class OfflineCheckInService : IOfflineCheckInService
{
    private readonly AppDbContext _db;
    private readonly IQrSigner _signer;
    private readonly IValidator<CheckInSyncRequest> _validator;
    private readonly IRealtimeNotifier _realtime;
    private readonly ILogger<OfflineCheckInService> _logger;

    public OfflineCheckInService(
        AppDbContext db,
        IQrSigner signer,
        IValidator<CheckInSyncRequest> validator,
        IRealtimeNotifier realtime,
        ILogger<OfflineCheckInService> logger)
    {
        _db = db;
        _signer = signer;
        _validator = validator;
        _realtime = realtime;
        _logger = logger;
    }

    // ===================================================================== manifest

    public async Task<Result<CheckInManifestDto>> GetManifestAsync(Guid userId, bool isAdmin, Guid eventId, CancellationToken cancellationToken = default)
    {
        if (!await ScanPermissions.CanScanAsync(_db, userId, isAdmin, eventId, cancellationToken))
        {
            return Result<CheckInManifestDto>.Failure(ErrorType.NotFound, "Event not found.");
        }

        var rows = await (
            from t in _db.Tickets.AsNoTracking()
            join tt in _db.TicketTypes on t.TicketTypeId equals tt.Id
            join u in _db.Users on t.UserId equals u.Id
            where t.EventId == eventId
            orderby t.Id
            select new { t.Code, TicketType = tt.Name, u.FullName, t.Status }).ToListAsync(cancellationToken);

        var tickets = rows
            .Select(r => new ManifestTicketDto(Sha256Hex(r.Code), r.TicketType, Initials(r.FullName), r.Status))
            .ToList();

        // The version is a hash of the CONTENT, so it only changes when a ticket does.
        // The controller sends it as the ETag: an unchanged manifest costs a 304 and no body.
        var version = Sha256Hex(string.Join('\n', tickets.Select(t => $"{t.CodeHash}|{t.Status}|{t.TicketType}|{t.HolderInitials}")));

        return Result<CheckInManifestDto>.Success(new CheckInManifestDto(eventId, version, DateTime.UtcNow, tickets));
    }

    /// <summary>Lower-case hex SHA-256 of the UTF-8 text (the browser computes the same with crypto.subtle).</summary>
    public static string Sha256Hex(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>"Sithum Manusha" -> "S.M." (at most 3 letters).</summary>
    public static string Initials(string? fullName) =>
        string.Concat((fullName ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(3)
            .Select(part => char.ToUpperInvariant(part[0]) + "."));

    // ===================================================================== sync

    public async Task<Result<CheckInSyncResponse>> SyncAsync(Guid userId, bool isAdmin, CheckInSyncRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<CheckInSyncResponse>.Invalid(validation);
        }

        if (!await ScanPermissions.CanScanAsync(_db, userId, isAdmin, request.EventId, cancellationToken))
        {
            return Result<CheckInSyncResponse>.Failure(ErrorType.NotFound, "Event not found.");
        }

        var results = new List<SyncItemResultDto>(request.Items.Count);
        for (var i = 0; i < request.Items.Count; i++)
        {
            var item = await SyncOneAsync(userId, request.EventId, i, request.Items[i], cancellationToken);
            results.Add(item);
            TicketFlowMetrics.CheckIns.Add(1,
                TicketFlowMetrics.Tag("result", item.Result.ToString()),
                TicketFlowMetrics.Tag("mode", "offline-sync"));
            _db.ChangeTracker.Clear(); // each scan is its own small transaction
        }

        if (results.Any(r => r.Result is SyncResult.Accepted))
        {
            var count = await _db.CheckIns.CountAsync(c => c.EventId == request.EventId, cancellationToken);
            await _realtime.CheckInCountChangedAsync(request.EventId, count, cancellationToken);
        }

        var conflicts = results.Count(r => r.Result == SyncResult.Conflict);
        if (conflicts > 0)
        {
            _logger.LogWarning("Offline sync for event {EventId}: {Conflicts} ticket(s) were scanned more than once", request.EventId, conflicts);
        }

        return Result<CheckInSyncResponse>.Success(new CheckInSyncResponse(
            results.Count(r => r.Result == SyncResult.Accepted),
            results.Count(r => r.Result == SyncResult.AlreadySynced),
            conflicts,
            results.Count(r => r.Result == SyncResult.Rejected),
            results));
    }

    private async Task<SyncItemResultDto> SyncOneAsync(Guid staffUserId, Guid eventId, int index, OfflineScanDto scan, CancellationToken cancellationToken)
    {
        SyncItemResultDto Rejected(string message, string? type = null, string? holder = null) =>
            new(index, SyncResult.Rejected, message, type, holder, null, null, null);

        if (!_signer.TryVerify(scan.QrPayload.Trim(), out var ticketId))
        {
            return Rejected("This is not a valid TicketFlow ticket.");
        }

        // The device's clock: never accept a scan "from the future".
        var now = DateTime.UtcNow;
        var scannedAt = scan.ScannedAt.ToUniversalTime();
        if (scannedAt > now)
        {
            scannedAt = now;
        }

        var ticket = await _db.Tickets.SingleOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return Rejected("Ticket not found.");
        }

        var details = await (
            from tt in _db.TicketTypes
            join u in _db.Users on ticket.UserId equals u.Id
            where tt.Id == ticket.TicketTypeId
            select new { TicketType = tt.Name, Holder = u.FullName }).SingleAsync(cancellationToken);

        if (ticket.EventId != eventId)
        {
            return Rejected("This ticket is for a different event.", details.TicketType, details.Holder);
        }

        if (ticket.Status is TicketStatus.Cancelled or TicketStatus.Transferred)
        {
            return Rejected(ticket.Status == TicketStatus.Transferred ? "Ticket was transferred" : "This ticket has been cancelled.", details.TicketType, details.Holder);
        }

        // Up to two tries: if another gate inserts the check-in between our read and our
        // insert, the unique index rejects ours and we handle it as "already scanned".
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var existing = await _db.CheckIns.SingleOrDefaultAsync(c => c.TicketId == ticket.Id, cancellationToken);
            if (existing is null)
            {
                _db.CheckIns.Add(new CheckIn(ticket.Id, eventId, staffUserId, scannedAt, scan.DeviceId));
                ticket.MarkUsed(scannedAt);
                try
                {
                    await _db.SaveChangesAsync(cancellationToken);
                    return new SyncItemResultDto(index, SyncResult.Accepted, "Checked in.", details.TicketType, details.Holder, null, null, null);
                }
                catch (DbUpdateException ex) when (CheckInService.IsDuplicateCheckIn(ex))
                {
                    _db.ChangeTracker.Clear();
                    ticket = await _db.Tickets.SingleAsync(t => t.Id == ticketId, cancellationToken);
                    continue;
                }
            }

            // The same scan uploaded again (a retry): nothing to do.
            if (existing.DeviceId == scan.DeviceId && Math.Abs((existing.ScannedAt - scannedAt).TotalMilliseconds) < 1)
            {
                return new SyncItemResultDto(index, SyncResult.AlreadySynced, "Already uploaded.", details.TicketType, details.Holder, null, null, null);
            }

            var otherAt = existing.ScannedAt;
            var otherDevice = existing.DeviceId;
            var thisWon = scannedAt < existing.ScannedAt;
            if (thisWon)
            {
                // First scan wins: this one happened earlier, so it becomes the official check-in.
                existing.ReplaceWithEarlierScan(staffUserId, scannedAt, scan.DeviceId);
                ticket.MoveUsedAtEarlier(scannedAt);
                await _db.SaveChangesAsync(cancellationToken);
            }

            return new SyncItemResultDto(index, SyncResult.Conflict,
                thisWon
                    ? $"Also scanned later at {otherAt:HH:mm:ss} UTC by another gate. This earlier scan counts."
                    : $"Already scanned at {otherAt:HH:mm:ss} UTC by another gate.",
                details.TicketType, details.Holder, otherAt, otherDevice, thisWon);
        }

        return Rejected("Too many scanners at once, please sync again.", details.TicketType, details.Holder);
    }
}
