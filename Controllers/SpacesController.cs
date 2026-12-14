using HireMe.Attributes;
using HireMe.Services.Ai;
using HireMe.Services.Configurator;
using HireMe.Services.CvGeneration;
using HireMe.Services.RequestData;
using HireMe.Services.Spaces;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]")]
public class SpacesController : ControllerBase
{
    private readonly ISpaceService _spaceService;
    private readonly ICvGenerationService _cvGenerationService;
    private readonly IProfileFileExtractorService _profileFileExtractorService;
    private readonly IConfiguratorService _configuratorService;
    private readonly IRequestDataService _requestDataService;

    public SpacesController(
        ISpaceService spaceService,
        ICvGenerationService cvGenerationService,
        IProfileFileExtractorService profileFileExtractorService,
        IConfiguratorService configuratorService,
        IRequestDataService requestDataService)
    {
        _spaceService = spaceService;
        _cvGenerationService = cvGenerationService;
        _profileFileExtractorService = profileFileExtractorService;
        _configuratorService = configuratorService;
        _requestDataService = requestDataService;
    }

    [HttpGet("My")]
    [ProducesResponseType(typeof(List<SpaceSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> My([FromQuery] string? search = null)
    {
        var (userId, isOp) = GetCurrentUser();
        var spaces = await _spaceService.GetMySpacesAsync(userId, isOp, search);
        return Ok(spaces);
    }

    [HttpGet("All")]
    [OpRequired]
    [ProducesResponseType(typeof(List<SpaceSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> All([FromQuery] string? search = null)
    {
        var (userId, _) = GetCurrentUser();
        var spaces = await _spaceService.GetAllSpacesAsync(userId, search);
        return Ok(spaces);
    }

    [HttpPost("Create")]
    [ProducesResponseType(typeof(SpaceDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CreateSpaceRequest request)
    {
        var (userId, _) = GetCurrentUser();
        var (success, errorMessage, space) = await _spaceService.CreateSpaceAsync(userId, request);
        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(space);
    }

    [HttpGet("{spaceId:guid}")]
    [ProducesResponseType(typeof(SpaceDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid spaceId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, space) = await _spaceService.GetSpaceDetailAsync(spaceId, userId, isOp);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Space not found." });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        return Ok(space);
    }

    [HttpPut("{spaceId:guid}/Data")]
    [ProducesResponseType(typeof(SpaceDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateData(Guid spaceId, [FromBody] UpdateSpaceDataRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, errorMessage, space) =
            await _spaceService.UpdateSpaceDataAsync(spaceId, userId, isOp, request);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(space);
    }

    [HttpPost("{spaceId:guid}/AiAssistProfile")]
    [ProducesResponseType(typeof(AiAssistProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AiAssistProfile(
        Guid spaceId,
        [FromBody] AiAssistProfileRequest request,
        CancellationToken cancellationToken)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, errorMessage, result) =
            await _cvGenerationService.AssistSpaceProfileAsync(spaceId, userId, isOp, request, cancellationToken);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage) || result is null)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(result);
    }

    [HttpPost("{spaceId:guid}/AiAssistProfileFromFiles")]
    [Consumes("multipart/form-data")]
    [DisableRequestSizeLimit]
    [RequestFormLimits(MultipartBodyLengthLimit = long.MaxValue)]
    [ProducesResponseType(typeof(AiAssistProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AiAssistProfileFromFiles(
        Guid spaceId,
        [FromForm] List<IFormFile>? files,
        [FromForm] string? rawCvText,
        [FromForm] string? desiredStyleNotes,
        [FromForm] AiSlot modelSlot = AiSlot.Heavy,
        CancellationToken cancellationToken = default)
    {
        var (userId, isOp) = GetCurrentUser();

        var combinedTextParts = new List<string>();
        var virtualDocuments = new List<ExtractedVirtualDocument>();
        if (files is { Count: > 0 })
        {
            var (extractOk, extractError, docs) =
                await _profileFileExtractorService.ExtractDocumentsFromUploadsAsync(files, cancellationToken);

            if (!extractOk)
                return BadRequest(new ProblemDetails { Title = "File Import Error", Detail = extractError });

            virtualDocuments.AddRange(docs);
            var excerpt = ProfileFileExtractorService.BuildCombinedExcerpt(docs);
            if (!string.IsNullOrWhiteSpace(excerpt))
                combinedTextParts.Add(excerpt);
        }

        if (!string.IsNullOrWhiteSpace(rawCvText))
        {
            var trimmedRaw = rawCvText.Trim();
            combinedTextParts.Add(trimmedRaw);
            virtualDocuments.Add(new ExtractedVirtualDocument("pasted_notes.txt", "txt", [], trimmedRaw));
        }

        var combinedRawText = string.Join("\n\n", combinedTextParts);
        if (string.IsNullOrWhiteSpace(combinedRawText) && virtualDocuments.Count == 0)
            return BadRequest(new ProblemDetails
            {
                Title = "No content found",
                Detail = "Upload at least one readable PDF, TXT, or ZIP file, or paste your CV text."
            });

        var (forbidden, notFound, errorMessage, result) =
            await _cvGenerationService.AssistSpaceProfileAsync(
                spaceId,
                userId,
                isOp,
                new AiAssistProfileRequest(combinedRawText, desiredStyleNotes, modelSlot),
                cancellationToken,
                virtualDocuments);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage) || result is null)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(result);
    }

    [HttpPost("{spaceId:guid}/AiChatEditProfile")]
    [ProducesResponseType(typeof(AiChatEditProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AiChatEditProfile(
        Guid spaceId,
        [FromBody] AiChatEditProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (!await _configuratorService.IsTruthy(DefinedSettings.EnableDirectAiProfileChat))
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Title = "Feature Disabled",
                    Detail = "Direct AI profile chat is currently disabled."
                });

        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, errorMessage, result) =
            await _cvGenerationService.ChatEditSpaceProfileAsync(spaceId, userId, isOp, request, cancellationToken);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage) || result is null)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(result);
    }

    [HttpDelete("{spaceId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid spaceId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, errorMessage) = await _spaceService.DeleteSpaceAsync(spaceId, userId, isOp);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        return Ok();
    }

    [HttpGet("{spaceId:guid}/Access")]
    [ProducesResponseType(typeof(SpaceAccessDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAccess(Guid spaceId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, access) = await _spaceService.GetSpaceAccessAsync(spaceId, userId, isOp);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Space not found." });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        return Ok(access);
    }

    [HttpPost("{spaceId:guid}/Access/AddMod")]
    [ProducesResponseType(typeof(SpaceAccessDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddMod(Guid spaceId, [FromBody] AddSpaceModRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, errorMessage, access) =
            await _spaceService.AddModAsync(spaceId, userId, isOp, request.UsernameOrEmail);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(access);
    }

    [HttpDelete("{spaceId:guid}/Access/{targetUserId:guid}")]
    [ProducesResponseType(typeof(SpaceAccessDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMod(Guid spaceId, Guid targetUserId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (found, forbidden, errorMessage, access) =
            await _spaceService.RemoveModAsync(spaceId, userId, isOp, targetUserId);

        if (!found)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(access);
    }

    private (Guid UserId, bool IsOp) GetCurrentUser() =>
        (Guid.Parse(_requestDataService.ValidatedUser!.Id), _requestDataService.IsOp);
}
