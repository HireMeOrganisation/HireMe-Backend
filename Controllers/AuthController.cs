using HireMe.Data.Dtos;
using HireMe.Services.Cloudflare;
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
    private readonly ICloudflareService _cloudflareService;
    private readonly IConfiguration _configuration;

    public AuthController(IUserManagerService userManagerService, IRequestDataService requestDataService,
        IConfiguratorService configuratorService, ISelfUserManagerService selfUserManagerService,
        ICloudflareService cloudflareService, IConfiguration configuration)
    {
        _userManagerService = userManagerService;
        _requestDataService = requestDataService;
        _configuratorService = configuratorService;
        _selfUserManagerService = selfUserManagerService;
        _cloudflareService = cloudflareService;
        _configuration = configuration;
    }

    public record LoginRequest(string Email, string Password, bool ExtendedPeriod = false);

    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var enableUserLogin = await _configuratorService.IsTruthy(DefinedSettings.EnableUserLogin);

        if (!enableUserLogin)
            return Unauthorized(new ProblemDetails { Title = "Error", Detail = "User login is currently disabled." });

        var token = await _userManagerService.Login(request.Email, request.Password, request.ExtendedPeriod);

        if (token is null)
            return Unauthorized(new ProblemDetails { Title = "Error", Detail = "Invalid email or password." });

        return Ok(token.ToBase64());
    }

    public record RegisterRequest(string Username, string Email, string Password, string? TurnstileToken=null, string? InviteCode=null);

    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var enableUserRegistration = await _configuratorService.IsTruthy(DefinedSettings.EnableUserRegistration);

        if (!enableUserRegistration)
            return Unauthorized(new ProblemDetails
                { Title = "Error", Detail = "User registration is currently disabled." });

        var enableInviteOnly = await _configuratorService.IsTruthy(DefinedSettings.EnableInviteOnly);

        if(enableInviteOnly)
        {
            var inviteCode = await _configuratorService.GetOrDefault(DefinedSettings.InviteOnlyCode);

            if (string.IsNullOrWhiteSpace(inviteCode) || request.InviteCode != inviteCode)
                return Unauthorized(new ProblemDetails
                    { Title = "Error", Detail = "Invalid or missing invite code." });
        }

        var usesTurnstile = await _configuratorService.IsTruthy(DefinedSettings.EnableTurnstile);

        if (usesTurnstile)
        {
            var (success, errorMessage) = await _cloudflareService.VerifyTurnstileToken(request.TurnstileToken);
            if (!success)
                return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });
        }

        var token = await _userManagerService.Register(request.Username, request.Email, request.Password);

        if (token is null)
            return BadRequest(new ProblemDetails
                { Title = "Error", Detail = "Registration failed. Please check your input and try again." });

        return Ok(token.ToBase64());
    }

    [HttpGet]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Info()
    {
        return Task.FromResult<IActionResult>(Ok(_requestDataService.ValidatedUser));
    }

    public record PublicSettingsResponse(
        bool EnableUserRegistration,
        bool EnableUserLogin,
        bool EnableTurnstile,
        bool EnablePasswordReset,
        bool EnableDirectAiProfileChat,
        bool EnableInviteOnly,
        int MaxProfileImportFileSizeMb,
        string TurnstileSiteKey);

    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PublicSettingsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPublicSettings()
    {
        var settings = new PublicSettingsResponse(
            EnableUserRegistration: await _configuratorService.IsTruthy(DefinedSettings.EnableUserRegistration),
            EnableUserLogin: await _configuratorService.IsTruthy(DefinedSettings.EnableUserLogin),
            EnableTurnstile: await _configuratorService.IsTruthy(DefinedSettings.EnableTurnstile),
            EnablePasswordReset: await _configuratorService.IsTruthy(DefinedSettings.EnablePasswordReset),
            EnableDirectAiProfileChat: await _configuratorService.IsTruthy(DefinedSettings.EnableDirectAiProfileChat),
            EnableInviteOnly: await _configuratorService.IsTruthy(DefinedSettings.EnableInviteOnly),
            MaxProfileImportFileSizeMb: Math.Max(
                await _configuratorService.GetInt(DefinedSettings.MaxProfileImportFileSizeMb, 25), 0),
            // Public Turnstile site key for the frontend widget; an empty string disables rendering.
            TurnstileSiteKey: _configuration["Turnstile:SiteKey"] ?? string.Empty
        );

        return Ok(settings);
    }

    public record UpdateCredentialsRequest(string Username, string Email, string Password, string? NewPassword = null);

    public record UpdateCredentialsResponse(bool Success, string ResultMessage, string? NewToken = null);

    [HttpPost]
    [ProducesResponseType(typeof(UpdateCredentialsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateCredentials([FromBody] UpdateCredentialsRequest request)
    {
        var (success, resultMessage, token) = await _selfUserManagerService.SelfUpdateUser(request.Username,
            request.Email, request.Password, request.NewPassword);

        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = resultMessage });

        return Ok(new UpdateCredentialsResponse(success, resultMessage, token?.ToBase64()));
    }

    public record RequestPasswordResetRequest(string Email, string? TurnstileToken);

    public record RequestPasswordResetResponse(bool Success, string Message);

    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RequestPasswordResetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RequestPasswordReset([FromBody] RequestPasswordResetRequest request)
    {
        var enablePasswordReset = await _configuratorService.IsTruthy(DefinedSettings.EnablePasswordReset);

        if (!enablePasswordReset)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = "Password reset is currently disabled." });

        var usesTurnstile = await _configuratorService.IsTruthy(DefinedSettings.EnableTurnstile);

        if (usesTurnstile)
        {
            var (success, errorMessage) = await _cloudflareService.VerifyTurnstileToken(request.TurnstileToken);
            if (!success)
                return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });
        }

        var result = await _userManagerService.RequestPasswordReset(request.Email);

        return result
            ? Ok(new RequestPasswordResetResponse(true,
                "If an account with the provided email exists, a password reset email will be sent shortly."))
            : BadRequest(new ProblemDetails
                { Title = "Error", Detail = "Email service is disabled. Cannot send password reset email." });
    }

    public record ResetPasswordRequest(string Email, string Token, string NewPassword);

    public record ResetPasswordResponse(bool Success, string Message);

    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ResetPasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var enablePasswordReset = await _configuratorService.IsTruthy(DefinedSettings.EnablePasswordReset);

        if (!enablePasswordReset)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = "Password reset is currently disabled." });

        var (success, message) =
            await _userManagerService.PerformPasswordReset(request.Email, request.NewPassword, request.Token);

        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = message });

        return Ok(new ResetPasswordResponse(true, "Password has been reset successfully."));
    }
}