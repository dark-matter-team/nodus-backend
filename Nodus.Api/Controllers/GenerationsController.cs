using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Nodus.Api.Extensions;
using Nodus.Api.Middleware;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;

namespace Nodus.Api.Controllers;

// New endpoints are versioned in the URL; the older ones stay without a version.
// Clients poll for the status: see docs/decisions/0001-generation-status-polling.md.
[ApiController]
[Route("api/v1/generations")]
[Authorize]
public class GenerationsController(GenerationService generationService) : ControllerBase
{
    // Answers at once: a background worker builds the tree, the client polls GET /api/v1/generations/{id}.
    // Each generation costs AI quota, so it is rate-limited per user, by the same policy as the old
    // POST /api/roadmaps/generate: both count against one limit.
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Generate)]
    [ProducesResponseType<GenerationDto>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<GenerationDto>> CreateGeneration([FromBody] CreateGenerationRequest request)
    {
        var generation = await generationService.CreateAsync(
            User.GetUserId(), request.GoalPrompt, request.KnowledgeLevel, request.HoursPerWeek, HttpContext.RequestAborted);
        // A relative Location: behind the Azure ingress an absolute one could carry the wrong scheme.
        return Accepted(Url.Action(nameof(GetGeneration), new { id = generation.GenerationId }), generation);
    }

    // Not rate-limited: clients poll these every 3-5 s.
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
