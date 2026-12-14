using HireMe.Data.Entities;
using HireMe.Services.Ai;
using HireMe.Services.Configurator;
using HireMe.Services.CvGeneration;
using HireMe.Services.CvTracker;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("Spaces/{spaceId:guid}/CvTracker")]
public class CvTrackerController : ControllerBase
{
    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif"
    };

    private static readonly HashSet<string> SupportedDocExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".txt", ".zip"
    };

    private readonly ICvTrackerService _cvTrackerService;
    private readonly ICvGenerationService _cvGenerationService;
    private readonly IProfileFileExtractorService _profileFileExtractorService;
    private readonly IConfiguratorService _configuratorService;
    private readonly IRequestDataService _requestDataService;

    public CvTrackerController(
        ICvTrackerService cvTrackerService,
        ICvGenerationService cvGenerationService,
        IProfileFileExtractorService profileFileExtractorService,
        IConfiguratorService configuratorService,
        IRequestDataService requestDataService)
    {
        _cvTrackerService = cvTrackerService;
        _cvGenerationService = cvGenerationService;
        _profileFileExtractorService = profileFileExtractorService;
        _configuratorService = configuratorService;
        _requestDataService = requestDataService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<CvApplicationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        Guid spaceId,
        [FromQuery] CvApplicationStatus? status = null,
        [FromQuery] string? search = null)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, applications) = await _cvTrackerService.ListAsync(spaceId, userId, isOp, status, search);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        return Ok(applications);
    }

    [HttpGet("{applicationId:guid}")]
    [ProducesResponseType(typeof(CvApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid spaceId, Guid applicationId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, application) =
            await _cvTrackerService.GetByIdAsync(spaceId, applicationId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Application not found." });

        return Ok(application);
    }

    [HttpPost]
    [ProducesResponseType(typeof(CvApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Create(Guid spaceId, [FromBody] CreateCvApplicationRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, errorMessage, application) =
            await _cvTrackerService.CreateAsync(spaceId, userId, isOp, request);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(application);
    }

    [HttpPost("AiExtractListing")]
    [Consumes("multipart/form-data")]
    [DisableRequestSizeLimit]
    [RequestFormLimits(MultipartBodyLengthLimit = long.MaxValue)]
    [ProducesResponseType(typeof(AiExtractListingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AiExtractListing(
        Guid spaceId,
        [FromForm] string? url = null,
        [FromForm] string? rawText = null,
        [FromForm] List<IFormFile>? files = null,
        [FromForm] AiSlot modelSlot = AiSlot.Heavy,
        CancellationToken cancellationToken = default)
    {
        var (userId, isOp) = GetCurrentUser();

        var maxMb = await _configuratorService.GetInt(DefinedSettings.MaxProfileImportFileSizeMb, 25);
        long? maxBytes = maxMb > 0 ? maxMb * 1024L * 1024L : null;

        var screenshots = new List<AiImageAttachment>();
        var docFiles = new List<IFormFile>();

        if (files is { Count: > 0 })
        {
            foreach (var file in files)
            {
                if (file.Length == 0)
                    continue;

                if (maxBytes.HasValue && file.Length > maxBytes.Value)
                {
                    return BadRequest(new ProblemDetails
                    {
                        Title = "File Too Large",
                        Detail = $"File '{file.FileName}' exceeds the configured {maxMb} MB limit."
                    });
                }

                var ext = Path.GetExtension(file.FileName);
                var isImage = SupportedImageExtensions.Contains(ext) ||
                              (file.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ?? false);

                if (isImage)
                {
                    await using var ms = new MemoryStream();
                    await file.CopyToAsync(ms, cancellationToken);
                    var mime = ResolveImageContentType(ext, file.ContentType);
                    screenshots.Add(new AiImageAttachment(file.FileName, mime, ms.ToArray()));
                }
                else if (SupportedDocExtensions.Contains(ext))
                {
                    docFiles.Add(file);
                }
                else
                {
                    return BadRequest(new ProblemDetails
                    {
                        Title = "Unsupported File",
                        Detail = $"Unsupported file '{file.FileName}'. Upload screenshots (PNG, JPG, WEBP, GIF) or PDF/TXT/ZIP files."
                    });
                }
            }
        }

        var combinedTextParts = new List<string>();
        var virtualDocuments = new List<ExtractedVirtualDocument>();
        if (docFiles.Count > 0)
        {
            var (extractOk, extractError, docs) =
                await _profileFileExtractorService.ExtractDocumentsFromUploadsAsync(docFiles, cancellationToken);

            if (!extractOk)
                return BadRequest(new ProblemDetails { Title = "File Import Error", Detail = extractError });

            virtualDocuments.AddRange(docs);
            var excerpt = ProfileFileExtractorService.BuildCombinedExcerpt(docs);
            if (!string.IsNullOrWhiteSpace(excerpt))
                combinedTextParts.Add(excerpt);
        }

        if (!string.IsNullOrWhiteSpace(rawText))
        {
            var trimmedRaw = rawText.Trim();
            combinedTextParts.Add(trimmedRaw);
            virtualDocuments.Add(new ExtractedVirtualDocument("pasted_listing.txt", "txt", [], trimmedRaw));
        }

        var combinedRawText = combinedTextParts.Count > 0 ? string.Join("\n\n", combinedTextParts) : null;

        var (forbidden, notFound, errorMessage, result) =
            await _cvGenerationService.ExtractJobListingAsync(
                spaceId,
                userId,
                isOp,
                url,
                combinedRawText,
                screenshots,
                modelSlot,
                cancellationToken,
                virtualDocuments);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage) || result is null)
            return BadRequest(new ProblemDetails { Title = "Extraction Failed", Detail = errorMessage });

        return Ok(result);
    }

    private static string ResolveImageContentType(string ext, string? reportedContentType)
    {
        if (!string.IsNullOrWhiteSpace(reportedContentType) &&
            reportedContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return reportedContentType;

        return ext.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/png"
        };
    }

    [HttpPut("{applicationId:guid}")]
    [ProducesResponseType(typeof(CvApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        Guid spaceId,
        Guid applicationId,
        [FromBody] UpdateCvApplicationRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, errorMessage, application) =
            await _cvTrackerService.UpdateAsync(spaceId, applicationId, userId, isOp, request);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(application);
    }

    [HttpPatch("{applicationId:guid}/Status")]
    [ProducesResponseType(typeof(CvApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStatus(
        Guid spaceId,
        Guid applicationId,
        [FromBody] UpdateCvApplicationStatusRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, application) =
            await _cvTrackerService.UpdateStatusAsync(spaceId, applicationId, userId, isOp, request.Status);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Application not found." });

        return Ok(application);
    }

    [HttpDelete("{applicationId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid spaceId, Guid applicationId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden) = await _cvTrackerService.DeleteAsync(spaceId, applicationId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Application not found." });

        return Ok();
    }

    [HttpGet("{applicationId:guid}/Cvs")]
    [ProducesResponseType(typeof(List<GeneratedCvSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListCvs(Guid spaceId, Guid applicationId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, appNotFound, cvs) =
            await _cvGenerationService.ListForApplicationAsync(spaceId, applicationId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (appNotFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Application not found." });

        return Ok(cvs);
    }

    [HttpGet("{applicationId:guid}/Cvs/{cvId:guid}")]
    [ProducesResponseType(typeof(GeneratedCvDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCvDetail(Guid spaceId, Guid applicationId, Guid cvId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, cv) =
            await _cvGenerationService.GetDetailAsync(spaceId, applicationId, cvId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Generated CV not found." });

        return Ok(cv);
    }

    [HttpPost("{applicationId:guid}/GenerateCv")]
    [ProducesResponseType(typeof(GeneratedCvSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateCv(
        Guid spaceId,
        Guid applicationId,
        [FromBody] EnqueueCvGenerationRequest? request = null)
    {
        var (userId, isOp) = GetCurrentUser();
        var mode = request?.Mode
            ?? (request?.UseWorkhorseOnly == true ? CvGenerationMode.WorkhorseOnly : CvGenerationMode.TwoTier);
        var includePhoto = request?.IncludePhoto ?? true;

        var (forbidden, appNotFound, cv) = await _cvGenerationService.EnqueueGenerationAsync(
            spaceId,
            applicationId,
            userId,
            isOp,
            request?.CustomInstructions,
            mode,
            includePhoto);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (appNotFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Application not found." });

        return Ok(cv);
    }

    [HttpGet("{applicationId:guid}/Cvs/{cvId:guid}/Download")]
    [ProducesResponseType(typeof(byte[]), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadCvPdf(Guid spaceId, Guid applicationId, Guid cvId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, pdfBytes, fileName) =
            await _cvGenerationService.GetPdfDownloadAsync(spaceId, applicationId, cvId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound || pdfBytes is null)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Rendered PDF not found for this CV version." });

        return File(pdfBytes, "application/pdf", fileName);
    }

    [HttpDelete("{applicationId:guid}/Cvs/{cvId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteCv(Guid spaceId, Guid applicationId, Guid cvId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound) =
            await _cvGenerationService.DeleteVersionAsync(spaceId, applicationId, cvId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Generated CV not found." });

        return Ok();
    }

    private (Guid UserId, bool IsOp) GetCurrentUser() =>
        (Guid.Parse(_requestDataService.ValidatedUser!.Id), _requestDataService.IsOp);
}
