namespace SmartQueue.Api.DTOs;

/// <summary>
/// Queue item representation including the customer's 1-based position when waiting.
/// </summary>
public sealed record QueueItemResponse(
    int Id,
    string Name,
    string Status,
    DateTime CreatedAt,
    int? Position);
