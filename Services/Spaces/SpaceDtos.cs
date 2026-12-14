using System.Text.Json.Serialization;

namespace HireMe.Services.Spaces;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpaceAccessLevel
{
    None,
    Mod,
    Owner,
    Op
}

public record SpaceSummaryDto(
    Guid Id,
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    string ForwardingAddress,
    Guid OwnerUserId,
    string OwnerUsername,
    int ModCount,
    SpaceAccessLevel CurrentUserRole,
    bool CanManageAccess,
    bool CanDelete,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record SpaceDetailDto(
    Guid Id,
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    string InboundAliasToken,
    string ForwardingAddress,
    Guid OwnerUserId,
    string OwnerUsername,
    int ModCount,
    SpaceAccessLevel CurrentUserRole,
    bool CanManageAccess,
    bool CanDelete,
    SpaceProfileData ProfileData,
    string AiStyleGuidance,
    bool HasPhoto,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record SpaceMemberDto(
    Guid UserId,
    string Username,
    string Email,
    string Role,
    DateTime AddedAt);

public record SpaceAccessDto(
    Guid SpaceId,
    string SpaceName,
    SpaceMemberDto Owner,
    List<SpaceMemberDto> Mods,
    bool CanManageAccess);

public record CreateSpaceRequest(
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    string? Headline,
    string? AiStyleGuidance);

public record UpdateSpaceDataRequest(
    string Name,
    string FullName,
    string? Description,
    string ContactEmail,
    SpaceProfileData ProfileData,
    string AiStyleGuidance);

public record AddSpaceModRequest(string UsernameOrEmail);
