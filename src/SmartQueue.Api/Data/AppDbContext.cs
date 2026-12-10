using Microsoft.EntityFrameworkCore;
using SmartQueue.Api.Models;

namespace SmartQueue.Api.Data;

/// <summary>
/// Entity Framework Core database context for the Smart Queue application.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<QueueEntry> QueueEntries => Set<QueueEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<QueueEntry>(entity =>
        {
            entity.ToTable("queue_entries", table =>
            {
                table.HasCheckConstraint(
                    "ck_queue_entries_status",
                    "status IN ('Waiting', 'Serving', 'Completed')");
            });

            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id)
                .HasColumnName("id")
                .ValueGeneratedOnAdd();

            entity.Property(e => e.Name)
                .HasColumnName("name")
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(e => e.Status)
                .HasColumnName("status")
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(e => e.CreatedAt)
                .HasColumnName("created_at")
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .IsRequired();

            // Supports fast FIFO ordering of waiting entries and position lookup
            entity.HasIndex(e => new { e.Status, e.CreatedAt, e.Id })
                .HasDatabaseName("ix_queue_entries_status_created_at_id");
        });
    }
}
