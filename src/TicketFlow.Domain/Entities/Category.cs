namespace TicketFlow.Domain.Entities;

/// <summary>
/// A category groups events together (for example "Music" or "Sports").
/// Domain entities are plain C# classes: they know nothing about the database.
/// </summary>
public class Category
{
    /// <summary>Primary key. PostgreSQL generates it automatically.</summary>
    public int Id { get; set; }

    /// <summary>Display name of the category. Must be unique.</summary>
    public string Name { get; set; } = string.Empty;
}
