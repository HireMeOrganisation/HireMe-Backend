namespace HireMe.Services.Mailbox;

public record SpaceEmailSummaryDto(
    Guid Id,
    Guid SpaceId,
    Guid? CvApplicationId,
    string? LinkedEmployerName,
    string? LinkedJobTitle,
    string FromAddress,
    string? FromName,
    string ToAddress,
    string Subject,
    string Snippet,
    bool IsRead,
    DateTime ReceivedAt);

public record SpaceEmailDetailDto(
    Guid Id,
    Guid SpaceId,
    Guid? CvApplicationId,
    string? LinkedEmployerName,
    string? LinkedJobTitle,
    string FromAddress,
    string? FromName,
    string ToAddress,
    string? MatchedRecipient,
    string Subject,
    string BodyText,
    string? BodyHtml,
    bool IsRead,
    DateTime ReceivedAt,
    DateTime ImportedAt);

public record SpaceMailboxListResponse(
    List<SpaceEmailSummaryDto> Emails,
    int UnreadCount,
    string ForwardingAddress,
    string ContactEmail,
    bool ImapEnabled);

public record SyncMailboxResultDto(
    bool Enabled,
    int ScannedMessages,
    int ImportedCount,
    string Message);

public record SetEmailReadRequest(bool IsRead);

public record LinkEmailApplicationRequest(Guid? CvApplicationId);
