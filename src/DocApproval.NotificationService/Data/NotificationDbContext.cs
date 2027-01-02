using DocApproval.Contracts;
using DocApproval.NotificationService.Domain;
using Microsoft.EntityFrameworkCore;

namespace DocApproval.NotificationService.Data;

public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<NotificationRecord> Notifications => Set<NotificationRecord>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NotificationRecord>(entity =>
        {
            entity.ToTable("notifications");
            entity.HasKey(n => n.Id);

            entity.Property(n => n.EventId)
                .IsRequired();

            entity.Property(n => n.DocumentId)
                .IsRequired();

            entity.Property(n => n.DocumentTitle)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(n => n.EventType)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(n => n.NewStatus)
                .IsRequired()
                .HasMaxLength(32)
                .HasConversion(
                    status => status.ToString(),
                    value => Enum.Parse<DocumentStatus>(value, ignoreCase: true));

            entity.Property(n => n.RecipientId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(n => n.Message)
                .IsRequired()
                .HasMaxLength(1500);

            entity.Property(n => n.ActorId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(n => n.CorrelationId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(n => n.CreatedAt)
                .IsRequired();

            entity.HasIndex(n => new { n.RecipientId, n.CreatedAt });
            entity.HasIndex(n => new { n.DocumentId, n.CreatedAt });
            entity.HasIndex(n => n.EventId);
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.ToTable("processed_events");
            entity.HasKey(e => e.EventId);

            entity.Property(e => e.EventType)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(e => e.CorrelationId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(e => e.ProcessedAt)
                .IsRequired();
        });
    }
}
