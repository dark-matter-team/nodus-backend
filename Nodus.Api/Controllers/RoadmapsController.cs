using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nodus.Api.Extensions;
using Nodus.Api.Middleware;
using Nodus.Application.Roadmaps;

namespace Nodus.Api.Controllers;

[ApiController]
[Route("api/roadmaps")]
[Authorize]
public class RoadmapsController(RoadmapService roadmapService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<RoadmapSummaryDto>>> GetUserRoadmaps()
    {
        return Ok(await roadmapService.GetUserRoadmapsAsync(User.GetUserId()));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RoadmapFullDto>> GetRoadmapById(Guid id)
    {
        return Ok(await roadmapService.GetFullTreeAsync(id, User.GetUserId()));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> UpdateRoadmapStatus(Guid id, [FromBody] UpdateStatusRequest request)
    {
        await roadmapService.UpdateStatusAsync(id, User.GetUserId(), request.Status);
        return Ok(new { id, status = request.Status });
    }

    [HttpDelete("{id:guid}")]
    [EvictsPublicCatalog]
    public async Task<IActionResult> DeleteRoadmap(Guid id)
    {
        await roadmapService.DeleteRoadmapAsync(id, User.GetUserId());
        return NoContent();
    }
}
