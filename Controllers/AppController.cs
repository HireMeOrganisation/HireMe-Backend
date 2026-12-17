using System.Reflection;
using HireMe.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[Route("[controller]/[action]")]
public class AppController : ControllerBase
{
    private const string Version = "1.0.0.0";

    [HttpGet]
    [OpRequired]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    public IActionResult GetVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? Version;
        return Ok(version);
    }
}