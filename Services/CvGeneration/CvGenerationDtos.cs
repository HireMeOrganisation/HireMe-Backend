using HireMe.Data.Entities;
using HireMe.Services.Spaces;

namespace HireMe.Services.CvGeneration;

public record GeneratedCvSummaryDto(
    Guid Id,
    Guid CvApplicationId,
    int Version,
    GeneratedCvStatus Status,
    string? HangfireJobId,
    string? CustomInstructions,
    string? HeavyModelUsed,
    string? WorkhorseModelUsed,
    bool HasHtml,
    bool HasPdf,
    string? ErrorMessage,
    DateTime CreatedAt,
    DateTime? CompletedAt);

public record GeneratedCvDetailDto(
    Guid Id,
    Guid CvApplicationId,
    int Version,
    GeneratedCvStatus Status,
    string? HangfireJobId,
    string? CustomInstructions,
    string? HeavyModelUsed,
    string? WorkhorseModelUsed,
    bool HasHtml,
    bool HasPdf,
    string? HeavyBlueprintJson,
    string? RenderedHtml,
    string? ErrorMessage,
    DateTime CreatedAt,
    DateTime? CompletedAt);

public record EnqueueCvGenerationRequest(string? CustomInstructions = null);

public record AiAssistProfileRequest(string RawCvText, string? DesiredStyleNotes = null);

public record AiAssistProfileResponse(SpaceProfileData ProfileData, string AiStyleGuidance);
