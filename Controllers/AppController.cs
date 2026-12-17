using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]/[action]")]
public class AppController : ControllerBase
{
    private const string Version = "1.0.0.0";

    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    public IActionResult GetVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? Version;
        return Ok(version);
    }
}