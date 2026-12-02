using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nodus.Api.Extensions;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;

namespace Nodus.Api.Controllers;

// New endpoints are versioned in the URL; the older ones stay without a version.
// Clients poll for the status: see docs/decisions/0001-generation-status-polling.md.
// Not rate-limited: clients poll these every 3-5 s. Only POST /api/roadmaps/generate is limited.
[ApiController]
[Route("api/v1/generations")]
[Authorize]
public class GenerationsController(GenerationService generationService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<GenerationDto>> GetGeneration(Guid id)
    {
        return Ok(await generationService.GetAsync(id, User.GetUserId(), HttpContext.RequestAborted));
    }

    // Only the active list exists for now; a history list would be a new contract.
    [HttpGet]
    public async Task<ActionResult<List<GenerationDto>>> GetActiveGenerations([FromQuery] bool active = false)
    {
        if (!active)
            throw new ValidationException("Only active=true is supported.");

        return Ok(await generationService.GetActiveAsync(User.GetUserId(), HttpContext.RequestAborted));
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<GenerationDto>> CancelGeneration(Guid id)
    {
        return Ok(await generationService.CancelAsync(id, User.GetUserId(), HttpContext.RequestAborted));
    }
}
