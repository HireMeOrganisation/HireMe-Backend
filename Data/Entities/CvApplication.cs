using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HireMe.Data.Entities;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CvApplicationStatus
{
    Draft,
    Ready,
    Applied,
    Interviewing,
    Offer,
    Rejected,
    Ghosted,
    Archived
}

/// <summary>
/// Tracks a single job application for a <see cref="Space"/>, including employer details,
/// optional job posting URL, pipeline status, and notes used to generate tailored CVs.
/// </summary>
public class CvApplication : IRepositable
{
    public Guid Id { get; set; }

    public Guid SpaceId { get; set; }

    public Space Space { get; set; } = null!;

    [MaxLength(160)]
    public string EmployerName { get; set; } = string.Empty;

    [MaxLength(160)]
    public string JobTitle { get; set; } = string.Empty;

    [MaxLength(512)]
    public string? JobUrl { get; set; }

    [MaxLength(160)]
    public string? Location { get; set; }

    [MaxLength(128)]
    public string? SalaryRange { get; set; }

    [MaxLength(160)]
    public string? ContactPerson { get; set; }

    [MaxLength(256)]
    public string? ContactEmail { get; set; }

    public string JobDescription { get; set; } = string.Empty;

    public string EmployerNotes { get; set; } = string.Empty;

    public CvApplicationStatus Status { get; set; } = CvApplicationStatus.Draft;

    public DateTime? AppliedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
