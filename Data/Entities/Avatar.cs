namespace HireMe.Data.Entities;

/// <summary>
/// Represents an avatar associated with a user in the application.
/// </summary>
public class Avatar : IRepositable
{
    /// <summary>
    /// Gets or sets the unique identifier for this entity.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the image data for the avatar.
    /// </summary>
    public byte[] ImageData { get; set; } = [];

    /// <summary>
    /// Gets or sets the identifier of the related user.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the navigation reference to the related <see cref="User"/>.
    /// </summary>
    public User User { get; set; } = null!;
}