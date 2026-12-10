using Microsoft.AspNetCore.Mvc;
using SmartQueue.Api.DTOs;
using SmartQueue.Api.Services;

namespace SmartQueue.Api.Controllers;

/// <summary>
/// REST endpoints for managing customers in the service queue.
/// </summary>
[ApiController]
[Route("api/queue")]
[Produces("application/json")]
public sealed class QueueController(IQueueService queueService) : ControllerBase
{
    /// <summary>
    /// Adds a new customer to the queue in Waiting status.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(QueueItemResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<QueueItemResponse>> Enqueue(
        [FromBody] EnqueueRequest request,
        CancellationToken cancellationToken)
    {
        var result = await queueService.EnqueueAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    /// <summary>
    /// Returns all waiting customers ordered FIFO with their 1-based queue position.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<QueueItemResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<QueueItemResponse>>> GetWaitingQueue(
        CancellationToken cancellationToken)
    {
        var queue = await queueService.GetWaitingQueueAsync(cancellationToken);
        return Ok(queue);
    }

    /// <summary>
    /// Returns a customer entry by ID along with their current position if waiting.
    /// </summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(QueueItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QueueItemResponse>> GetById(
        int id,
        CancellationToken cancellationToken)
    {
        var item = await queueService.GetByIdAsync(id, cancellationToken);
        return Ok(item);
    }

    /// <summary>
    /// Calls the next waiting customer in FIFO order and transitions them to Serving status.
    /// </summary>
    [HttpPost("next")]
    [ProducesResponseType(typeof(QueueEntryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QueueEntryResponse>> CallNext(CancellationToken cancellationToken)
    {
        var nextCustomer = await queueService.CallNextAsync(cancellationToken);
        return Ok(nextCustomer);
    }

    /// <summary>
    /// Removes a customer from the queue by ID.
    /// </summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Remove(int id, CancellationToken cancellationToken)
    {
        await queueService.RemoveAsync(id, cancellationToken);
        return NoContent();
    }
}
