namespace SmartQueue.Api.DTOs;

/// <summary>
/// Queue entry representation returned when calling the next customer.
/// </summary>
public sealed record QueueEntryResponse(
    int Id,
    string Name,
    string Status,
    DateTime CreatedAt);
