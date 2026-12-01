namespace TicketFlow.Domain.Constants;

/// <summary>
/// The names of every role in the system, kept in one place so we never
/// mistype a role string (e.g. in [Authorize(Roles = Roles.Admin)]).
/// </summary>
public static class Roles
{
    /// <summary>Full control of the platform.</summary>
    public const string Admin = "Admin";

    /// <summary>Creates and manages events.</summary>
    public const string Organizer = "Organizer";

    /// <summary>Buys tickets and attends events. Every new user gets this role.</summary>
    public const string Attendee = "Attendee";

    /// <summary>Scans and validates tickets at the event entrance.</summary>
    public const string GateStaff = "GateStaff";

    /// <summary>All roles, handy for seeding.</summary>
    public static readonly IReadOnlyList<string> All = new[] { Admin, Organizer, Attendee, GateStaff };
}
