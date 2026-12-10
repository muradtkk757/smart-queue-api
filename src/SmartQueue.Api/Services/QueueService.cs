using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartQueue.Api.Data;
using SmartQueue.Api.DTOs;
using SmartQueue.Api.Exceptions;
using SmartQueue.Api.Models;

namespace SmartQueue.Api.Services;

/// <summary>
/// Implements queue management business logic backed by Entity Framework Core and PostgreSQL row-level locking.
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

    public async Task<IReadOnlyList<QueueItemResponse>> GetQueueAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedStatus = string.IsNullOrWhiteSpace(status)
            ? "waiting"
            : status.Trim().ToLowerInvariant();

        QueueStatus? filterStatus = normalizedStatus switch
        {
            "waiting" => QueueStatus.Waiting,
            "serving" => QueueStatus.Serving,
            "completed" => QueueStatus.Completed,
            "all" => null,
            _ => throw new BadRequestException(
                "Invalid status filter. Allowed values are: Waiting, Serving, Completed, All.")
        };

        IQueryable<QueueEntry> query = dbContext.QueueEntries.AsNoTracking();

        if (filterStatus.HasValue)
        {
            query = query.Where(e => e.Status == filterStatus.Value);
        }

        var entries = await query
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);

        var waitingPosition = 0;
        return entries
            .Select(entry => new QueueItemResponse(
                entry.Id,
                entry.Name,
                entry.Status.ToString(),
                entry.CreatedAt,
                entry.Status == QueueStatus.Waiting ? ++waitingPosition : null))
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
        if (!dbContext.Database.IsRelational())
        {
            var fallbackEntry = await dbContext.QueueEntries
                .Where(e => e.Status == QueueStatus.Waiting)
                .OrderBy(e => e.CreatedAt)
                .ThenBy(e => e.Id)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new NotFoundException("No waiting customers in the queue.");

            fallbackEntry.Status = QueueStatus.Serving;
            await dbContext.SaveChangesAsync(cancellationToken);

            return MapToEntryResponse(fallbackEntry);
        }

        // Acquire a row-level lock with SKIP LOCKED inside an explicit transaction so concurrent operators
        // calling POST /api/queue/next never claim the same waiting customer and never block each other.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var candidates = await dbContext.QueueEntries
            .FromSqlRaw(
                """
                SELECT id, name, status, created_at
                FROM queue_entries
                WHERE status = 'Waiting'
                ORDER BY created_at ASC, id ASC
                FOR UPDATE SKIP LOCKED
                LIMIT 1
                """)
            .ToListAsync(cancellationToken);

        var nextEntry = candidates.FirstOrDefault();
        if (nextEntry is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new NotFoundException("No waiting customers in the queue.");
        }

        nextEntry.Status = QueueStatus.Serving;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapToEntryResponse(nextEntry);
    }

    public async Task<QueueEntryResponse> CompleteAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!dbContext.Database.IsRelational())
        {
            var fallbackEntry = await dbContext.QueueEntries
                .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

            ValidateTransitionToCompleted(fallbackEntry, id);
            fallbackEntry!.Status = QueueStatus.Completed;
            await dbContext.SaveChangesAsync(cancellationToken);

            return MapToEntryResponse(fallbackEntry);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var entries = await dbContext.QueueEntries
            .FromSqlInterpolated(
                $"""
                SELECT id, name, status, created_at
                FROM queue_entries
                WHERE id = {id}
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        var entry = entries.FirstOrDefault();
        try
        {
            ValidateTransitionToCompleted(entry, id);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        entry!.Status = QueueStatus.Completed;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapToEntryResponse(entry);
    }

    public async Task RemoveAsync(int id, CancellationToken cancellationToken = default)
    {
        var entry = await dbContext.QueueEntries
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Queue entry with id {id} was not found.");

        dbContext.QueueEntries.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static void ValidateTransitionToCompleted(QueueEntry? entry, int id)
    {
        if (entry is null)
        {
            throw new NotFoundException($"Queue entry with id {id} was not found.");
        }

        if (entry.Status == QueueStatus.Completed)
        {
            throw new ConflictException($"Queue entry with id {id} is already completed.");
        }

        if (entry.Status == QueueStatus.Waiting)
        {
            throw new ConflictException($"Queue entry with id {id} cannot be completed because it is still waiting.");
        }
    }

    private static QueueEntryResponse MapToEntryResponse(QueueEntry entry) =>
        new(entry.Id, entry.Name, entry.Status.ToString(), entry.CreatedAt);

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
