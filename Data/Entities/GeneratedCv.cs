using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HireMe.Data.Entities;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GeneratedCvStatus
{
    Pending,
    FetchingJob,
    Planning,
    Generating,
    RenderingPdf,
    Completed,
    Failed
}

/// <summary>
/// Represents one version of an AI-generated tailored CV for a specific <see cref="CvApplication"/>.
/// Tracks the two-tier AI workflow (Heavy model blueprint -> Workhorse model HTML -> Playwright PDF).
/// </summary>
public class GeneratedCv : IRepositable
{
    public Guid Id { get; set; }

    public Guid CvApplicationId { get; set; }

    public CvApplication CvApplication { get; set; } = null!;

    public int Version { get; set; }

    public GeneratedCvStatus Status { get; set; } = GeneratedCvStatus.Pending;

    [MaxLength(128)]
    public string? HangfireJobId { get; set; }

    public string? CustomInstructions { get; set; }

    public string? ScrapedJobText { get; set; }

    public string? HeavyBlueprintJson { get; set; }

    public string? RenderedHtml { get; set; }

    public byte[]? PdfBytes { get; set; }

    [MaxLength(160)]
    public string? HeavyModelUsed { get; set; }

    [MaxLength(160)]
    public string? WorkhorseModelUsed { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? CompletedAt { get; set; }
}
