using System.ComponentModel.DataAnnotations;

namespace SmartQueue.Api.DTOs;

/// <summary>
/// Request payload for adding a customer to the queue.
/// </summary>
public sealed record EnqueueRequest
{
    [Required(ErrorMessage = "Customer name is required.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Customer name must be between 1 and 100 characters.")]
    public string Name { get; init; } = string.Empty;
}
