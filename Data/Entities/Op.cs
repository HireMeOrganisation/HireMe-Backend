namespace HireMe.Data.Entities;

/// <summary>
/// Represents an operator of the application, which is a user with elevated privileges.
/// </summary>
public class Op : IRepositable
{
    /// <summary>
    /// Gets or sets the unique identifier for this entity.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the related user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the navigation reference to the related <see cref="User"/>.
    /// </summary>
    public User User { get; set; } = null!;
}