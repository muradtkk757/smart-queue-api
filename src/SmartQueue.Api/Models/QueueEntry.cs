namespace SmartQueue.Api.Models;

/// <summary>
/// Database entity representing a customer entry in the service queue.
/// </summary>
public class QueueEntry
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public QueueStatus Status { get; set; } = QueueStatus.Waiting;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
