using Microsoft.EntityFrameworkCore;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.CheckIns;

/// <summary>Who may scan tickets for an event: admins (any event), its organizer, or staff assigned to it.</summary>
internal static class ScanPermissions
{
    public static async Task<bool> CanScanAsync(AppDbContext db, Guid userId, bool isAdmin, Guid eventId, CancellationToken cancellationToken)
    {
        if (isAdmin)
        {
            return await db.Events.AnyAsync(e => e.Id == eventId, cancellationToken);
        }

        return await db.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == userId, cancellationToken)
            || await db.EventStaff.AnyAsync(s => s.EventId == eventId && s.UserId == userId, cancellationToken);
    }
}
