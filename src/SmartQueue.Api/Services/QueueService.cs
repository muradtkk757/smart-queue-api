using Microsoft.EntityFrameworkCore;
using SmartQueue.Api.Data;
using SmartQueue.Api.DTOs;
using SmartQueue.Api.Exceptions;
using SmartQueue.Api.Models;

namespace SmartQueue.Api.Services;

/// <summary>
/// Implements queue management business logic backed by Entity Framework Core.
/// </summary>
public sealed class QueueService(AppDbContext dbContext) : IQueueService
{
    public async Task<QueueItemResponse> EnqueueAsync(
        EnqueueRequest request,
        CancellationToken cancellationToken = default)
    {
        var trimmedName = request.Name?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new BadRequestException("Customer name cannot be empty or whitespace.");
        }

        if (trimmedName.Length > 100)
        {
            throw new BadRequestException("Customer name cannot exceed 100 characters.");
        }

        var entry = new QueueEntry
        {
            Name = trimmedName,
            Status = QueueStatus.Waiting,
            CreatedAt = DateTime.UtcNow
        };

        dbContext.QueueEntries.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);

        var position = await CalculateWaitingPositionAsync(entry, cancellationToken);

        return new QueueItemResponse(
            entry.Id,
            entry.Name,
            entry.Status.ToString(),
            entry.CreatedAt,
            position);
    }

    public async Task<IReadOnlyList<QueueItemResponse>> GetWaitingQueueAsync(
        CancellationToken cancellationToken = default)
    {
        var waitingEntries = await dbContext.QueueEntries
            .AsNoTracking()
            .Where(e => e.Status == QueueStatus.Waiting)
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);

        return waitingEntries
            .Select((entry, index) => new QueueItemResponse(
                entry.Id,
                entry.Name,
                entry.Status.ToString(),
                entry.CreatedAt,
                index + 1))
            .ToList();
    }

    public async Task<QueueItemResponse> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var entry = await dbContext.QueueEntries
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Queue entry with id {id} was not found.");

        int? position = entry.Status == QueueStatus.Waiting
            ? await CalculateWaitingPositionAsync(entry, cancellationToken)
            : null;

        return new QueueItemResponse(
            entry.Id,
            entry.Name,
            entry.Status.ToString(),
            entry.CreatedAt,
            position);
    }

    public async Task<QueueEntryResponse> CallNextAsync(CancellationToken cancellationToken = default)
    {
        var nextEntry = await dbContext.QueueEntries
            .Where(e => e.Status == QueueStatus.Waiting)
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No waiting customers in the queue.");

        nextEntry.Status = QueueStatus.Serving;
        await dbContext.SaveChangesAsync(cancellationToken);

        return new QueueEntryResponse(
            nextEntry.Id,
            nextEntry.Name,
            nextEntry.Status.ToString(),
            nextEntry.CreatedAt);
    }

    public async Task RemoveAsync(int id, CancellationToken cancellationToken = default)
    {
        var entry = await dbContext.QueueEntries
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Queue entry with id {id} was not found.");

        dbContext.QueueEntries.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> CalculateWaitingPositionAsync(
        QueueEntry entry,
        CancellationToken cancellationToken)
    {
        var aheadCount = await dbContext.QueueEntries
            .AsNoTracking()
            .CountAsync(
                e => e.Status == QueueStatus.Waiting &&
                     (e.CreatedAt < entry.CreatedAt ||
                      (e.CreatedAt == entry.CreatedAt && e.Id < entry.Id)),
                cancellationToken);

        return aheadCount + 1;
    }
}
