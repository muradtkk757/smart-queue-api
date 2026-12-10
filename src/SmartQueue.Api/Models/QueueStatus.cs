namespace SmartQueue.Api.Models;

/// <summary>
/// Represents the lifecycle state of a customer in the service queue.
/// </summary>
public enum QueueStatus
{
    Waiting = 0,
    Serving = 1,
    Completed = 2
}
