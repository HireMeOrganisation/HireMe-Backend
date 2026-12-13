using HireMe.Data.Entities;
using HireMe.Services.CvTracker;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("Spaces/{spaceId:guid}/CvTracker")]
public class CvTrackerController : ControllerBase
{
    private readonly ICvTrackerService _cvTrackerService;
    private readonly IRequestDataService _requestDataService;

    public CvTrackerController(ICvTrackerService cvTrackerService, IRequestDataService requestDataService)
    {
        _cvTrackerService = cvTrackerService;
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

    private (Guid UserId, bool IsOp) GetCurrentUser() =>
        (Guid.Parse(_requestDataService.ValidatedUser!.Id), _requestDataService.IsOp);
}
