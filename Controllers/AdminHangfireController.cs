using HireMe.Attributes;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]/[action]")]
public class AdminHangfireController : ControllerBase
{
    private static readonly TimeSpan SessionDuration = TimeSpan.FromMinutes(30);
    private readonly IRequestDataService _requestDataService;

    public AdminHangfireController(IRequestDataService requestDataService)
    {
        _requestDataService = requestDataService;
    }

    public record HangfireSessionResponse(string DashboardUrl, DateTime ExpiresAtUtc);

    /// <summary>
    /// Issues a short-lived HttpOnly cookie scoped to <c>/hangfire</c> so an authenticated
    /// Operator can embed and interact with the Hangfire dashboard inside an iframe.
    /// </summary>
    [HttpPost]
    [OpRequired]
    [ProducesResponseType(typeof(HangfireSessionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public IActionResult CreateSession()
    {
        var token = _requestDataService.ValidatedToken;
        if (token is null)
            return Unauthorized(new ProblemDetails { Title = "Unauthorized", Detail = "Valid operator token required." });

        var expiresAt = DateTime.UtcNow.Add(SessionDuration);
        var isHttps = Request.IsHttps;

        Response.Cookies.Append(
            RequestDataService.HangfireAuthCookieName,
            token.ToBase64(),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = isHttps,
                SameSite = isHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/hangfire",
                Expires = expiresAt,
                IsEssential = true
            });

        var dashboardUrl = $"{Request.Scheme}://{Request.Host}/hangfire";
        return Ok(new HangfireSessionResponse(dashboardUrl, expiresAt));
    }

    /// <summary>
    /// Clears the scoped Hangfire session cookie.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult ClearSession()
    {
        var isHttps = Request.IsHttps;

        Response.Cookies.Delete(
            RequestDataService.HangfireAuthCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = isHttps,
                SameSite = isHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/hangfire"
            });

        return Ok();
    }
}
