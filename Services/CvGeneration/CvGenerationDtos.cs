using HireMe.Data.Entities;
using HireMe.Services.Ai;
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

public record AiAssistProfileRequest(
    string RawCvText,
    string? DesiredStyleNotes = null,
    AiSlot ModelSlot = AiSlot.Heavy);

public record AiAssistProfileResponse(SpaceProfileData ProfileData, string AiStyleGuidance);

public record ProfileChatTurnDto(string Role, string Content);

public record AiChatEditProfileRequest(
    AiSlot ModelSlot,
    string Message,
    List<ProfileChatTurnDto>? History,
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    SpaceProfileData ProfileData,
    string AiStyleGuidance);

public record AiChatEditProfileResponse(
    string Reply,
    bool DidModifyData,
    List<string> ChangesSummary,
    string ModelUsed,
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    SpaceProfileData ProfileData,
    string AiStyleGuidance);
