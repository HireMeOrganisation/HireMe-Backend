using HireMe.Extensions;
using HireMe.Services.AvatarManager;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]")]
public class AvatarController : ControllerBase
{
    private readonly IAvatarManagerService _avatarManagerService;
    private readonly IRequestDataService _requestDataService;
    private readonly IConfiguration _configuration;

    public AvatarController(IAvatarManagerService avatarManagerService, IRequestDataService requestDataService, IConfiguration configuration)
    {
        _avatarManagerService = avatarManagerService;
        _requestDataService = requestDataService;
        _configuration = configuration;
    }

    [HttpGet("{userId:guid}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(byte[]), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserAvatar(Guid userId)
    {
        var avatarData = await _avatarManagerService.GetUserAvatar(userId);

        if (avatarData is null)
            return NotFound();

        return File(avatarData, "image/png");
    }

    [HttpPost("[action]")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetUserAvatar(IFormFile? avatarFile)
    {
        if (avatarFile is null || avatarFile.Length == 0)
            return BadRequest(new ProblemDetails{Title = "Error", Detail = "No file uploaded."});

        if(!avatarFile.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ProblemDetails{Title = "Error", Detail = "Uploaded file is not a valid image."});

        var maxFileSizeInKb = _configuration.GetValue<int?>("MaxAvatarFileSizeInKilobytes") ?? 12288; // Default to 12 MB if not set in configuration

        if (avatarFile.Length > maxFileSizeInKb * 1024)
            return BadRequest(new ProblemDetails{Title = "Error", Detail = $"File size exceeds the maximum limit of {maxFileSizeInKb} KB."});

        var imageData = await avatarFile.ToByteArray();

        var userId = _requestDataService.ValidatedUser!.Id;

        await _avatarManagerService.SetUserAvatar(Guid.Parse(userId), imageData);

        return Ok();
    }
}