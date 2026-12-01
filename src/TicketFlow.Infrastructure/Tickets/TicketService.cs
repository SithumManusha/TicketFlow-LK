using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Tickets;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Tickets;

/// <summary>Reads the current user's tickets and draws their QR codes.</summary>
public sealed class TicketService : ITicketService
{
    private readonly AppDbContext _db;
    private readonly IQrCodeRenderer _renderer;

    public TicketService(AppDbContext db, IQrCodeRenderer renderer)
    {
        _db = db;
        _renderer = renderer;
    }

    public async Task<IReadOnlyList<TicketDto>> ListMineAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // One SQL query joining tickets + events + ticket_types, straight into DTOs.
        var query =
            from t in _db.Tickets.AsNoTracking()
            where t.UserId == userId
            join e in _db.Events on t.EventId equals e.Id
            join tt in _db.TicketTypes on t.TicketTypeId equals tt.Id
            orderby e.StartsAt, t.IssuedAt
            select new TicketDto(t.Id, t.OrderId, t.EventId, e.Title, e.StartsAt, e.EndsAt,
                e.Venue, e.City, tt.Name, t.Status, t.IssuedAt, t.UsedAt);

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<Result<byte[]>> GetQrPngAsync(Guid userId, Guid ticketId, CancellationToken cancellationToken = default)
    {
        // Filter by owner: someone else's ticket is "not found" (404), never shown.
        var code = await _db.Tickets
            .Where(t => t.Id == ticketId && t.UserId == userId)
            .Select(t => t.Code)
            .SingleOrDefaultAsync(cancellationToken);

        return code is null
            ? Result<byte[]>.Failure(ErrorType.NotFound, "Ticket not found.")
            : Result<byte[]>.Success(_renderer.RenderPng(code));
    }
}
