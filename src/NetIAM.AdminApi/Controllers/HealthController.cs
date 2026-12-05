using Microsoft.AspNetCore.Mvc;

namespace NetIAM.AdminApi.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    [HttpGet("/api/v1")]
    [HttpGet("/api/v1/account")]
    public IActionResult Get()
    {
        return Ok(new
        {
            service = "NetIAM.AdminApi",
            status = "healthy",
            time = DateTimeOffset.UtcNow
        });
    }
}
