using FluentValidation;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;

namespace TicketFlow.Application.CheckIns;

// =====================================================================================
// OFFLINE GATE SCANNER (see docs/offline-scanner.md)
//
// Venues often have bad signal. A scanner downloads a "manifest" for its event while
// online, then checks tickets against it with no connection and uploads its scans later.
//
// WHY THE HMAC SIGNING KEY NEVER LEAVES THE SERVER: with the key, anyone could MAKE
// valid tickets. Scanner phones get lost, stolen, or have their storage copied. So the
// manifest contains only SHA-256 hashes of the existing ticket codes. A hash lets the
// device RECOGNISE a code it is shown, but you can't turn a hash back into a code
// (and the codes contain a 256-bit signature, so they can't be guessed either).
// A leaked manifest exposes ticket counts, ticket type names and initials, nothing more.
// =====================================================================================

/// <summary>One ticket in the offline manifest.</summary>
/// <param name="CodeHash">Lower-case hex SHA-256 of the exact QR text (UTF-8).</param>
/// <param name="HolderInitials">E.g. "S.M." so staff can sanity-check without full names on the device.</param>
public sealed record ManifestTicketDto(string CodeHash, string TicketType, string HolderInitials, TicketStatus Status);

/// <summary>Everything an offline scanner needs for one event.</summary>
/// <param name="Version">Changes whenever any ticket in the list changes (also sent as the ETag).</param>
public sealed record CheckInManifestDto(Guid EventId, string Version, DateTime GeneratedAt, IReadOnlyList<ManifestTicketDto> Tickets);

/// <summary>One scan made while offline.</summary>
/// <param name="ScannedAt">When the device scanned it (device clock, UTC).</param>
/// <param name="DeviceId">The scanner's own random id (stays the same on that device).</param>
public sealed record OfflineScanDto(string QrPayload, DateTime ScannedAt, string DeviceId);

/// <summary>Body of POST /api/checkin/sync.</summary>
public sealed record CheckInSyncRequest(Guid EventId, IReadOnlyList<OfflineScanDto> Items);

/// <summary>What happened to one uploaded scan.</summary>
public enum SyncResult
{
    /// <summary>Recorded as the ticket's check-in.</summary>
    Accepted,

    /// <summary>This exact scan was uploaded before (safe to retry uploads).</summary>
    AlreadySynced,

    /// <summary>The ticket was ALSO scanned elsewhere: two people may have got in on one ticket.</summary>
    Conflict,

    /// <summary>Not a valid ticket for this event (forged, unknown, wrong event, cancelled, transferred).</summary>
    Rejected
}

/// <param name="Index">Position of the scan in the uploaded list.</param>
/// <param name="OtherScannedAt">For Conflict: the other scan's time.</param>
/// <param name="OtherDeviceId">For Conflict: the other scanner (null = an online gate).</param>
/// <param name="ThisScanWon">For Conflict: true if this scan was earlier and is now the official one.</param>
public sealed record SyncItemResultDto(
    int Index,
    SyncResult Result,
    string Message,
    string? TicketType,
    string? HolderName,
    DateTime? OtherScannedAt,
    string? OtherDeviceId,
    bool? ThisScanWon);

public sealed record CheckInSyncResponse(int Accepted, int AlreadySynced, int Conflicts, int Rejected, IReadOnlyList<SyncItemResultDto> Items);

/// <summary>Offline scanning: download the manifest, upload the scans.</summary>
public interface IOfflineCheckInService
{
    /// <summary>The manifest for an event this user may scan (NotFound otherwise).</summary>
    Task<Result<CheckInManifestDto>> GetManifestAsync(Guid userId, bool isAdmin, Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Applies uploaded offline scans. First scan (earliest ScannedAt) wins; the rest are reported as conflicts.</summary>
    Task<Result<CheckInSyncResponse>> SyncAsync(Guid userId, bool isAdmin, CheckInSyncRequest request, CancellationToken cancellationToken = default);
}

public sealed class CheckInSyncRequestValidator : AbstractValidator<CheckInSyncRequest>
{
    /// <summary>Most scans in one upload (a scanner uploads in chunks).</summary>
    public const int MaxItems = 500;

    public CheckInSyncRequestValidator()
    {
        RuleFor(r => r.EventId).NotEmpty();
        RuleFor(r => r.Items).NotNull().Must(i => i.Count is > 0 and <= MaxItems)
            .WithMessage($"Send between 1 and {MaxItems} scans at a time.");
        RuleForEach(r => r.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.QrPayload).NotEmpty().MaximumLength(500);
            item.RuleFor(i => i.DeviceId).NotEmpty().MaximumLength(CheckIn.MaxDeviceIdLength);
            item.RuleFor(i => i.ScannedAt).NotEmpty();
        });
    }
}
