using InventoryControl.DTO;
using InventoryControl.Entity;
using InventoryControl.Service.Interfaces;
using InventoryControl.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryControl.Controllers;

[InventoryLock]
[ApiController]
[Route("api/preparation")]
public class StockPreparationController : ControllerBase
{
    private readonly IStockPreparationService _service;

    public StockPreparationController(IStockPreparationService service)
    {
        _service = service;
    }

    [HttpPost]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> Prepare(StockPreparationRequestDto dto)
    {
        try
        {
            var user = User.Identity?.Name ?? "system";
            await _service.PrepareAsync(dto, user);
            return Ok(new { message = "Tag prepared successfully" });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("bulk")]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> PrepareBulk([FromBody] StockPreparationBulkRequestDto dto)
    {
        try
        {
            var user = User.Identity?.Name ?? "system";
            await _service.PrepareBulkAsync(dto, user);
            return Ok(new { message = $"Successfully prepared {dto.ScannedCodes.Count} tags" });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("do")]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> GetDoDrafts()
    {
        try
        {
            var result = await _service.GetDoDraftAsync();
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("do/{id}")]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> GetDoDetail(string id)
    {
        var data = await _service.GetDoDetailAsync(id);
        if (data == null) return NotFound();
        return Ok(data);
    }

    [HttpPost("bulk-info")]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> GetTagsInfoBulk([FromBody] TagBulkInfoRequestDto dto)
    {
        try
        {
            var result = await _service.GetTagsInfoBulkAsync(dto);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("available-tags/{doId}")]
    [AuthorizePermissionHybrid("STOCK_PREPARATION")]
    public async Task<IActionResult> GetAvailableTagsForDo(string doId)
    {
        try
        {
            var result = await _service.GetAvailableTagsForDoAsync(doId);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}