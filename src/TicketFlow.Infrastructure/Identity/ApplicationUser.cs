using Microsoft.AspNetCore.Identity;

namespace TicketFlow.Infrastructure.Identity;

/// <summary>
/// Our user account. IdentityUser already has Email, PasswordHash, UserName,
/// lockout fields, etc.; we add the extra columns TicketFlow needs.
/// &lt;Guid&gt; means the primary key is a Guid instead of the default string.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>The person's display name (required, max 150 chars; see AppDbContext).</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>When the account was created, always stored in UTC.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
