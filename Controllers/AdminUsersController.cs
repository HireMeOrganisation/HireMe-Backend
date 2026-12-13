using HireMe.Attributes;
using HireMe.Data.Dtos;
using HireMe.Services.RequestData;
using HireMe.Services.UserManager;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[OpRequired]
[Route("[controller]/[action]")]
public class AdminUsersController : ControllerBase
{
    private readonly IUserManagerService _userManagerService;
    private readonly IRequestDataService _requestDataService;

    public AdminUsersController(IUserManagerService userManagerService, IRequestDataService requestDataService)
    {
        _userManagerService = userManagerService;
        _requestDataService = requestDataService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<UserDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? search = null)
    {
        var users = await _userManagerService.GetAllUsers(search);
        return Ok(users);
    }

    public record CreateUserRequest(string Username, string Email, string Password, bool IsActive = true, bool IsOp = false);

    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest request)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();

        if (!_userManagerService.ValidateRegister(username, email, request.Password))
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid user details",
                Detail = "Username (min 3 chars), valid email, and password (min 8 chars) are required."
            });

        var created = await _userManagerService.CreateUser(username, email, request.Password, request.IsActive, request.IsOp);
        if (created is null)
            return BadRequest(new ProblemDetails
            {
                Title = "User already exists",
                Detail = "A user with that username or email already exists."
            });

        return Ok(created);
    }

    public record UserIdRequest(Guid UserId);

    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ToggleActive([FromBody] UserIdRequest request)
    {
        if (IsCurrentUser(request.UserId))
            return BadRequest(new ProblemDetails
            {
                Title = "Action not allowed",
                Detail = "You cannot disable your own account."
            });

        var (success, errorMessage, user) = await _userManagerService.SwitchUserActiveStatus(request.UserId);
        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(user);
    }

    public record SetBanRequest(Guid UserId, bool IsBanned, string? BanReason = null);

    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetBan([FromBody] SetBanRequest request)
    {
        if (request.IsBanned && IsCurrentUser(request.UserId))
            return BadRequest(new ProblemDetails
            {
                Title = "Action not allowed",
                Detail = "You cannot ban your own account."
            });

        var (success, errorMessage, user) = await _userManagerService.SetUserBanStatus(
            request.UserId, request.IsBanned, request.BanReason);

        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(user);
    }

    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ToggleOp([FromBody] UserIdRequest request)
    {
        if (IsCurrentUser(request.UserId))
            return BadRequest(new ProblemDetails
            {
                Title = "Action not allowed",
                Detail = "You cannot revoke your own operator privileges."
            });

        var (success, errorMessage, user) = await _userManagerService.SwitchUserOpStatus(request.UserId);
        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok(user);
    }

    public record ChangePasswordRequest(Guid UserId, string NewPassword);

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var (success, errorMessage) = await _userManagerService.AdminSetUserPassword(request.UserId, request.NewPassword);
        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok();
    }

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> InvalidateTokens([FromBody] UserIdRequest request)
    {
        var result = await _userManagerService.InvalidateUserTokens(request.UserId);
        if (result is null)
            return NotFound(new ProblemDetails { Title = "Not Found", Detail = "User not found." });

        return Ok();
    }

    [HttpDelete("{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete(Guid userId)
    {
        if (IsCurrentUser(userId))
            return BadRequest(new ProblemDetails
            {
                Title = "Action not allowed",
                Detail = "You cannot delete your own account."
            });

        var (success, errorMessage) = await _userManagerService.DeleteUser(userId);
        if (!success)
            return BadRequest(new ProblemDetails { Title = "Error", Detail = errorMessage });

        return Ok();
    }

    private bool IsCurrentUser(Guid userId) =>
        Guid.TryParse(_requestDataService.ValidatedUser?.Id, out var currentUserId) && currentUserId == userId;
}
