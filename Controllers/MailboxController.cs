using HireMe.Services.Mailbox;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("Spaces/{spaceId:guid}/Mailbox")]
public class MailboxController : ControllerBase
{
    private readonly IMailboxService _mailboxService;
    private readonly IRequestDataService _requestDataService;

    public MailboxController(IMailboxService mailboxService, IRequestDataService requestDataService)
    {
        _mailboxService = mailboxService;
        _requestDataService = requestDataService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(SpaceMailboxListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(
        Guid spaceId,
        [FromQuery] bool unreadOnly = false,
        [FromQuery] string? search = null)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, spaceNotFound, response) =
            await _mailboxService.ListAsync(spaceId, userId, isOp, unreadOnly, search);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (spaceNotFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Space not found." });

        return Ok(response);
    }

    [HttpGet("{emailId:guid}")]
    [ProducesResponseType(typeof(SpaceEmailDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid spaceId, Guid emailId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, email) = await _mailboxService.GetDetailAsync(spaceId, emailId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Email not found." });

        return Ok(email);
    }

    [HttpPatch("{emailId:guid}/Read")]
    [ProducesResponseType(typeof(SpaceEmailSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetRead(Guid spaceId, Guid emailId, [FromBody] SetEmailReadRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, email) =
            await _mailboxService.SetReadAsync(spaceId, emailId, userId, isOp, request.IsRead);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Email not found." });

        return Ok(email);
    }

    [HttpPatch("{emailId:guid}/LinkApplication")]
    [ProducesResponseType(typeof(SpaceEmailSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> LinkApplication(
        Guid spaceId,
        Guid emailId,
        [FromBody] LinkEmailApplicationRequest request)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound, errorMessage, email) =
            await _mailboxService.LinkApplicationAsync(spaceId, emailId, userId, isOp, request.CvApplicationId);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = errorMessage });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = errorMessage });

        if (!string.IsNullOrEmpty(errorMessage))
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(email);
    }

    [HttpPost("Sync")]
    [ProducesResponseType(typeof(SyncMailboxResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SyncNow(Guid spaceId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, result) = await _mailboxService.SyncNowAsync(spaceId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        return Ok(result);
    }

    [HttpDelete("{emailId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid spaceId, Guid emailId)
    {
        var (userId, isOp) = GetCurrentUser();
        var (forbidden, notFound) = await _mailboxService.DeleteAsync(spaceId, emailId, userId, isOp);

        if (forbidden)
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Forbidden", Detail = "You do not have access to this space." });

        if (notFound)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "Email not found." });

        return Ok();
    }

    private (Guid UserId, bool IsOp) GetCurrentUser() =>
        (Guid.Parse(_requestDataService.ValidatedUser!.Id), _requestDataService.IsOp);
}
