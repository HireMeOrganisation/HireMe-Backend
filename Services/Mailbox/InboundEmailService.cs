using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using DIAutowire.Attributes.Method;
using Hangfire;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace HireMe.Services.Mailbox;

/// <summary>
/// Polls the configured shared HireMe IMAP mailbox via Hangfire recurring jobs (using <c>Email:*</c> in
/// <c>appsettings*.json</c>) and routes incoming messages into the matching Space by <c>+alias</c> token
/// or <c>Space.ContactEmail</c> fallback. <see cref="User.Email"/> is intentionally ignored.
/// </summary>
[Service]
[Autowire]
public partial class InboundEmailService
{
    public const string RecurringJobId = "imap-mailbox-sync";

    private static readonly string[] RoutingHeaders =
    [
        "Delivered-To",
        "X-Original-To",
        "X-Forwarded-To",
        "X-Forwarded-For",
        "Envelope-To",
        "Resent-To"
    ];

    /// <summary>
    /// Global consumer webmail providers and shared ATS / job-board relay domains that should never
    /// be used for sender-domain auto-linking (otherwise unrelated applications on the same provider
    /// would be matched together). Additional domains can be configured via <c>Email:IgnoredMatchDomains</c>.
    /// </summary>
    private static readonly HashSet<string> IgnoredAutoMatchDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        // Global consumer webmail
        "gmail.com", "googlemail.com",
        "outlook.com", "hotmail.com", "live.com", "msn.com",
        "yahoo.com", "ymail.com", "rocketmail.com",
        "icloud.com", "me.com", "mac.com",
        "proton.me", "protonmail.com", "pm.me",
        "aol.com", "zoho.com", "zohomail.com",
        "fastmail.com", "fastmail.fm", "hey.com",
        "tuta.io", "tutanota.com", "mail.com",
        "gmx.com", "gmx.net", "gmx.de", "web.de", "t-online.de",
        "yandex.com", "yandex.ru", "mail.ru",
        "qq.com", "163.com", "126.com", "naver.com", "daum.net",
        "orange.fr", "free.fr", "laposte.net", "libero.it", "virgilio.it", "seznam.cz",
        "wp.pl", "o2.pl", "onet.pl", "interia.pl", "gazeta.pl", "tlen.pl", "poczta.fm",
        "comcast.net", "verizon.net", "att.net", "btinternet.com", "sky.com",

        // Shared ATS & job board relay domains
        "linkedin.com", "indeed.com", "indeedemail.com", "glassdoor.com", "wellfound.com", "monster.com",
        "greenhouse.io", "greenhouse-mail.io", "lever.co", "hire.lever.co", "ashbyhq.com",
        "workday.com", "myworkday.com", "myworkdayjobs.com", "smartrecruiters.com",
        "icims.com", "bamboohr.com", "breezy.hr", "workablemail.com", "recruitee.com",
        "teamtailor.com", "jazzhr.com", "taleo.net", "successfactors.com",
        "justjoin.it", "nofluffjobs.com", "pracuj.pl"
    };

    private readonly IAppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly IRecurringJobManager _recurringJobManager;
    private readonly ILogger<InboundEmailService> _logger;

    public InboundEmailService(
        IAppDbContext dbContext,
        IConfiguration configuration,
        IRecurringJobManager recurringJobManager,
        ILogger<InboundEmailService> logger)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _recurringJobManager = recurringJobManager;
        _logger = logger;
    }

    public bool IsImapEnabled =>
        _configuration.GetValue<bool>("Email:ImapEnable") &&
        !string.IsNullOrWhiteSpace(_configuration["Email:ImapServer"]) &&
        !string.IsNullOrWhiteSpace(_configuration["Email:Address"]) &&
        !string.IsNullOrWhiteSpace(_configuration["Email:Password"]);

    /// <summary>
    /// Registers or removes the Hangfire recurring IMAP polling job at application startup.
    /// </summary>
    [Autorun]
    public void ConfigureRecurringImapSync()
    {
        if (!IsImapEnabled)
        {
            _recurringJobManager.RemoveIfExists(RecurringJobId);
            _logger.LogInformation("IMAP mailbox polling is disabled (Email:ImapEnable=false or missing credentials).");
            return;
        }

        var intervalMinutes = Math.Clamp(_configuration.GetValue("Email:ImapPollIntervalMinutes", 2), 1, 59);
        var cron = $"*/{intervalMinutes} * * * *";

        _recurringJobManager.AddOrUpdate<IInboundEmailService>(
            RecurringJobId,
            svc => svc.SyncInboxAsync(),
            cron);

        _logger.LogInformation("Registered Hangfire recurring job '{JobId}' with schedule '{Cron}'.", RecurringJobId, cron);
    }

    /// <summary>
    /// Connects to the configured IMAP inbox, scans recent messages, deduplicates by Message-Id,
    /// routes matched messages to their target Space(s), and auto-links matching CV applications.
    /// </summary>
    [AutomaticRetry(Attempts = 1)]
    public async Task<SyncMailboxResultDto> SyncInboxAsync()
    {
        if (!IsImapEnabled)
            return new SyncMailboxResultDto(false, 0, 0,
                "IMAP polling is disabled. Set Email:ImapEnable=true and Email:ImapServer in appsettings*.json.");

        var host = _configuration["Email:ImapServer"]!.Trim();
        var port = _configuration.GetValue("Email:ImapPort", 993);
        var useSsl = _configuration.GetValue("Email:ImapUseSsl", true);
        var username = (_configuration["Email:ImapUsername"] ?? _configuration["Email:Address"])!.Trim();
        var password = _configuration["Email:Password"]!;
        var maxFetch = Math.Clamp(_configuration.GetValue("Email:ImapMaxFetchCount", 50), 5, 250);

        var spaces = await _dbContext.Spaces
            .AsNoTracking()
            .Select(s => new SpaceRouteInfo(s.Id, s.InboundAliasToken, s.ContactEmail))
            .ToListAsync();

        if (spaces.Count == 0)
            return new SyncMailboxResultDto(true, 0, 0, "No spaces exist yet.");

        var configuredIgnoredDomains = _configuration.GetSection("Email:IgnoredMatchDomains").Get<string[]>();
        var extraIgnoredDomains = configuredIgnoredDomains is { Length: > 0 }
            ? new HashSet<string>(configuredIgnoredDomains.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()), StringComparer.OrdinalIgnoreCase)
            : null;

        var applications = await _dbContext.CvApplications
            .AsNoTracking()
            .Select(a => new AppMatchInfo(a.Id, a.SpaceId, a.ContactEmail, a.JobUrl, a.EmployerName))
            .ToListAsync();

        var appsBySpace = applications
            .GroupBy(a => a.SpaceId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var scanned = 0;
        var imported = 0;

        using var imap = new ImapClient();
        imap.Timeout = 20_000;
        // Let's Encrypt / Alwaysdata certs often omit OCSP responders, causing macOS/Linux CRL checks to fail
        // with "An incomplete certificate revocation check occurred". Full TLS chain & hostname validation still runs.
        imap.CheckCertificateRevocation = _configuration.GetValue("Email:ImapCheckCertificateRevocation", false);

        try
        {
            var socketOptions = useSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
            await imap.ConnectAsync(host, port, socketOptions);
            await imap.AuthenticateAsync(username, password);

            var inbox = imap.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly);

            var totalCount = inbox.Count;
            if (totalCount == 0)
            {
                await imap.DisconnectAsync(true);
                return new SyncMailboxResultDto(true, 0, 0, "Inbox is empty.");
            }

            var startIndex = Math.Max(0, totalCount - maxFetch);
            var existingPairs = (await _dbContext.SpaceEmails
                    .AsNoTracking()
                    .Select(e => new { e.SpaceId, e.ExternalMessageId })
                    .ToListAsync())
                .Select(x => (x.SpaceId, x.ExternalMessageId))
                .ToHashSet();

            var toInsert = new List<SpaceEmail>();

            for (var i = totalCount - 1; i >= startIndex; i--)
            {
                scanned++;
                var mime = await inbox.GetMessageAsync(i);
                var messageId = ResolveExternalMessageId(mime);

                var matches = MatchSpacesForMessage(mime, spaces);
                if (matches.Count == 0)
                    continue;

                var fromMailbox = mime.From.Mailboxes.FirstOrDefault();
                var fromAddress = fromMailbox?.Address?.Trim() ?? mime.From.ToString().Trim();
                var fromName = string.IsNullOrWhiteSpace(fromMailbox?.Name) ? null : fromMailbox.Name.Trim();
                var toAddress = string.Join(", ", mime.To.Mailboxes.Select(m => m.Address));
                if (string.IsNullOrWhiteSpace(toAddress))
                    toAddress = mime.To.ToString();

                var subject = string.IsNullOrWhiteSpace(mime.Subject) ? "(No Subject)" : mime.Subject.Trim();
                var receivedAt = mime.Date != DateTimeOffset.MinValue
                    ? mime.Date.UtcDateTime
                    : DateTime.UtcNow;
                var bodyText = !string.IsNullOrWhiteSpace(mime.TextBody)
                    ? mime.TextBody
                    : StripHtmlToText(mime.HtmlBody);

                foreach (var (spaceId, matchedVia) in matches)
                {
                    if (existingPairs.Contains((spaceId, messageId)))
                        continue;

                    Guid? linkedAppId = null;
                    if (appsBySpace.TryGetValue(spaceId, out var spaceApps))
                        linkedAppId = TryAutoMatchApplication(fromAddress, subject, spaceApps, extraIgnoredDomains);

                    toInsert.Add(new SpaceEmail
                    {
                        Id = Guid.NewGuid(),
                        SpaceId = spaceId,
                        CvApplicationId = linkedAppId,
                        ExternalMessageId = Truncate(messageId, 512),
                        FromAddress = Truncate(fromAddress, 256),
                        FromName = fromName is null ? null : Truncate(fromName, 256),
                        ToAddress = Truncate(toAddress, 512),
                        MatchedRecipient = Truncate(matchedVia, 512),
                        Subject = Truncate(subject, 512),
                        BodyText = bodyText,
                        BodyHtml = mime.HtmlBody,
                        IsRead = false,
                        ReceivedAt = receivedAt,
                        ImportedAt = DateTime.UtcNow
                    });

                    existingPairs.Add((spaceId, messageId));
                    imported++;
                }
            }

            if (toInsert.Count > 0)
            {
                await _dbContext.SpaceEmails.AddRangeAsync(toInsert);
                await _dbContext.Context.SaveChangesAsync();
                _dbContext.Context.ChangeTracker.Clear();
            }

            await imap.DisconnectAsync(true);
            _logger.LogInformation("IMAP sync complete: scanned {Scanned} message(s), imported {Imported} new email(s).",
                scanned, imported);

            return new SyncMailboxResultDto(true, scanned, imported,
                imported > 0
                    ? $"Imported {imported} new email(s) from {scanned} scanned message(s)."
                    : $"Inbox up to date ({scanned} message(s) scanned).");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "IMAP sync failed against {Host}:{Port}.", host, port);
            return new SyncMailboxResultDto(true, scanned, imported, $"IMAP sync error: {ex.Message}");
        }
    }

    private static List<(Guid SpaceId, string MatchedVia)> MatchSpacesForMessage(
        MimeMessage message,
        List<SpaceRouteInfo> spaces)
    {
        var candidateValues = new List<string>();

        foreach (var headerName in RoutingHeaders)
        {
            foreach (var header in message.Headers.Where(h => h.Field.Equals(headerName, StringComparison.OrdinalIgnoreCase)))
            {
                if (!string.IsNullOrWhiteSpace(header.Value))
                    candidateValues.Add(header.Value);
            }
        }

        foreach (var mb in message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.ResentTo.Mailboxes))
        {
            if (!string.IsNullOrWhiteSpace(mb.Address))
                candidateValues.Add(mb.Address);
        }

        var matched = new Dictionary<Guid, string>();

        // 1) Primary match: dedicated +alias token (e.g., admin+sp_a1b2c3d4@domain)
        foreach (var candidate in candidateValues)
        {
            foreach (Match m in PlusAliasRegex().Matches(candidate))
            {
                var token = m.Groups[1].Value;
                var space = spaces.FirstOrDefault(s =>
                    !string.IsNullOrWhiteSpace(s.InboundAliasToken) &&
                    s.InboundAliasToken.Equals(token, StringComparison.OrdinalIgnoreCase));

                if (space is not null && !matched.ContainsKey(space.Id))
                    matched[space.Id] = $"+{token} ({candidate.Trim()})";
            }
        }

        if (matched.Count > 0)
            return matched.Select(kvp => (kvp.Key, kvp.Value)).ToList();

        // 2) Fallback match: Space.ContactEmail in recipient/forwarding headers or sender (manual forwards)
        var fallbackCandidates = new List<string>(candidateValues);
        foreach (var mb in message.From.Mailboxes.Concat(message.ReplyTo.Mailboxes))
        {
            if (!string.IsNullOrWhiteSpace(mb.Address))
                fallbackCandidates.Add(mb.Address);
        }

        foreach (var space in spaces)
        {
            if (string.IsNullOrWhiteSpace(space.ContactEmail))
                continue;

            var hit = fallbackCandidates.FirstOrDefault(c =>
                c.Contains(space.ContactEmail, StringComparison.OrdinalIgnoreCase));

            if (hit is not null)
                matched[space.Id] = $"ContactEmail ({space.ContactEmail})";
        }

        return matched.Select(kvp => (kvp.Key, kvp.Value)).ToList();
    }

    private static Guid? TryAutoMatchApplication(
        string fromAddress,
        string subject,
        List<AppMatchInfo> applications,
        HashSet<string>? extraIgnoredDomains)
    {
        if (string.IsNullOrWhiteSpace(fromAddress))
            return null;

        // Exact recruiter contact email match
        var exact = applications.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.ContactEmail) &&
            a.ContactEmail.Equals(fromAddress, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact.Id;

        var fromDomain = ExtractDomain(fromAddress);
        var isIgnoredDomain = !string.IsNullOrWhiteSpace(fromDomain) &&
                              (IgnoredAutoMatchDomains.Contains(fromDomain) ||
                               (extraIgnoredDomains is not null && extraIgnoredDomains.Contains(fromDomain)));

        if (!string.IsNullOrWhiteSpace(fromDomain) && !isIgnoredDomain)
        {
            var domainMatch = applications.FirstOrDefault(a =>
                (!string.IsNullOrWhiteSpace(a.ContactEmail) &&
                 fromDomain.Equals(ExtractDomain(a.ContactEmail), StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(a.JobUrl) &&
                 TryGetHost(a.JobUrl) is { } host &&
                 (host.Equals(fromDomain, StringComparison.OrdinalIgnoreCase) ||
                  host.EndsWith("." + fromDomain, StringComparison.OrdinalIgnoreCase))));

            if (domainMatch is not null)
                return domainMatch.Id;
        }

        // Employer name mention in subject (only for sufficiently specific names >= 4 chars)
        var subjectMatch = applications.FirstOrDefault(a =>
            a.EmployerName.Length >= 4 &&
            subject.Contains(a.EmployerName, StringComparison.OrdinalIgnoreCase));

        return subjectMatch?.Id;
    }

    private static string ResolveExternalMessageId(MimeMessage mime)
    {
        if (!string.IsNullOrWhiteSpace(mime.MessageId))
            return mime.MessageId.Trim();

        var fingerprint = $"{mime.Date.UtcDateTime:O}|{mime.From}|{mime.To}|{mime.Subject}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint))).ToLowerInvariant();
        return $"generated-{hash}";
    }

    private static string? ExtractDomain(string email)
    {
        var idx = email.LastIndexOf('@');
        return idx > 0 && idx < email.Length - 1 ? email[(idx + 1)..].Trim().ToLowerInvariant() : null;
    }

    private static string? TryGetHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : null;

    private static string StripHtmlToText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var stripped = HtmlTagRegex().Replace(html, " ");
        stripped = System.Net.WebUtility.HtmlDecode(stripped);
        return WhitespaceRegex().Replace(stripped, " ").Trim();
    }

    private static string Truncate(string input, int maxLength) =>
        input.Length <= maxLength ? input : input[..maxLength];

    private sealed record SpaceRouteInfo(Guid Id, string InboundAliasToken, string ContactEmail);

    private sealed record AppMatchInfo(Guid Id, Guid SpaceId, string? ContactEmail, string? JobUrl, string EmployerName);

    [GeneratedRegex(@"\+([a-zA-Z0-9_\-]+)@", RegexOptions.Compiled)]
    private static partial Regex PlusAliasRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
