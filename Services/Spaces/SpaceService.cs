using System.Security.Cryptography;
using System.Text.Json;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Services.Spaces;

/// <summary>
/// Manages Spaces (person profiles), structured CV profile data, and Owner/Mod/Op access control.
/// </summary>
[Service]
[Autowire]
public partial class SpaceService
{
    private static readonly JsonSerializerOptions ProfileJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly IAppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SpaceService> _logger;

    public SpaceService(IAppDbContext dbContext, IConfiguration configuration, ILogger<SpaceService> logger)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<SpaceAccessLevel> GetAccessLevelAsync(Guid spaceId, Guid userId, bool isOp)
    {
        var space = await _dbContext.Spaces
            .AsNoTracking()
            .Select(s => new { s.Id, s.OwnerUserId })
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return SpaceAccessLevel.None;

        if (space.OwnerUserId == userId)
            return SpaceAccessLevel.Owner;

        if (isOp)
            return SpaceAccessLevel.Op;

        var isMod = await _dbContext.SpaceMembers
            .AsNoTracking()
            .AnyAsync(m => m.SpaceId == spaceId && m.UserId == userId);

        return isMod ? SpaceAccessLevel.Mod : SpaceAccessLevel.None;
    }

    public static bool CanAccess(SpaceAccessLevel level) => level != SpaceAccessLevel.None;

    public static bool CanManageAccess(SpaceAccessLevel level) =>
        level is SpaceAccessLevel.Owner or SpaceAccessLevel.Op;

    public async Task<List<SpaceSummaryDto>> GetMySpacesAsync(Guid userId, bool isOp, string? search = null)
    {
        var query = _dbContext.Spaces
            .AsNoTracking()
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .Where(s => s.OwnerUserId == userId || s.Members.Any(m => m.UserId == userId));

        query = ApplySearchFilter(query, search);

        var spaces = await query
            .OrderByDescending(s => s.UpdatedAt)
            .ToListAsync();

        return spaces.Select(s => ToSummaryDto(s, ResolveLevel(s, userId, isOp))).ToList();
    }

    public async Task<List<SpaceSummaryDto>> GetAllSpacesAsync(Guid callerUserId, string? search = null)
    {
        var query = _dbContext.Spaces
            .AsNoTracking()
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .AsQueryable();

        query = ApplySearchFilter(query, search);

        var spaces = await query
            .OrderByDescending(s => s.UpdatedAt)
            .ToListAsync();

        return spaces.Select(s => ToSummaryDto(s, ResolveLevel(s, callerUserId, isOp: true))).ToList();
    }

    public async Task<(bool Success, string ErrorMessage, SpaceDetailDto? Space)> CreateSpaceAsync(
        Guid ownerUserId,
        CreateSpaceRequest request)
    {
        var name = request.Name.Trim();
        var fullName = request.FullName.Trim();

        if (name.Length < 2)
            return (false, "Space name must be at least 2 characters.", null);

        if (fullName.Length < 2)
            return (false, "Full name must be at least 2 characters.", null);

        var owner = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == ownerUserId);
        if (owner is null)
            return (false, "Owner user not found.", null);

        var now = DateTime.UtcNow;
        var profile = new SpaceProfileData
        {
            Headline = request.Headline?.Trim() ?? string.Empty
        };

        var space = new Space
        {
            Id = Guid.NewGuid(),
            Name = name,
            FullName = fullName,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            OwnerUserId = ownerUserId,
            ContactEmail = request.ContactEmail.Trim(),
            InboundAliasToken = await GenerateUniqueAliasTokenAsync(),
            ProfileDataJson = JsonSerializer.Serialize(profile, ProfileJsonOptions),
            AiStyleGuidance = request.AiStyleGuidance?.Trim() ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _dbContext.Spaces.AddAsync(space);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        space.Owner = owner;
        space.Members = [];

        _logger.LogInformation("Created space {SpaceId} ({SpaceName}) for owner {OwnerUsername}",
            space.Id, space.Name, owner.Username);

        return (true, string.Empty, ToDetailDto(space, SpaceAccessLevel.Owner));
    }

    public async Task<(bool Found, bool Forbidden, SpaceDetailDto? Space)> GetSpaceDetailAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var space = await _dbContext.Spaces
            .AsNoTracking()
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true, null);

        return (true, false, ToDetailDto(space, level));
    }

    public async Task<(bool Found, bool Forbidden, byte[]? PhotoBytes, string? ContentType)> GetSpacePhotoAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var space = await _dbContext.Spaces
            .AsNoTracking()
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, null, null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true, null, null);

        if (space.PhotoBytes is not { Length: > 0 })
            return (false, false, null, null);

        return (true, false, space.PhotoBytes, string.IsNullOrWhiteSpace(space.PhotoContentType) ? "image/jpeg" : space.PhotoContentType);
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage)> UpdateSpacePhotoAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        byte[] photoBytes,
        string contentType)
    {
        var space = await _dbContext.Spaces
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, "Space not found.");

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true, "You do not have access to this space.");

        space.PhotoBytes = photoBytes;
        space.PhotoContentType = contentType;
        space.UpdatedAt = DateTime.UtcNow;

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false, string.Empty);
    }

    public async Task<(bool Found, bool Forbidden)> DeleteSpacePhotoAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var space = await _dbContext.Spaces
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true);

        space.PhotoBytes = null;
        space.PhotoContentType = null;
        space.UpdatedAt = DateTime.UtcNow;

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false);
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage, SpaceDetailDto? Space)> UpdateSpaceDataAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        UpdateSpaceDataRequest request)
    {
        var space = await _dbContext.Spaces
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, "Space not found.", null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true, "You do not have access to this space.", null);

        var name = request.Name.Trim();
        var fullName = request.FullName.Trim();

        if (name.Length < 2)
            return (true, false, "Space name must be at least 2 characters.", null);

        if (fullName.Length < 2)
            return (true, false, "Full name must be at least 2 characters.", null);

        var normalizedProfile = NormalizeProfilePhones(request.ProfileData ?? new SpaceProfileData());

        space.Name = name;
        space.FullName = fullName;
        space.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        space.ContactEmail = request.ContactEmail.Trim();
        space.ProfileDataJson = JsonSerializer.Serialize(normalizedProfile, ProfileJsonOptions);
        space.AiStyleGuidance = request.AiStyleGuidance?.Trim() ?? string.Empty;
        space.UpdatedAt = DateTime.UtcNow;

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false, string.Empty, ToDetailDto(space, level));
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage)> DeleteSpaceAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var space = await _dbContext.Spaces.FirstOrDefaultAsync(s => s.Id == spaceId);
        if (space is null)
            return (false, false, "Space not found.");

        var level = space.OwnerUserId == callerUserId
            ? SpaceAccessLevel.Owner
            : (isOp ? SpaceAccessLevel.Op : SpaceAccessLevel.None);

        if (!CanManageAccess(level))
            return (true, true, "Only the space owner or an operator can delete this space.");

        _dbContext.Spaces.Remove(space);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        _logger.LogInformation("Deleted space {SpaceId} ({SpaceName}) by user {UserId}", space.Id, space.Name, callerUserId);
        return (true, false, string.Empty);
    }

    public async Task<(bool Found, bool Forbidden, SpaceAccessDto? Access)> GetSpaceAccessAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var space = await _dbContext.Spaces
            .AsNoTracking()
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanAccess(level))
            return (true, true, null);

        return (true, false, ToAccessDto(space, level));
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage, SpaceAccessDto? Access)> AddModAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        string usernameOrEmail)
    {
        var space = await _dbContext.Spaces
            .Include(s => s.Owner)
            .Include(s => s.Members)
            .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, "Space not found.", null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanManageAccess(level))
            return (true, true, "Only the space owner or an operator can grant moderator access.", null);

        var lookup = usernameOrEmail.Trim();
        if (string.IsNullOrWhiteSpace(lookup))
            return (true, false, "Please enter a username or email address.", null);

        var targetUser = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Username == lookup || u.Email == lookup);

        if (targetUser is null)
            return (true, false, "No user found matching that username or email.", null);

        if (targetUser.Id == space.OwnerUserId)
            return (true, false, "That user is already the owner of this space.", null);

        if (space.Members.Any(m => m.UserId == targetUser.Id))
            return (true, false, "That user already has moderator access to this space.", null);

        var member = new SpaceMember
        {
            Id = Guid.NewGuid(),
            SpaceId = space.Id,
            UserId = targetUser.Id,
            Role = SpaceMemberRole.Mod,
            AddedByUserId = callerUserId,
            AddedAt = DateTime.UtcNow
        };

        await _dbContext.SpaceMembers.AddAsync(member);
        space.UpdatedAt = DateTime.UtcNow;
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        var (_, _, updated) = await GetSpaceAccessAsync(spaceId, callerUserId, isOp);
        return (true, false, string.Empty, updated);
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage, SpaceAccessDto? Access)> RemoveModAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        Guid targetUserId)
    {
        var space = await _dbContext.Spaces
            .Include(s => s.Members)
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, false, "Space not found.", null);

        var level = ResolveLevel(space, callerUserId, isOp);
        if (!CanManageAccess(level))
            return (true, true, "Only the space owner or an operator can remove moderators.", null);

        var membership = space.Members.FirstOrDefault(m => m.UserId == targetUserId);
        if (membership is null)
            return (true, false, "That user is not a moderator of this space.", null);

        _dbContext.SpaceMembers.Remove(membership);
        space.UpdatedAt = DateTime.UtcNow;
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        var (_, _, updated) = await GetSpaceAccessAsync(spaceId, callerUserId, isOp);
        return (true, false, string.Empty, updated);
    }

    public string BuildForwardingAddress(string aliasToken)
    {
        var baseEmail = _configuration["Email:Address"]?.Trim();
        if (string.IsNullOrWhiteSpace(baseEmail))
            return string.Empty;

        var atIndex = baseEmail.IndexOf('@');
        if (atIndex <= 0 || atIndex >= baseEmail.Length - 1)
            return baseEmail;

        return $"{baseEmail[..atIndex]}+{aliasToken}{baseEmail[atIndex..]}";
    }

    private async Task<string> GenerateUniqueAliasTokenAsync()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var token = "sp_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
            var exists = await _dbContext.Spaces.AsNoTracking().AnyAsync(s => s.InboundAliasToken == token);
            if (!exists)
                return token;
        }

        return "sp_" + Guid.NewGuid().ToString("N")[..12];
    }

    private static IQueryable<Space> ApplySearchFilter(IQueryable<Space> query, string? search)
    {
        var term = search?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return query;

        return query.Where(s =>
            EF.Functions.ILike(s.Name, $"%{term}%") ||
            EF.Functions.ILike(s.FullName, $"%{term}%") ||
            EF.Functions.ILike(s.ContactEmail, $"%{term}%") ||
            EF.Functions.ILike(s.Owner.Username, $"%{term}%"));
    }

    private static SpaceAccessLevel ResolveLevel(Space space, Guid userId, bool isOp)
    {
        if (space.OwnerUserId == userId)
            return SpaceAccessLevel.Owner;

        if (isOp)
            return SpaceAccessLevel.Op;

        return space.Members.Any(m => m.UserId == userId)
            ? SpaceAccessLevel.Mod
            : SpaceAccessLevel.None;
    }

    private SpaceSummaryDto ToSummaryDto(Space space, SpaceAccessLevel role) => new(
        Id: space.Id,
        Name: space.Name,
        FullName: space.FullName,
        Description: space.Description,
        ContactEmail: space.ContactEmail,
        ForwardingAddress: BuildForwardingAddress(space.InboundAliasToken),
        OwnerUserId: space.OwnerUserId,
        OwnerUsername: space.Owner?.Username ?? "Unknown",
        ModCount: space.Members.Count,
        CurrentUserRole: role,
        CanManageAccess: CanManageAccess(role),
        CanDelete: CanManageAccess(role),
        CreatedAt: space.CreatedAt,
        UpdatedAt: space.UpdatedAt);

    private SpaceDetailDto ToDetailDto(Space space, SpaceAccessLevel role)
    {
        SpaceProfileData profileData;
        try
        {
            profileData = JsonSerializer.Deserialize<SpaceProfileData>(space.ProfileDataJson, ProfileJsonOptions)
                          ?? new SpaceProfileData();
        }
        catch (JsonException)
        {
            profileData = new SpaceProfileData();
        }

        profileData = NormalizeProfilePhones(profileData);

        return new SpaceDetailDto(
            Id: space.Id,
            Name: space.Name,
            FullName: space.FullName,
            Description: space.Description,
            ContactEmail: space.ContactEmail,
            InboundAliasToken: space.InboundAliasToken,
            ForwardingAddress: BuildForwardingAddress(space.InboundAliasToken),
            OwnerUserId: space.OwnerUserId,
            OwnerUsername: space.Owner?.Username ?? "Unknown",
            ModCount: space.Members.Count,
            CurrentUserRole: role,
            CanManageAccess: CanManageAccess(role),
            CanDelete: CanManageAccess(role),
            ProfileData: profileData,
            AiStyleGuidance: space.AiStyleGuidance,
            HasPhoto: space.PhotoBytes is { Length: > 0 },
            CreatedAt: space.CreatedAt,
            UpdatedAt: space.UpdatedAt);
    }

    public static SpaceProfileData NormalizeProfilePhones(SpaceProfileData profile)
    {
        var phones = (profile.Phones ?? [])
            .Select(p => p?.Trim() ?? string.Empty)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (phones.Count == 0 && !string.IsNullOrWhiteSpace(profile.Phone))
            phones.Add(profile.Phone.Trim());

        profile.Phones = phones;
        profile.Phone = phones.FirstOrDefault() ?? string.Empty;
        return profile;
    }

    private static SpaceAccessDto ToAccessDto(Space space, SpaceAccessLevel role) => new(
        SpaceId: space.Id,
        SpaceName: space.Name,
        Owner: new SpaceMemberDto(
            UserId: space.OwnerUserId,
            Username: space.Owner?.Username ?? "Unknown",
            Email: space.Owner?.Email ?? string.Empty,
            Role: "Owner",
            AddedAt: space.CreatedAt),
        Mods: space.Members
            .OrderBy(m => m.AddedAt)
            .Select(m => new SpaceMemberDto(
                UserId: m.UserId,
                Username: m.User?.Username ?? "Unknown",
                Email: m.User?.Email ?? string.Empty,
                Role: m.Role.ToString(),
                AddedAt: m.AddedAt))
            .ToList(),
        CanManageAccess: CanManageAccess(role));
}
