using System.ComponentModel.DataAnnotations;

namespace HireMe.Data.Entities;

/// <summary>
/// Represents a Space (a person / candidate profile) with its CV data, AI styling guidance,
/// mailbox forwarding routing metadata, owner, and moderators.
/// </summary>
public class Space : IRepositable
{
    public Guid Id { get; set; }

    /// <summary>
    /// Display name of the space (e.g. "Alex — Backend Roles").
    /// </summary>
    [MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Full name of the person represented by this space.
    /// </summary>
    [MaxLength(128)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(512)]
    public string? Description { get; set; }

    public Guid OwnerUserId { get; set; }

    public User Owner { get; set; } = null!;

    /// <summary>
    /// Contact email associated with this person/profile (used on CVs and as fallback routing for forwarded emails).
    /// Intentionally separate from <see cref="User.Email"/>.
    /// </summary>
    [MaxLength(256)]
    public string ContactEmail { get; set; } = string.Empty;

    /// <summary>
    /// Unique short token used to build this space's dedicated plus-alias forwarding address.
    /// </summary>
    [MaxLength(64)]
    public string InboundAliasToken { get; set; } = string.Empty;

    /// <summary>
    /// JSON-serialized structured profile data (headline, summary, experience, education, skills, projects, etc.).
    /// </summary>
    public string ProfileDataJson { get; set; } = "{}";

    /// <summary>
    /// Reusable guidance telling the Heavy/Workhorse AI models how CVs for this space should look and read.
    /// </summary>
    public string AiStyleGuidance { get; set; } = string.Empty;

    /// <summary>
    /// Optional candidate portrait photo embedded into generated CVs.
    /// </summary>
    public byte[]? PhotoBytes { get; set; }

    [MaxLength(64)]
    public string? PhotoContentType { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public ICollection<SpaceMember> Members { get; set; } = new List<SpaceMember>();
}
