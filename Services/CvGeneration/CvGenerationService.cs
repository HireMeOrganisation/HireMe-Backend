using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using Hangfire;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using HireMe.Services.Ai;
using HireMe.Services.Spaces;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Services.CvGeneration;

/// <summary>
/// Orchestrates the two-tier AI CV generation pipeline via Hangfire:
/// 1) Best-effort job URL scrape
/// 2) Heavy Model ("Architect") creates a structured tailoring & visual style blueprint
/// 3) Workhorse Model ("Builder") renders clean, self-contained A4 HTML+CSS from the blueprint
/// 4) Microsoft.Playwright renders HTML+CSS into a downloadable PDF
/// </summary>
[Service]
[Autowire]
public partial class CvGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly IAppDbContext _dbContext;
    private readonly ISpaceService _spaceService;
    private readonly IAiProviderService _aiProviderService;
    private readonly IJobPageScraperService _jobPageScraperService;
    private readonly ICvPdfRendererService _cvPdfRendererService;
    private readonly IBackgroundJobClient _backgroundJobClient;
    private readonly ILogger<CvGenerationService> _logger;

    public CvGenerationService(
        IAppDbContext dbContext,
        ISpaceService spaceService,
        IAiProviderService aiProviderService,
        IJobPageScraperService jobPageScraperService,
        ICvPdfRendererService cvPdfRendererService,
        IBackgroundJobClient backgroundJobClient,
        ILogger<CvGenerationService> logger)
    {
        _dbContext = dbContext;
        _spaceService = spaceService;
        _aiProviderService = aiProviderService;
        _jobPageScraperService = jobPageScraperService;
        _cvPdfRendererService = cvPdfRendererService;
        _backgroundJobClient = backgroundJobClient;
        _logger = logger;
    }

    public async Task<(bool Forbidden, bool AppNotFound, List<GeneratedCvSummaryDto> Cvs)> ListForApplicationAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, []);

        var appExists = await _dbContext.CvApplications
            .AsNoTracking()
            .AnyAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        if (!appExists)
            return (false, true, []);

        var cvs = await _dbContext.GeneratedCvs
            .AsNoTracking()
            .Where(c => c.CvApplicationId == applicationId)
            .OrderByDescending(c => c.Version)
            .Select(c => new GeneratedCvSummaryDto(
                c.Id,
                c.CvApplicationId,
                c.Version,
                c.Status,
                c.HangfireJobId,
                c.CustomInstructions,
                c.HeavyModelUsed,
                c.WorkhorseModelUsed,
                c.RenderedHtml != null && c.RenderedHtml != "",
                c.PdfBytes != null && c.PdfBytes.Length > 0,
                c.ErrorMessage,
                c.CreatedAt,
                c.CompletedAt))
            .ToListAsync();

        return (false, false, cvs);
    }

    public async Task<(bool Forbidden, bool NotFound, GeneratedCvDetailDto? Cv)> GetDetailAsync(
        Guid spaceId,
        Guid applicationId,
        Guid cvId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null);

        var cv = await _dbContext.GeneratedCvs
            .AsNoTracking()
            .Include(c => c.CvApplication)
            .FirstOrDefaultAsync(c =>
                c.Id == cvId &&
                c.CvApplicationId == applicationId &&
                c.CvApplication.SpaceId == spaceId);

        if (cv is null)
            return (false, true, null);

        return (false, false, new GeneratedCvDetailDto(
            cv.Id,
            cv.CvApplicationId,
            cv.Version,
            cv.Status,
            cv.HangfireJobId,
            cv.CustomInstructions,
            cv.HeavyModelUsed,
            cv.WorkhorseModelUsed,
            !string.IsNullOrWhiteSpace(cv.RenderedHtml),
            cv.PdfBytes is { Length: > 0 },
            cv.HeavyBlueprintJson,
            cv.RenderedHtml,
            cv.ErrorMessage,
            cv.CreatedAt,
            cv.CompletedAt));
    }

    public async Task<(bool Forbidden, bool NotFound, byte[]? PdfBytes, string FileName)> GetPdfDownloadAsync(
        Guid spaceId,
        Guid applicationId,
        Guid cvId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null, string.Empty);

        var cv = await _dbContext.GeneratedCvs
            .AsNoTracking()
            .Include(c => c.CvApplication)
            .ThenInclude(a => a.Space)
            .FirstOrDefaultAsync(c =>
                c.Id == cvId &&
                c.CvApplicationId == applicationId &&
                c.CvApplication.SpaceId == spaceId);

        if (cv is null || cv.PdfBytes is null || cv.PdfBytes.Length == 0)
            return (false, true, null, string.Empty);

        var safeName = SanitizeFileName($"{cv.CvApplication.Space.FullName}_{cv.CvApplication.EmployerName}_CV_v{cv.Version}");
        return (false, false, cv.PdfBytes, $"{safeName}.pdf");
    }

    public async Task<(bool Forbidden, bool NotFound)> DeleteVersionAsync(
        Guid spaceId,
        Guid applicationId,
        Guid cvId,
        Guid callerUserId,
        bool isOp)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false);

        var cv = await _dbContext.GeneratedCvs
            .Include(c => c.CvApplication)
            .FirstOrDefaultAsync(c =>
                c.Id == cvId &&
                c.CvApplicationId == applicationId &&
                c.CvApplication.SpaceId == spaceId);

        if (cv is null)
            return (false, true);

        _dbContext.GeneratedCvs.Remove(cv);
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        return (false, false);
    }

    public async Task<(bool Forbidden, bool AppNotFound, GeneratedCvSummaryDto? Cv)> EnqueueGenerationAsync(
        Guid spaceId,
        Guid applicationId,
        Guid callerUserId,
        bool isOp,
        string? customInstructions)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, null);

        var app = await _dbContext.CvApplications
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.SpaceId == spaceId);

        if (app is null)
            return (false, true, null);

        var maxVersion = await _dbContext.GeneratedCvs
            .AsNoTracking()
            .Where(c => c.CvApplicationId == applicationId)
            .MaxAsync(c => (int?)c.Version) ?? 0;

        var entity = new GeneratedCv
        {
            Id = Guid.NewGuid(),
            CvApplicationId = applicationId,
            Version = maxVersion + 1,
            Status = GeneratedCvStatus.Pending,
            CustomInstructions = string.IsNullOrWhiteSpace(customInstructions) ? null : customInstructions.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        await _dbContext.GeneratedCvs.AddAsync(entity);
        await _dbContext.Context.SaveChangesAsync();

        var jobId = _backgroundJobClient.Enqueue<ICvGenerationService>(svc => svc.RunGenerationJobAsync(entity.Id));
        entity.HangfireJobId = jobId;
        await _dbContext.Context.SaveChangesAsync();
        _dbContext.Context.ChangeTracker.Clear();

        _logger.LogInformation("Enqueued CV generation job {JobId} for application {AppId} (GeneratedCv {CvId}, v{Version})",
            jobId, applicationId, entity.Id, entity.Version);

        return (false, false, new GeneratedCvSummaryDto(
            entity.Id,
            entity.CvApplicationId,
            entity.Version,
            entity.Status,
            entity.HangfireJobId,
            entity.CustomInstructions,
            entity.HeavyModelUsed,
            entity.WorkhorseModelUsed,
            false,
            false,
            entity.ErrorMessage,
            entity.CreatedAt,
            entity.CompletedAt));
    }

    /// <summary>
    /// Hangfire background job executing the two-tier Heavy -> Workhorse -> Playwright PDF pipeline.
    /// </summary>
    [AutomaticRetry(Attempts = 0)]
    public async Task RunGenerationJobAsync(Guid generatedCvId)
    {
        var cv = await _dbContext.GeneratedCvs
            .Include(c => c.CvApplication)
            .ThenInclude(a => a.Space)
            .FirstOrDefaultAsync(c => c.Id == generatedCvId);

        if (cv is null)
        {
            _logger.LogWarning("GeneratedCv {CvId} no longer exists; skipping job.", generatedCvId);
            return;
        }

        var app = cv.CvApplication;
        var space = app.Space;
        var sessionId = $"hireme-cv-app-{app.Id:N}";

        try
        {
            // Stage 1: Best-effort job URL fetch
            if (!string.IsNullOrWhiteSpace(app.JobUrl))
            {
                cv.Status = GeneratedCvStatus.FetchingJob;
                await _dbContext.Context.SaveChangesAsync();

                cv.ScrapedJobText = await _jobPageScraperService.TryFetchJobTextAsync(app.JobUrl);
                await _dbContext.Context.SaveChangesAsync();
            }

            // Stage 2: Heavy Model ("Architect") -> CV Blueprint JSON
            cv.Status = GeneratedCvStatus.Planning;
            var heavyConfig = await _aiProviderService.GetSlotConfigAsync(AiSlot.Heavy);
            cv.HeavyModelUsed = FormatModelLabel(heavyConfig);
            await _dbContext.Context.SaveChangesAsync();

            var heavyPrompt = BuildHeavyArchitectPrompt(space, app, cv.ScrapedJobText, cv.CustomInstructions);
            var heavyResult = await _aiProviderService.CompleteAsync(
                AiSlot.Heavy,
                new AiCompletionRequest(
                    SystemPrompt: HeavyArchitectSystemPrompt,
                    UserPrompt: heavyPrompt,
                    SessionId: sessionId));

            if (!heavyResult.Success || string.IsNullOrWhiteSpace(heavyResult.Content))
                throw new InvalidOperationException($"Heavy model failed: {heavyResult.ErrorMessage ?? "Empty response."}");

            cv.HeavyBlueprintJson = CleanJsonOutput(heavyResult.Content);
            await _dbContext.Context.SaveChangesAsync();

            // Stage 3: Workhorse Model ("Builder") -> Self-contained A4 HTML+CSS
            cv.Status = GeneratedCvStatus.Generating;
            var workhorseConfig = await _aiProviderService.GetSlotConfigAsync(AiSlot.Workhorse);
            cv.WorkhorseModelUsed = FormatModelLabel(workhorseConfig);
            await _dbContext.Context.SaveChangesAsync();

            var workhorsePrompt = BuildWorkhorsePrompt(space, app, cv.HeavyBlueprintJson);
            var workhorseResult = await _aiProviderService.CompleteAsync(
                AiSlot.Workhorse,
                new AiCompletionRequest(
                    SystemPrompt: WorkhorseBuilderSystemPrompt,
                    UserPrompt: workhorsePrompt,
                    SessionId: sessionId));

            if (!workhorseResult.Success || string.IsNullOrWhiteSpace(workhorseResult.Content))
                throw new InvalidOperationException($"Workhorse model failed: {workhorseResult.ErrorMessage ?? "Empty response."}");

            cv.RenderedHtml = ExtractHtmlDocument(workhorseResult.Content);
            await _dbContext.Context.SaveChangesAsync();

            // Stage 4: Playwright HTML -> A4 PDF
            cv.Status = GeneratedCvStatus.RenderingPdf;
            await _dbContext.Context.SaveChangesAsync();

            var (pdfBytes, pdfWarning) = await _cvPdfRendererService.RenderHtmlToPdfAsync(cv.RenderedHtml);
            cv.PdfBytes = pdfBytes;
            cv.ErrorMessage = pdfWarning; // Non-fatal warning if PDF couldn't render while HTML succeeded
            cv.Status = GeneratedCvStatus.Completed;
            cv.CompletedAt = DateTime.UtcNow;

            if (app.Status == CvApplicationStatus.Draft)
            {
                app.Status = CvApplicationStatus.Ready;
                app.UpdatedAt = DateTime.UtcNow;
            }

            await _dbContext.Context.SaveChangesAsync();
            _logger.LogInformation("CV generation completed for GeneratedCv {CvId} (v{Version}, hasPdf={HasPdf})",
                cv.Id, cv.Version, pdfBytes is { Length: > 0 });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CV generation failed for GeneratedCv {CvId}", generatedCvId);
            cv.Status = GeneratedCvStatus.Failed;
            cv.ErrorMessage = ex.Message;
            cv.CompletedAt = DateTime.UtcNow;
            await _dbContext.Context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Uses the Heavy Model to parse pasted raw CV / resume text into structured <see cref="SpaceProfileData"/>
    /// and draft reusable AI style guidance.
    /// </summary>
    public async Task<(bool Forbidden, bool NotFound, string ErrorMessage, AiAssistProfileResponse? Result)>
        AssistSpaceProfileAsync(
            Guid spaceId,
            Guid callerUserId,
            bool isOp,
            AiAssistProfileRequest request,
            CancellationToken cancellationToken = default)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, "You do not have access to this space.", null);

        var space = await _dbContext.Spaces.AsNoTracking().FirstOrDefaultAsync(s => s.Id == spaceId, cancellationToken);
        if (space is null)
            return (false, true, "Space not found.", null);

        if (string.IsNullOrWhiteSpace(request.RawCvText))
            return (false, false, "Please paste your existing CV or profile notes first.", null);

        var userPrompt = new StringBuilder();
        userPrompt.AppendLine($"Candidate Full Name: {space.FullName}");
        userPrompt.AppendLine($"Contact Email: {space.ContactEmail}");
        if (!string.IsNullOrWhiteSpace(request.DesiredStyleNotes))
        {
            userPrompt.AppendLine();
            userPrompt.AppendLine("Desired CV Style Preferences:");
            userPrompt.AppendLine(request.DesiredStyleNotes.Trim());
        }
        userPrompt.AppendLine();
        userPrompt.AppendLine("Raw CV / Career History Text:");
        userPrompt.AppendLine(request.RawCvText.Trim());

        var aiResult = await _aiProviderService.CompleteAsync(
            request.ModelSlot,
            new AiCompletionRequest(
                SystemPrompt: ProfileExtractionSystemPrompt,
                UserPrompt: userPrompt.ToString(),
                SessionId: $"hireme-profile-assist-{spaceId:N}"),
            cancellationToken);

        if (!aiResult.Success || string.IsNullOrWhiteSpace(aiResult.Content))
            return (false, false, aiResult.ErrorMessage ?? $"{request.ModelSlot} model failed to parse profile data.", null);

        try
        {
            var cleanedJson = CleanJsonOutput(aiResult.Content);
            using var doc = JsonDocument.Parse(cleanedJson);
            var root = doc.RootElement;

            SpaceProfileData profileData;
            if (root.TryGetProperty("profileData", out var profileProp))
                profileData = JsonSerializer.Deserialize<SpaceProfileData>(profileProp.GetRawText(), JsonOptions)
                              ?? new SpaceProfileData();
            else
                profileData = JsonSerializer.Deserialize<SpaceProfileData>(cleanedJson, JsonOptions)
                              ?? new SpaceProfileData();

            profileData = SpaceService.NormalizeProfilePhones(profileData);

            var styleGuidance = root.TryGetProperty("aiStyleGuidance", out var styleProp) &&
                                styleProp.ValueKind == JsonValueKind.String
                ? styleProp.GetString() ?? space.AiStyleGuidance
                : space.AiStyleGuidance;

            return (false, false, string.Empty, new AiAssistProfileResponse(profileData, styleGuidance));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize {Slot} model profile assist output.", request.ModelSlot);
            return (false, false, $"{request.ModelSlot} model returned invalid JSON: {ex.Message}", null);
        }
    }

    /// <summary>
    /// Interactive chat assistant that can inspect and directly edit a Space's profile data
    /// using either the Heavy or Workhorse AI slot.
    /// </summary>
    public async Task<(bool Forbidden, bool NotFound, string ErrorMessage, AiChatEditProfileResponse? Result)>
        ChatEditSpaceProfileAsync(
            Guid spaceId,
            Guid callerUserId,
            bool isOp,
            AiChatEditProfileRequest request,
            CancellationToken cancellationToken = default)
    {
        var level = await _spaceService.GetAccessLevelAsync(spaceId, callerUserId, isOp);
        if (!SpaceService.CanAccess(level))
            return (true, false, "You do not have access to this space.", null);

        var spaceExists = await _dbContext.Spaces.AsNoTracking().AnyAsync(s => s.Id == spaceId, cancellationToken);
        if (!spaceExists)
            return (false, true, "Space not found.", null);

        if (string.IsNullOrWhiteSpace(request.Message))
            return (false, false, "Message cannot be empty.", null);

        var currentProfile = SpaceService.NormalizeProfilePhones(request.ProfileData ?? new SpaceProfileData());
        var currentStatePayload = new
        {
            name = request.Name,
            fullName = request.FullName,
            description = request.Description ?? string.Empty,
            contactEmail = request.ContactEmail,
            aiStyleGuidance = request.AiStyleGuidance,
            profileData = currentProfile
        };

        var sb = new StringBuilder();
        sb.AppendLine("=== CURRENT SPACE PROFILE STATE (JSON) ===");
        sb.AppendLine(JsonSerializer.Serialize(currentStatePayload, JsonOptions));

        if (request.History is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("=== RECENT CONVERSATION HISTORY ===");
            foreach (var turn in request.History.TakeLast(12))
            {
                if (string.IsNullOrWhiteSpace(turn.Content))
                    continue;
                var speaker = turn.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "Assistant" : "User";
                sb.AppendLine($"{speaker}: {turn.Content.Trim()}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== LATEST USER MESSAGE ===");
        sb.AppendLine(request.Message.Trim());

        var slotConfig = await _aiProviderService.GetSlotConfigAsync(request.ModelSlot);
        var modelUsed = FormatModelLabel(slotConfig);

        var aiResult = await _aiProviderService.CompleteAsync(
            request.ModelSlot,
            new AiCompletionRequest(
                SystemPrompt: ProfileChatEditSystemPrompt,
                UserPrompt: sb.ToString(),
                SessionId: $"hireme-profile-chat-{spaceId:N}"),
            cancellationToken);

        if (!aiResult.Success || string.IsNullOrWhiteSpace(aiResult.Content))
            return (false, false, aiResult.ErrorMessage ?? $"{request.ModelSlot} model failed to respond.", null);

        try
        {
            var cleanedJson = CleanJsonOutput(aiResult.Content);
            using var doc = JsonDocument.Parse(cleanedJson);
            var root = doc.RootElement;

            var reply = root.TryGetProperty("reply", out var replyProp) && replyProp.ValueKind == JsonValueKind.String
                ? replyProp.GetString() ?? "Done."
                : "Updated your profile.";

            var didModify = root.TryGetProperty("didModifyData", out var modProp) &&
                            modProp.ValueKind == JsonValueKind.True;

            var changesSummary = new List<string>();
            if (root.TryGetProperty("changesSummary", out var summaryProp) &&
                summaryProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in summaryProp.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        changesSummary.Add(item.GetString()!.Trim());
                }
            }

            if (!didModify)
            {
                return (false, false, string.Empty, new AiChatEditProfileResponse(
                    Reply: reply,
                    DidModifyData: false,
                    ChangesSummary: changesSummary,
                    ModelUsed: modelUsed,
                    Name: request.Name,
                    FullName: request.FullName,
                    Description: request.Description,
                    ContactEmail: request.ContactEmail,
                    ProfileData: currentProfile,
                    AiStyleGuidance: request.AiStyleGuidance));
            }

            var updatedName = GetOptionalString(root, "name") ?? request.Name;
            var updatedFullName = GetOptionalString(root, "fullName") ?? request.FullName;
            var updatedDescription = root.TryGetProperty("description", out var descProp)
                ? (descProp.ValueKind == JsonValueKind.Null ? null : descProp.GetString())
                : request.Description;
            var updatedEmail = GetOptionalString(root, "contactEmail") ?? request.ContactEmail;
            var updatedGuidance = GetOptionalString(root, "aiStyleGuidance") ?? request.AiStyleGuidance;

            SpaceProfileData updatedProfile = currentProfile;
            if (root.TryGetProperty("profileData", out var profileProp) &&
                profileProp.ValueKind == JsonValueKind.Object)
            {
                updatedProfile = JsonSerializer.Deserialize<SpaceProfileData>(profileProp.GetRawText(), JsonOptions)
                                 ?? currentProfile;
            }

            updatedProfile = SpaceService.NormalizeProfilePhones(updatedProfile);

            return (false, false, string.Empty, new AiChatEditProfileResponse(
                Reply: reply,
                DidModifyData: true,
                ChangesSummary: changesSummary,
                ModelUsed: modelUsed,
                Name: updatedName,
                FullName: updatedFullName,
                Description: updatedDescription,
                ContactEmail: updatedEmail,
                ProfileData: updatedProfile,
                AiStyleGuidance: updatedGuidance));
        }
        catch (JsonException)
        {
            // Graceful fallback if the model answered conversationally without JSON wrapper.
            return (false, false, string.Empty, new AiChatEditProfileResponse(
                Reply: aiResult.Content.Trim(),
                DidModifyData: false,
                ChangesSummary: [],
                ModelUsed: modelUsed,
                Name: request.Name,
                FullName: request.FullName,
                Description: request.Description,
                ContactEmail: request.ContactEmail,
                ProfileData: currentProfile,
                AiStyleGuidance: request.AiStyleGuidance));
        }
    }

    private static string? GetOptionalString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string BuildHeavyArchitectPrompt(
        Space space,
        CvApplication app,
        string? scrapedJobText,
        string? customInstructions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== CANDIDATE MASTER PROFILE ===");
        sb.AppendLine($"Full Name: {space.FullName}");
        sb.AppendLine($"Contact Email: {space.ContactEmail}");
        sb.AppendLine($"Space AI Style Guidance: {space.AiStyleGuidance}");
        sb.AppendLine("Profile Data JSON:");
        sb.AppendLine(space.ProfileDataJson);
        sb.AppendLine();
        sb.AppendLine("=== TARGET EMPLOYER & ROLE ===");
        sb.AppendLine($"Employer: {app.EmployerName}");
        sb.AppendLine($"Job Title: {app.JobTitle}");
        if (!string.IsNullOrWhiteSpace(app.Location)) sb.AppendLine($"Location: {app.Location}");
        if (!string.IsNullOrWhiteSpace(app.SalaryRange)) sb.AppendLine($"Salary Range: {app.SalaryRange}");
        if (!string.IsNullOrWhiteSpace(app.JobUrl)) sb.AppendLine($"Job URL: {app.JobUrl}");
        if (!string.IsNullOrWhiteSpace(app.JobDescription))
        {
            sb.AppendLine("Job Description:");
            sb.AppendLine(app.JobDescription);
        }
        if (!string.IsNullOrWhiteSpace(scrapedJobText))
        {
            sb.AppendLine("Fetched Job Page Content:");
            sb.AppendLine(scrapedJobText);
        }
        if (!string.IsNullOrWhiteSpace(app.EmployerNotes))
        {
            sb.AppendLine("Employer & Tailoring Notes:");
            sb.AppendLine(app.EmployerNotes);
        }
        if (!string.IsNullOrWhiteSpace(customInstructions))
        {
            sb.AppendLine();
            sb.AppendLine("=== USER REGENERATION / EXTRA INSTRUCTIONS ===");
            sb.AppendLine(customInstructions);
        }

        return sb.ToString();
    }

    private static string BuildWorkhorsePrompt(Space space, CvApplication app, string heavyBlueprintJson)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Candidate Full Name: {space.FullName}");
        sb.AppendLine($"Candidate Email: {space.ContactEmail}");
        sb.AppendLine($"Target Employer: {app.EmployerName} — {app.JobTitle}");
        sb.AppendLine();
        sb.AppendLine("=== ARCHITECT BLUEPRINT & TAILORED CONTENT (FOLLOW CLOSELY) ===");
        sb.AppendLine(heavyBlueprintJson);
        sb.AppendLine();
        sb.AppendLine("Generate the complete, self-contained A4 HTML+CSS CV document now. Output ONLY raw HTML starting with <!DOCTYPE html>.");
        return sb.ToString();
    }

    private static string FormatModelLabel(AiSlotConfig config) =>
        string.IsNullOrWhiteSpace(config.Model)
            ? config.Provider.ToString()
            : $"{config.Provider}:{config.Model}";

    private static string CleanJsonOutput(string raw)
    {
        var trimmed = raw.Trim();
        var fenceMatch = MarkdownFenceRegex().Match(trimmed);
        if (fenceMatch.Success)
            trimmed = fenceMatch.Groups[1].Value.Trim();

        var firstBrace = trimmed.IndexOf('{');
        var lastBrace = trimmed.LastIndexOf('}');
        if (firstBrace >= 0 && lastBrace > firstBrace)
            return trimmed[firstBrace..(lastBrace + 1)];

        return trimmed;
    }

    private static string ExtractHtmlDocument(string raw)
    {
        var trimmed = raw.Trim();
        var fenceMatch = MarkdownFenceRegex().Match(trimmed);
        if (fenceMatch.Success)
            trimmed = fenceMatch.Groups[1].Value.Trim();

        var docTypeIdx = trimmed.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
        if (docTypeIdx >= 0)
            trimmed = trimmed[docTypeIdx..];
        else
        {
            var htmlIdx = trimmed.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
            if (htmlIdx >= 0)
                trimmed = trimmed[htmlIdx..];
        }

        var closingHtmlIdx = trimmed.LastIndexOf("</html>", StringComparison.OrdinalIgnoreCase);
        if (closingHtmlIdx >= 0)
            trimmed = trimmed[..(closingHtmlIdx + "</html>".Length)];

        return trimmed;
    }

    private static string SanitizeFileName(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(input.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return CollapseUnderscoreRegex().Replace(cleaned, "_").Trim('_');
    }

    private const string HeavyArchitectSystemPrompt = """
        You are a senior career strategist and CV architect.
        Your job is to inspect a candidate's master profile and a target employer's job posting, then produce a crisp, strictly factual JSON CV Blueprint that instructs a builder AI exactly what content and visual design to render.

        RULES:
        1. NEVER fabricate employers, degrees, dates, certifications, or skills the candidate does not possess.
        2. Prioritize and tailor wording, impact bullets, keywords, and section ordering to the target employer.
        3. Respect the candidate's Space AI Style Guidance and any Extra Instructions.
        4. Respond with ONLY valid JSON (no prose outside the JSON) matching this structure:
        {
          "tailoredHeadline": "string",
          "tailoredSummary": "2-4 sentence tailored summary",
          "contact": {
            "fullName": "string",
            "email": "string",
            "phones": ["string"],
            "location": "string",
            "website": "string",
            "linkedIn": "string",
            "gitHub": "string"
          },
          "visualStyle": {
            "layout": "single-column | two-column-left-sidebar | two-column-right-sidebar",
            "targetPages": 1,
            "primaryColor": "#1e293b",
            "accentColor": "#2563eb",
            "surfaceColor": "#f8fafc",
            "fontStack": "system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif",
            "density": "compact | balanced | airy",
            "styleNotes": "Specific visual styling directives for the HTML/CSS builder"
          },
          "keywordsEmphasized": ["string"],
          "skillGroups": [
            { "category": "Backend", "items": ["C#", ".NET"] }
          ],
          "experience": [
            {
              "company": "string",
              "role": "string",
              "location": "string",
              "period": "2023 – Present",
              "bullets": ["Quantified, tailored bullet"]
            }
          ],
          "projects": [
            { "name": "string", "url": "string", "technologies": "string", "summary": "string" }
          ],
          "education": [
            { "institution": "string", "degree": "string", "period": "string", "details": "string" }
          ],
          "certifications": [
            { "name": "string", "issuer": "string", "date": "string" }
          ],
          "languages": [
            { "name": "string", "proficiency": "string" }
          ],
          "builderDirectives": "Clear layout and formatting instructions for the HTML+CSS Workhorse model"
        }
        """;

    private const string WorkhorseBuilderSystemPrompt = """
        You are an expert print-focused HTML & CSS resume designer.
        Follow the provided CV Architect Blueprint faithfully to produce a polished, modern, ATS-friendly, self-contained HTML+CSS CV ready for A4 PDF export.

        STRICT TECHNICAL CONTRACT:
        1. Output ONLY a single complete HTML document starting with <!DOCTYPE html> and ending with </html>. No markdown fences, no commentary.
        2. Use ZERO external JavaScript and ZERO external CSS/image dependencies (use clean system/web-safe font stacks so headless PDF rendering is instant and reliable).
        3. Include exact print CSS rules:
           - @page { size: A4; margin: 0; }
           - * { box-sizing: border-box; }
           - html, body { margin: 0; padding: 0; background: #ffffff; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
           - Wrap the CV in a container sized to width: 210mm; min-height: 297mm; margin: 0 auto; with clean inner padding (e.g., 14mm–16mm) so margins look sharp on A4 paper.
           - Add break-inside: avoid; on individual job/project/education entries so entries never split awkwardly across pages.
        4. Keep typography crisp (body 9.5pt–10.5pt, clear visual hierarchy, generous line-height ~1.4, balanced whitespace) and honor the blueprint's targetPages, layout, primaryColor, accentColor, and styleNotes.
        5. Omit any empty contact fields or empty sections cleanly.
        """;

    private const string ProfileExtractionSystemPrompt = """
        You are a meticulous CV parser and career strategist.
        Extract the candidate's raw resume/career notes into clean structured JSON without inventing facts, and draft concise reusable CV style guidance.

        Return ONLY valid JSON matching this exact schema:
        {
          "profileData": {
            "headline": "string",
            "phones": ["string"],
            "location": "string",
            "website": "string",
            "linkedIn": "string",
            "gitHub": "string",
            "summary": "string",
            "experience": [
              {
                "company": "string",
                "role": "string",
                "location": "string",
                "startDate": "string",
                "endDate": "string",
                "isCurrent": false,
                "description": "string",
                "highlights": ["string"]
              }
            ],
            "education": [
              {
                "institution": "string",
                "degree": "string",
                "fieldOfStudy": "string",
                "startDate": "string",
                "endDate": "string",
                "details": "string"
              }
            ],
            "skills": ["string"],
            "projects": [
              {
                "name": "string",
                "url": "string",
                "technologies": "string",
                "description": "string"
              }
            ],
            "languages": [
              { "name": "string", "proficiency": "string" }
            ],
            "certifications": [
              { "name": "string", "issuer": "string", "date": "string" }
            ],
            "additionalNotes": "string"
          },
          "aiStyleGuidance": "Concise visual layout, tone, and emphasis guidance for future CV generations"
        }
        """;

    private const string ProfileChatEditSystemPrompt = """
        You are an interactive AI profile editor for HireMe! helping a user inspect, refine, and edit their Space (candidate profile) data.
        You receive the current Space state in JSON, recent chat history, and the user's latest message.

        RULES:
        1. If the user asks to add, edit, rewrite, reorganize, or delete any part of their Space data (basics, phones, links, summary, experience, education, skills, projects, languages, certifications, additionalNotes, or aiStyleGuidance), set "didModifyData": true and return the COMPLETE updated fields preserving all untouched existing entries accurately!
        2. NEVER invent fake employers, degrees, dates, or credentials. Only add facts the user gave you or improve phrasing/structure of existing facts.
        3. If the user is only asking a question or asking for feedback without requesting edits, set "didModifyData": false and answer helpfully in "reply".
        4. Respond with ONLY valid JSON matching this schema:
        {
          "reply": "Clear, concise conversational response explaining what you did or answering their question",
          "didModifyData": true,
          "changesSummary": ["Short bullet of each change made"],
          "name": "string",
          "fullName": "string",
          "description": "string or null",
          "contactEmail": "string",
          "aiStyleGuidance": "string",
          "profileData": {
            "headline": "string",
            "phones": ["string"],
            "location": "string",
            "website": "string",
            "linkedIn": "string",
            "gitHub": "string",
            "summary": "string",
            "experience": [
              {
                "company": "string",
                "role": "string",
                "location": "string",
                "startDate": "string",
                "endDate": "string",
                "isCurrent": false,
                "description": "string",
                "highlights": ["string"]
              }
            ],
            "education": [
              {
                "institution": "string",
                "degree": "string",
                "fieldOfStudy": "string",
                "startDate": "string",
                "endDate": "string",
                "details": "string"
              }
            ],
            "skills": ["string"],
            "projects": [
              {
                "name": "string",
                "url": "string",
                "technologies": "string",
                "description": "string"
              }
            ],
            "languages": [
              { "name": "string", "proficiency": "string" }
            ],
            "certifications": [
              { "name": "string", "issuer": "string", "date": "string" }
            ],
            "additionalNotes": "string"
          }
        }
        """;

    [GeneratedRegex(@"```(?:json|html)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdownFenceRegex();

    [GeneratedRegex(@"_+", RegexOptions.Compiled)]
    private static partial Regex CollapseUnderscoreRegex();
}
