using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Events;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Events;

/// <summary>
/// Organizer-side event management. Pattern used in every method:
///   1. validate the request (FluentValidation) -> 400 with field errors
///   2. load the event, filtered by OrganizerId -> 404 if not yours
///   3. call a domain method (rules live in Event/TicketType; rule breaks -> 409)
///   4. SaveChanges and return a DTO
/// </summary>
public sealed class OrganizerEventService : IOrganizerEventService
{
    private const string EventNotFound = "Event not found.";

    /// <summary>Largest allowed cover image: 2 MB.</summary>
    private const long MaxImageBytes = 2 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IFileStorage _fileStorage;
    private readonly IValidator<CreateEventRequest> _createValidator;
    private readonly IValidator<UpdateEventRequest> _updateValidator;
    private readonly IValidator<TicketTypeRequest> _ticketTypeValidator;
    private readonly IValidator<AssignStaffRequest> _staffValidator;

    public OrganizerEventService(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        IFileStorage fileStorage,
        IValidator<CreateEventRequest> createValidator,
        IValidator<UpdateEventRequest> updateValidator,
        IValidator<TicketTypeRequest> ticketTypeValidator,
        IValidator<AssignStaffRequest> staffValidator)
    {
        _db = db;
        _userManager = userManager;
        _fileStorage = fileStorage;
        _createValidator = createValidator;
        _updateValidator = updateValidator;
        _ticketTypeValidator = ticketTypeValidator;
        _staffValidator = staffValidator;
    }

    public async Task<IReadOnlyList<EventSummaryDto>> ListMineAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _db.Events
            .AsNoTracking()
            .Where(e => e.OrganizerId == organizerId)
            .OrderBy(e => e.StartsAt)
            .ProjectToSummary(_db)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<EventDetailDto>> GetMineAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default)
    {
        var evt = await LoadOwnedEventAsync(organizerId, eventId, cancellationToken);
        return evt is null
            ? Result<EventDetailDto>.Failure(ErrorType.NotFound, EventNotFound)
            : Result<EventDetailDto>.Success(await ToDetailAsync(evt, cancellationToken));
    }

    public async Task<Result<EventDetailDto>> CreateAsync(Guid organizerId, CreateEventRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<EventDetailDto>.Invalid(validation);
        }

        if (!await CategoryExistsAsync(request.CategoryId, cancellationToken))
        {
            return Result<EventDetailDto>.FieldError(nameof(request.CategoryId), "Category does not exist.");
        }

        var evt = Event.Create(organizerId, request.CategoryId, request.Title, request.Description,
            request.City, request.Venue, request.StartsAt, request.EndsAt, DateTime.UtcNow);

        _db.Events.Add(evt);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<EventDetailDto>.Success(await ToDetailAsync(evt, cancellationToken));
    }

    public async Task<Result<EventDetailDto>> UpdateAsync(Guid organizerId, Guid eventId, UpdateEventRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _updateValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<EventDetailDto>.Invalid(validation);
        }

        var evt = await LoadOwnedEventAsync(organizerId, eventId, cancellationToken);
        if (evt is null)
        {
            return Result<EventDetailDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        if (!await CategoryExistsAsync(request.CategoryId, cancellationToken))
        {
            return Result<EventDetailDto>.FieldError(nameof(request.CategoryId), "Category does not exist.");
        }

        evt.UpdateDetails(request.CategoryId, request.Title, request.Description,
            request.City, request.Venue, request.StartsAt, request.EndsAt, DateTime.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<EventDetailDto>.Success(await ToDetailAsync(evt, cancellationToken));
    }

    public Task<Result<EventDetailDto>> PublishAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default) =>
        ChangeEventAsync(organizerId, eventId, evt => evt.Publish(DateTime.UtcNow), cancellationToken);

    public Task<Result<EventDetailDto>> CancelAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken = default) =>
        ChangeEventAsync(organizerId, eventId, evt => evt.Cancel(DateTime.UtcNow), cancellationToken);

    public async Task<Result<TicketTypeDto>> AddTicketTypeAsync(Guid organizerId, Guid eventId, TicketTypeRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _ticketTypeValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<TicketTypeDto>.Invalid(validation);
        }

        var evt = await LoadOwnedEventAsync(organizerId, eventId, cancellationToken);
        if (evt is null)
        {
            return Result<TicketTypeDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        // Domain rules: not cancelled, unique name (throws InvalidStateException -> 409).
        var ticketType = evt.AddTicketType(request.Name, request.PriceLkr, request.Capacity, DateTime.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<TicketTypeDto>.Success(ticketType.ToDto());
    }

    public async Task<Result<TicketTypeDto>> UpdateTicketTypeAsync(Guid organizerId, Guid ticketTypeId, TicketTypeRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _ticketTypeValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<TicketTypeDto>.Invalid(validation);
        }

        // Find the event that owns this ticket type AND belongs to this organizer.
        var evt = await _db.Events
            .Include(e => e.TicketTypes)
            .SingleOrDefaultAsync(e => e.OrganizerId == organizerId && e.TicketTypes.Any(t => t.Id == ticketTypeId), cancellationToken);
        if (evt is null)
        {
            return Result<TicketTypeDto>.Failure(ErrorType.NotFound, "Ticket type not found.");
        }

        // Domain rules: unique name, capacity >= sold + held (throws -> 409).
        var ticketType = evt.UpdateTicketType(ticketTypeId, request.Name, request.PriceLkr, request.Capacity, DateTime.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<TicketTypeDto>.Success(ticketType.ToDto());
    }

    public async Task<Result<EventDetailDto>> SetImageAsync(Guid organizerId, Guid eventId, Stream content, string fileName, long length, CancellationToken cancellationToken = default)
    {
        const string field = "File";

        // 1. Cheap checks first: size and file-name extension.
        if (length <= 0)
        {
            return Result<EventDetailDto>.FieldError(field, "The file is empty.");
        }
        if (length > MaxImageBytes)
        {
            return Result<EventDetailDto>.FieldError(field, "The image must be 2 MB or smaller.");
        }
        if (!ImageSignature.AllowedExtensions.Contains(Path.GetExtension(fileName)))
        {
            return Result<EventDetailDto>.FieldError(field, "Only .jpg, .jpeg, .png and .webp files are allowed.");
        }

        var evt = await LoadOwnedEventAsync(organizerId, eventId, cancellationToken);
        if (evt is null)
        {
            return Result<EventDetailDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        // 2. Copy into memory (it's at most 2 MB) so we can inspect the first bytes
        //    and then save the whole thing.
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > MaxImageBytes)
        {
            return Result<EventDetailDto>.FieldError(field, "The image must be 2 MB or smaller.");
        }

        // 3. The real check: what do the bytes say the file is?
        // (A byte[] copy, because Span variables aren't allowed inside async methods in C# 12.)
        var header = buffer.GetBuffer()[..(int)Math.Min(buffer.Length, ImageSignature.HeaderLength)];
        var realExtension = ImageSignature.DetectExtension(header);
        if (realExtension is null)
        {
            return Result<EventDetailDto>.FieldError(field, "The file is not a valid JPG, PNG or WebP image.");
        }

        // 4. Save under a random name (never trust/reuse the uploaded name: it could
        //    contain "../" or clash with another file). Use the extension we detected.
        buffer.Position = 0;
        var newUrl = await _fileStorage.SaveAsync(buffer, "events", $"{Guid.NewGuid():N}{realExtension}", cancellationToken);

        var oldUrl = evt.ImageUrl;
        try
        {
            evt.SetImage(newUrl, DateTime.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Database update failed: remove the file we just wrote so it isn't orphaned.
            await _fileStorage.DeleteAsync(newUrl, CancellationToken.None);
            throw;
        }

        // 5. Only now that the event points to the new image, delete the old file.
        if (!string.IsNullOrEmpty(oldUrl))
        {
            await _fileStorage.DeleteAsync(oldUrl, CancellationToken.None);
        }

        return Result<EventDetailDto>.Success(await ToDetailAsync(evt, cancellationToken));
    }

    public async Task<Result<EventStaffDto>> AssignStaffAsync(Guid organizerId, Guid eventId, AssignStaffRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await _staffValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return Result<EventStaffDto>.Invalid(validation);
        }

        var ownsEvent = await _db.Events.AnyAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);
        if (!ownsEvent)
        {
            return Result<EventStaffDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        var user = await _userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return Result<EventStaffDto>.Failure(ErrorType.NotFound, "No user with that email. Ask them to register first.");
        }

        // Give the GateStaff role if they don't have it yet.
        var roleGranted = false;
        if (!await _userManager.IsInRoleAsync(user, Roles.GateStaff))
        {
            var added = await _userManager.AddToRoleAsync(user, Roles.GateStaff);
            if (!added.Succeeded)
            {
                return Result<EventStaffDto>.Failure(ErrorType.Validation, added.Errors.Select(e => e.Description));
            }
            roleGranted = true;
        }

        // Idempotent: assigning the same person twice is fine, it just does nothing the second time.
        var alreadyAssigned = await _db.EventStaff.AnyAsync(s => s.EventId == eventId && s.UserId == user.Id, cancellationToken);
        if (!alreadyAssigned)
        {
            _db.EventStaff.Add(new EventStaff(eventId, user.Id, DateTime.UtcNow));
            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result<EventStaffDto>.Success(new EventStaffDto(eventId, user.Id, user.Email!, roleGranted, alreadyAssigned));
    }

    // ------------------------------------------------------------- helpers

    /// <summary>
    /// Loads an event with its ticket types, but ONLY if it belongs to this organizer.
    /// Returning null for "exists but isn't yours" lets callers answer 404 instead of 403,
    /// so organizers can't probe which event ids exist.
    /// </summary>
    private Task<Event?> LoadOwnedEventAsync(Guid organizerId, Guid eventId, CancellationToken cancellationToken) =>
        _db.Events
            .Include(e => e.TicketTypes)
            .SingleOrDefaultAsync(e => e.Id == eventId && e.OrganizerId == organizerId, cancellationToken);

    private async Task<Result<EventDetailDto>> ChangeEventAsync(Guid organizerId, Guid eventId, Action<Event> change, CancellationToken cancellationToken)
    {
        var evt = await LoadOwnedEventAsync(organizerId, eventId, cancellationToken);
        if (evt is null)
        {
            return Result<EventDetailDto>.Failure(ErrorType.NotFound, EventNotFound);
        }

        change(evt); // may throw InvalidStateException -> 409
        await _db.SaveChangesAsync(cancellationToken);
        return Result<EventDetailDto>.Success(await ToDetailAsync(evt, cancellationToken));
    }

    private Task<bool> CategoryExistsAsync(int categoryId, CancellationToken cancellationToken) =>
        _db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken);

    private async Task<EventDetailDto> ToDetailAsync(Event evt, CancellationToken cancellationToken)
    {
        var categoryName = await _db.Categories
            .Where(c => c.Id == evt.CategoryId)
            .Select(c => c.Name)
            .SingleAsync(cancellationToken);
        return evt.ToDetailDto(categoryName);
    }
}
