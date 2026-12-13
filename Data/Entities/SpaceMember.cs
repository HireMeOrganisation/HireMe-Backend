using System.Text.Json.Serialization;

namespace HireMe.Data.Entities;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpaceMemberRole
{
    Mod
}

/// <summary>
/// Represents a user who has been granted moderator access to a <see cref="Space"/>.
/// </summary>
public class SpaceMember : IRepositable
{
    public Guid Id { get; set; }

    public Guid SpaceId { get; set; }

    public Space Space { get; set; } = null!;

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public SpaceMemberRole Role { get; set; } = SpaceMemberRole.Mod;

    public Guid AddedByUserId { get; set; }

    public DateTime AddedAt { get; set; }
}
