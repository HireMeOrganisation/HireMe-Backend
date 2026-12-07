using HireMe.Data.Dtos;
using HireMe.Services.Configurator;
using HireMe.Services.RequestData;
using HireMe.Services.UserManager;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]/[action]")]
public class AuthController : ControllerBase
{
    private readonly IUserManagerService _userManagerService;
    private readonly IRequestDataService _requestDataService;
    private readonly IConfiguratorService _configuratorService;
    private readonly ISelfUserManagerService _selfUserManagerService;

    public AuthController(IUserManagerService userManagerService, IRequestDataService requestDataService,
        IConfiguratorService configuratorService, ISelfUserManagerService selfUserManagerService)
    {
        _userManagerService = userManagerService;
        _requestDataService = requestDataService;
        _configuratorService = configuratorService;
        _selfUserManagerService = selfUserManagerService;
    }

    public record LoginRequest(string Email, string Password, bool ExtendedPeriod = false);
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var token = await _userManagerService.Login(request.Email, request.Password, request.ExtendedPeriod);

        if (token is null)
            return Unauthorized(new ProblemDetails{Title = "Error", Detail = "Invalid email or password."});

        return Ok(token.ToBase64());
    }

    [HttpGet]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Info()
    {
        return Task.FromResult<IActionResult>(Ok(_requestDataService.ValidatedUser));
    }

    public record PublicSettingsResponse(bool EnableUserRegistration, bool EnableUserLogin, bool EnableTurnstile, bool EnablePasswordReset);
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PublicSettingsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPublicSettings()
    {
        var settings = new PublicSettingsResponse(
            EnableUserRegistration: await _configuratorService.IsTruthy(DefinedSettings.EnableUserRegistration),
            EnableUserLogin: await _configuratorService.IsTruthy(DefinedSettings.EnableUserLogin),
            EnableTurnstile: await _configuratorService.IsTruthy(DefinedSettings.EnableTurnstile),
            EnablePasswordReset: await _configuratorService.IsTruthy(DefinedSettings.EnablePasswordReset)
        );

        return Ok(settings);
    }

    public record UpdateCredentialsRequest(string Username, string Email, string Password, string? NewPassword=null);
    public record UpdateCredentialsResponse(bool Success, string ResultMessage, string? NewToken=null);
    [HttpPost]
    [ProducesResponseType(typeof(UpdateCredentialsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateCredentials([FromBody] UpdateCredentialsRequest request){
        var (success, resultMessage, token) = await _selfUserManagerService.SelfUpdateUser(request.Username, request.Email, request.Password, request.NewPassword);

        if (!success)
            return BadRequest(new ProblemDetails{Title = "Error", Detail = resultMessage});

        return Ok(new UpdateCredentialsResponse(success, resultMessage, token?.ToBase64()));
    }
}