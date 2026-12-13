using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using HireMe.Services.Spaces;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Services.Mailbox;

/// <summary>
/// Provides Space-scoped inbox querying, read-state updates, application linking, and manual IMAP sync.
/// </summary>
[Service]
[Autowire]
public partial class MailboxService
{
    private readonly IAppDbContext _dbContext;
    private readonly ISpaceService _spaceService;
    private readonly IInboundEmailService _inboundEmailService;

    public MailboxService(
        IAppDbContext dbContext,
        ISpaceService spaceService,
        IInboundEmailService inboundEmailService)
    {
        _dbContext = dbContext;
        _spaceService = spaceService;
        _inboundEmailService = inboundEmailService;
    }

    public async Task<(bool Forbidden, bool SpaceNotFound, SpaceMailboxListResponse? Response)> ListAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp,
        bool unreadOnly = false,
        string? search = null)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null);

        var space = await _dbContext.Spaces
            .AsNoTracking()
            .Select(s => new { s.Id, s.InboundAliasToken, s.ContactEmail })
            .FirstOrDefaultAsync(s => s.Id == spaceId);

        if (space is null)
            return (false, true, null);

        var unreadCount = await _dbContext.SpaceEmails
            .AsNoTracking()
            .CountAsync(e => e.SpaceId == spaceId && !e.IsRead);

        var query = _dbContext.SpaceEmails
            .AsNoTracking()
            .Include(e => e.CvApplication)
            .Where(e => e.SpaceId == spaceId);

        if (unreadOnly)
            query = query.Where(e => !e.IsRead);

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(e =>
                EF.Functions.ILike(e.Subject, $"%{term}%") ||
                EF.Functions.ILike(e.FromAddress, $"%{term}%") ||
                (e.FromName != null && EF.Functions.ILike(e.FromName, $"%{term}%")) ||
                EF.Functions.ILike(e.BodyText, $"%{term}%"));
        }

        var items = await query
            .OrderByDescending(e => e.ReceivedAt)
            .Take(200)
            .ToListAsync();

        var response = new SpaceMailboxListResponse(
            Emails: items.Select(ToSummaryDto).ToList(),
            UnreadCount: unreadCount,
            ForwardingAddress: _spaceService.BuildForwardingAddress(space.InboundAliasToken),
            ContactEmail: space.ContactEmail,
            ImapEnabled: _inboundEmailService.IsImapEnabled);

        return (false, false, response);
    }

    public async Task<(bool Forbidden, bool NotFound, SpaceEmailDetailDto? Email)> GetDetailAsync(
        Guid spaceId,
        Guid emailId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null);

        var email = await _dbContext.SpaceEmails
            .Include(e => e.CvApplication)
            .FirstOrDefaultAsync(e => e.Id == emailId && e.SpaceId == spaceId);

        if (email is null)
            return (false, true, null);

        if (!email.IsRead)
        {
            email.IsRead = true;
            await _dbContext.Context.SaveChangesAsync();
            _dbContext.Context.ChangeTracker.Clear();
        }

        return (false, false, ToDetailDto(email));
    }

    public async Task<(bool Forbidden, bool NotFound, SpaceEmailSummaryDto? Email)> SetReadAsync(
        Guid spaceId,
        Guid emailId,
        Guid callerUserId,
        bool isOp,
        bool isRead)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null);

        var email = await _dbContext.SpaceEmails
            .Include(e => e.CvApplication)
            .FirstOrDefaultAsync(e => e.Id == emailId && e.SpaceId == spaceId);

        if (email is null)
            return (false, true, null);

        email.IsRead = isRead;
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (false, false, ToSummaryDto(email));
    }

    public async Task<(bool Forbidden, bool NotFound, string ErrorMessage, SpaceEmailSummaryDto? Email)>
        LinkApplicationAsync(
            Guid spaceId,
            Guid emailId,
            Guid callerUserId,
            bool isOp,
            Guid? cvApplicationId)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, "You do not have access to this space.", null);

        var email = await _dbContext.SpaceEmails
            .Include(e => e.CvApplication)
            .FirstOrDefaultAsync(e => e.Id == emailId && e.SpaceId == spaceId);

        if (email is null)
            return (false, true, "Email not found.", null);

        if (cvApplicationId.HasValue)
        {
            var app = await _dbContext.CvApplications
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == cvApplicationId.Value && a.SpaceId == spaceId);

            if (app is null)
                return (false, false, "Target application was not found in this space.", null);

            email.CvApplicationId = app.Id;
            email.CvApplication = app;
        }
        else
        {
            email.CvApplicationId = null;
            email.CvApplication = null;
        }

        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (false, false, string.Empty, ToSummaryDto(email));
    }

    public async Task<(bool Forbidden, bool NotFound)> DeleteAsync(
        Guid spaceId,
        Guid emailId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false);

        var email = await _dbContext.SpaceEmails
            .FirstOrDefaultAsync(e => e.Id == emailId && e.SpaceId == spaceId);

        if (email is null)
            return (false, true);

        _dbContext.SpaceEmails.Remove(email);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (false, false);
    }

    public async Task<(bool Forbidden, SyncMailboxResultDto? Result)> SyncNowAsync(
        Guid spaceId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, null);

        var result = await _inboundEmailService.SyncInboxAsync();
        return (false, result);
    }

    private static SpaceEmailSummaryDto ToSummaryDto(SpaceEmail e) => new(
        Id: e.Id,
        SpaceId: e.SpaceId,
        CvApplicationId: e.CvApplicationId,
        LinkedEmployerName: e.CvApplication?.EmployerName,
        LinkedJobTitle: e.CvApplication?.JobTitle,
        FromAddress: e.FromAddress,
        FromName: e.FromName,
        ToAddress: e.ToAddress,
        Subject: e.Subject,
        Snippet: BuildSnippet(e.BodyText),
        IsRead: e.IsRead,
        ReceivedAt: e.ReceivedAt);

    private static SpaceEmailDetailDto ToDetailDto(SpaceEmail e) => new(
        Id: e.Id,
        SpaceId: e.SpaceId,
        CvApplicationId: e.CvApplicationId,
        LinkedEmployerName: e.CvApplication?.EmployerName,
        LinkedJobTitle: e.CvApplication?.JobTitle,
        FromAddress: e.FromAddress,
        FromName: e.FromName,
        ToAddress: e.ToAddress,
        MatchedRecipient: e.MatchedRecipient,
        Subject: e.Subject,
        BodyText: e.BodyText,
        BodyHtml: e.BodyHtml,
        IsRead: e.IsRead,
        ReceivedAt: e.ReceivedAt,
        ImportedAt: e.ImportedAt);

    private static string BuildSnippet(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var singleLine = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return singleLine.Length <= 140 ? singleLine : singleLine[..140] + "...";
    }
}
