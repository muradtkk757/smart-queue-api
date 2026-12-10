using SmartQueue.Api.DTOs;

namespace SmartQueue.Api.Services;

/// <summary>
/// Defines queue management operations.
/// </summary>
public interface IQueueService
{
    Task<QueueItemResponse> EnqueueAsync(EnqueueRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QueueItemResponse>> GetQueueAsync(string? status = null, CancellationToken cancellationToken = default);

    Task<QueueItemResponse> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    Task<QueueEntryResponse> CallNextAsync(CancellationToken cancellationToken = default);

    Task<QueueEntryResponse> CompleteAsync(int id, CancellationToken cancellationToken = default);

    Task RemoveAsync(int id, CancellationToken cancellationToken = default);
}
