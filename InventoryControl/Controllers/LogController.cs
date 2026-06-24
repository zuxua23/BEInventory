using InventoryControl.Service.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace InventoryControl.Controllers;

[ApiController]
[Route("api/logs")]
public class LogsController : ControllerBase
{

    private readonly ILogService _logService;

    public LogsController(
        ILogService logService
    )
    {
        _logService = logService;
    }

    [HttpGet("recent-activity")]
    public async Task<IActionResult> GetRecentActivity()
    {
        var result =
            await _logService.GetRecentActivitiesAsync(10);

        return Ok(result);
    }
}