using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Common;
using TicketFlow.Application.Organizers;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.Infrastructure.Persistence;

namespace TicketFlow.Infrastructure.Organizers;

/// <summary>
/// Organizer application workflow. The status rules themselves (only Pending can
/// be approved/rejected) live in the OrganizerProfile entity; this service loads
/// data, calls those rules, grants the role and sends emails.
/// </summary>
public sealed class OrganizerService : IOrganizerService
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<OrganizerService> _logger;

    public OrganizerService(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        IEmailSender emailSender,
        ILogger<OrganizerService> logger)
    {
        _db = db;
        _userManager = userManager;
        _emailSender = emailSender;
        _logger = logger;
    }

    public async Task<Result<OrganizerRequestDto>> ApplyAsync(Guid userId, ApplyOrganizerRequest request, CancellationToken cancellationToken = default)
    {
        // Simple input validation (a validation library such as FluentValidation can replace this later).
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.OrgName) || request.OrgName.Trim().Length > 200)
        {
            errors.Add("Organization name is required (max 200 characters).");
        }
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Trim().Length > 30)
        {
            errors.Add("Phone is required (max 30 characters).");
        }
        if (errors.Count > 0)
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.Validation, errors);
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.NotFound, "User not found.");
        }

        // One application per user.
        if (await _db.OrganizerProfiles.AnyAsync(p => p.UserId == userId, cancellationToken))
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.Conflict, "You have already applied to become an organizer.");
        }

        var profile = new OrganizerProfile(userId, request.OrgName.Trim(), request.Phone.Trim(), DateTime.UtcNow);
        _db.OrganizerProfiles.Add(profile);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two simultaneous applications: the primary key stops the second one.
            return Result<OrganizerRequestDto>.Failure(ErrorType.Conflict, "You have already applied to become an organizer.");
        }

        return Result<OrganizerRequestDto>.Success(ToDto(profile, user));
    }

    public async Task<IReadOnlyList<OrganizerRequestDto>> ListAsync(OrganizerStatus? status, CancellationToken cancellationToken = default)
    {
        var query = _db.OrganizerProfiles.AsNoTracking().AsQueryable();
        if (status is not null)
        {
            query = query.Where(p => p.Status == status);
        }

        // Sort first (EF can translate that to SQL ORDER BY), then join with the
        // users table to show each applicant's email and name, then project to the DTO.
        return await query
            .OrderByDescending(p => p.CreatedAt)
            .Join(_db.Users, p => p.UserId, u => u.Id, (p, u) => new OrganizerRequestDto(
                p.UserId, u.Email!, u.FullName, p.OrgName, p.Phone, p.Status, p.CreatedAt, p.ReviewedAt, p.RejectionReason))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<OrganizerRequestDto>> ApproveAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var profile = await _db.OrganizerProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (profile is null || user is null)
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.NotFound, "Organizer request not found.");
        }

        // Domain rule: throws InvalidStateException (-> 409) if it is not Pending.
        profile.Approve(DateTime.UtcNow);

        // Grant the Organizer role. AddToRoleAsync also saves the DbContext,
        // so the profile's new status is stored in the same SaveChanges.
        if (!await _userManager.IsInRoleAsync(user, Roles.Organizer))
        {
            var added = await _userManager.AddToRoleAsync(user, Roles.Organizer);
            if (!added.Succeeded)
            {
                return Result<OrganizerRequestDto>.Failure(ErrorType.Validation, added.Errors.Select(e => e.Description));
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        await TrySendEmailAsync(user, "Your organizer request was approved",
            $"<p>Hi {WebUtility.HtmlEncode(user.FullName)},</p>" +
            $"<p>Good news! Your request to organize events as <b>{WebUtility.HtmlEncode(profile.OrgName)}</b> was approved.</p>" +
            "<p>Log in again (or refresh your session) to start creating events.</p>",
            cancellationToken);

        return Result<OrganizerRequestDto>.Success(ToDto(profile, user));
    }

    public async Task<Result<OrganizerRequestDto>> RejectAsync(Guid userId, RejectOrganizerRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.Validation, "A reason is required (max 500 characters).");
        }

        var profile = await _db.OrganizerProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (profile is null || user is null)
        {
            return Result<OrganizerRequestDto>.Failure(ErrorType.NotFound, "Organizer request not found.");
        }

        // Domain rule: throws InvalidStateException (-> 409) if it is not Pending.
        profile.Reject(request.Reason, DateTime.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        await TrySendEmailAsync(user, "Your organizer request was not approved",
            $"<p>Hi {WebUtility.HtmlEncode(user.FullName)},</p>" +
            "<p>Unfortunately your organizer request was not approved.</p>" +
            $"<p>Reason: {WebUtility.HtmlEncode(profile.RejectionReason)}</p>",
            cancellationToken);

        return Result<OrganizerRequestDto>.Success(ToDto(profile, user));
    }

    /// <summary>Sends an email but never fails the request if the mail server is down.</summary>
    private async Task TrySendEmailAsync(ApplicationUser user, string subject, string html, CancellationToken cancellationToken)
    {
        try
        {
            await _emailSender.SendAsync(user.Email!, subject, html, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send '{Subject}' email to user {UserId}", subject, user.Id);
        }
    }

    private static OrganizerRequestDto ToDto(OrganizerProfile p, ApplicationUser u) =>
        new(p.UserId, u.Email!, u.FullName, p.OrgName, p.Phone, p.Status, p.CreatedAt, p.ReviewedAt, p.RejectionReason);
}
