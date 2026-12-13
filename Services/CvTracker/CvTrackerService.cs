using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using HireMe.Services.Spaces;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Services.CvTracker;

/// <summary>
/// Manages job applications tracked within a Space.
/// </summary>
[Service]
[Autowire]
public partial class CvTrackerService
{
    private readonly IAppDbContext _dbContext;
    private readonly ISpaceService _spaceService;
    private readonly ILogger<CvTrackerService> _logger;

    public CvTrackerService(
        IAppDbContext dbContext,
        ISpaceService spaceService,
        ILogger<CvTrackerService> logger)
    {
        _dbContext = dbContext;
        _spaceService = spaceService;
        _logger = logger;
    }

    public async Task<(bool Forbidden, List<CvApplicationDto> Applications)> ListAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        CvApplicationStatus? status = null,
        string? search = null)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, []);

        var query = _dbContext.CvApplications
            .AsNoTracking()
            .Where(a => a.SpaceId == spaceId);

        if (status.HasValue)
            query = query.Where(a => a.Status == status.Value);

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(a =>
                EF.Functions.ILike(a.EmployerName, $"%{term}%") ||
                EF.Functions.ILike(a.JobTitle, $"%{term}%") ||
                (a.Location != null && EF.Functions.ILike(a.Location, $"%{term}%")) ||
                EF.Functions.ILike(a.EmployerNotes, $"%{term}%"));
        }

        var items = await query
            .OrderByDescending(a => a.UpdatedAt)
            .ToListAsync();

        return (false, items.Select(ToDto).ToList());
    }

    public async Task<(bool Found, bool Forbidden, CvApplicationDto? Application)> GetByIdAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (false, true, null);

        var app = await _dbContext.CvApplications
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        return app is null ? (false, false, null) : (true, false, ToDto(app));
    }

    public async Task<(bool Forbidden, string ErrorMessage, CvApplicationDto? Application)> CreateAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        CreateCvApplicationRequest request)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, "You do not have access to this space.", null);

        var employerName = request.EmployerName.Trim();
        var jobTitle = request.JobTitle.Trim();

        if (string.IsNullOrWhiteSpace(employerName))
            return (false, "Employer name is required.", null);

        if (string.IsNullOrWhiteSpace(jobTitle))
            return (false, "Job title is required.", null);

        var now = DateTime.UtcNow;
        DateTime? appliedAt = request.AppliedAt.HasValue
            ? DateTime.SpecifyKind(request.AppliedAt.Value, DateTimeKind.Utc)
            : (request.Status == CvApplicationStatus.Applied ? now : (DateTime?)null);

        var entity = new CvApplication
        {
            Id = Guid.NewGuid(),
            SpaceId = spaceId,
            EmployerName = employerName,
            JobTitle = jobTitle,
            JobUrl = NullIfEmpty(request.JobUrl),
            Location = NullIfEmpty(request.Location),
            SalaryRange = NullIfEmpty(request.SalaryRange),
            ContactPerson = NullIfEmpty(request.ContactPerson),
            ContactEmail = NullIfEmpty(request.ContactEmail),
            JobDescription = request.JobDescription?.Trim() ?? string.Empty,
            EmployerNotes = request.EmployerNotes?.Trim() ?? string.Empty,
            Status = request.Status,
            AppliedAt = appliedAt,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _dbContext.CvApplications.AddAsync(entity);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        _logger.LogInformation("Created CV application {ApplicationId} ({Employer} - {JobTitle}) in space {SpaceId}",
            entity.Id, entity.EmployerName, entity.JobTitle, spaceId);

        return (false, string.Empty, ToDto(entity));
    }

    public async Task<(bool Found, bool Forbidden, string ErrorMessage, CvApplicationDto? Application)> UpdateAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp,
        UpdateCvApplicationRequest request)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, true, "You do not have access to this space.", null);

        var entity = await _dbContext.CvApplications
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        if (entity is null)
            return (false, false, "Application not found.", null);

        var employerName = request.EmployerName.Trim();
        var jobTitle = request.JobTitle.Trim();

        if (string.IsNullOrWhiteSpace(employerName))
            return (true, false, "Employer name is required.", null);

        if (string.IsNullOrWhiteSpace(jobTitle))
            return (true, false, "Job title is required.", null);

        var now = DateTime.UtcNow;

        entity.EmployerName = employerName;
        entity.JobTitle = jobTitle;
        entity.JobUrl = NullIfEmpty(request.JobUrl);
        entity.Location = NullIfEmpty(request.Location);
        entity.SalaryRange = NullIfEmpty(request.SalaryRange);
        entity.ContactPerson = NullIfEmpty(request.ContactPerson);
        entity.ContactEmail = NullIfEmpty(request.ContactEmail);
        entity.JobDescription = request.JobDescription?.Trim() ?? string.Empty;
        entity.EmployerNotes = request.EmployerNotes?.Trim() ?? string.Empty;
        entity.Status = request.Status;

        if (request.AppliedAt.HasValue)
            entity.AppliedAt = DateTime.SpecifyKind(request.AppliedAt.Value, DateTimeKind.Utc);
        else if (request.Status == CvApplicationStatus.Applied && !entity.AppliedAt.HasValue)
            entity.AppliedAt = now;

        entity.UpdatedAt = now;

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false, string.Empty, ToDto(entity));
    }

    public async Task<(bool Found, bool Forbidden, CvApplicationDto? Application)> UpdateStatusAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp,
        CvApplicationStatus status)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, true, null);

        var entity = await _dbContext.CvApplications
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        if (entity is null)
            return (false, false, null);

        var now = DateTime.UtcNow;
        entity.Status = status;
        if (status == CvApplicationStatus.Applied && !entity.AppliedAt.HasValue)
            entity.AppliedAt = now;
        entity.UpdatedAt = now;

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false, ToDto(entity));
    }

    public async Task<(bool Found, bool Forbidden)> DeleteAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, true);

        var entity = await _dbContext.CvApplications
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        if (entity is null)
            return (false, false);

        _dbContext.CvApplications.Remove(entity);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (true, false);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static CvApplicationDto ToDto(CvApplication a) => new(
        Id: a.Id,
        SpaceId: a.SpaceId,
        EmployerName: a.EmployerName,
        JobTitle: a.JobTitle,
        JobUrl: a.JobUrl,
        Location: a.Location,
        SalaryRange: a.SalaryRange,
        ContactPerson: a.ContactPerson,
        ContactEmail: a.ContactEmail,
        JobDescription: a.JobDescription,
        EmployerNotes: a.EmployerNotes,
        Status: a.Status,
        AppliedAt: a.AppliedAt,
        CreatedAt: a.CreatedAt,
        UpdatedAt: a.UpdatedAt);
}
