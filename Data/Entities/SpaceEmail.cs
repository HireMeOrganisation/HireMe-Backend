using System.ComponentModel.DataAnnotations;

namespace HireMe.Data.Entities;

/// <summary>
/// Represents an incoming email routed to a <see cref="Space"/> via its forwarding alias
/// or ContactEmail fallback, optionally linked to a <see cref="CvApplication"/>.
/// </summary>
public class SpaceEmail : IRepositable
{
    public Guid Id { get; set; }

    public Guid SpaceId { get; set; }

    public Space Space { get; set; } = null!;

    public Guid? CvApplicationId { get; set; }

    public CvApplication? CvApplication { get; set; }

    [MaxLength(512)]
    public string ExternalMessageId { get; set; } = string.Empty;

    [MaxLength(256)]
    public string FromAddress { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? FromName { get; set; }

    [MaxLength(512)]
    public string ToAddress { get; set; } = string.Empty;

    [MaxLength(512)]
    public string? MatchedRecipient { get; set; }

    [MaxLength(512)]
    public string Subject { get; set; } = string.Empty;

    public string BodyText { get; set; } = string.Empty;

    public string? BodyHtml { get; set; }

    public bool IsRead { get; set; }

    public DateTime ReceivedAt { get; set; }

    public DateTime ImportedAt { get; set; }
}
