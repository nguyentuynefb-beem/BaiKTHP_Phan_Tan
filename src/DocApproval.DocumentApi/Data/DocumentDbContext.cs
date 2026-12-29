using DocApproval.Contracts;
using DocApproval.DocumentApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace DocApproval.DocumentApi.Data;

public sealed class DocumentDbContext(DbContextOptions<DocumentDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentHistory> DocumentHistories => Set<DocumentHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Document>(entity =>
        {
            entity.ToTable("documents");
            entity.HasKey(d => d.Id);

            entity.Property(d => d.Title)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(d => d.Content)
                .IsRequired();

            entity.Property(d => d.Status)
                .IsRequired()
                .HasMaxLength(32)
                .HasConversion(
                    status => status.ToString(),
                    value => Enum.Parse<DocumentStatus>(value, ignoreCase: true));

            entity.Property(d => d.CreatedBy)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(d => d.AssignedApproverId)
                .HasMaxLength(100);

            entity.Property(d => d.CreatedAt)
                .IsRequired();

            entity.Property(d => d.UpdatedAt)
                .IsRequired();

            entity.HasIndex(d => d.Status);
            entity.HasIndex(d => d.AssignedApproverId);
            entity.HasIndex(d => d.CreatedBy);

            entity.HasMany(d => d.Histories)
                .WithOne(h => h.Document)
                .HasForeignKey(h => h.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentHistory>(entity =>
        {
            entity.ToTable("document_histories");
            entity.HasKey(h => h.Id);

            entity.Property(h => h.Action)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(h => h.FromStatus)
                .HasMaxLength(32)
                .HasConversion(
                    status => status.HasValue ? status.Value.ToString() : null,
                    value => string.IsNullOrEmpty(value) ? null : Enum.Parse<DocumentStatus>(value, ignoreCase: true));

            entity.Property(h => h.ToStatus)
                .IsRequired()
                .HasMaxLength(32)
                .HasConversion(
                    status => status.ToString(),
                    value => Enum.Parse<DocumentStatus>(value, ignoreCase: true));

            entity.Property(h => h.ActorId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(h => h.ActorRole)
                .IsRequired()
                .HasMaxLength(32);

            entity.Property(h => h.Comment)
                .HasMaxLength(1000);

            entity.Property(h => h.CorrelationId)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(h => h.OccurredAt)
                .IsRequired();

            entity.HasIndex(h => new { h.DocumentId, h.OccurredAt });
        });
    }
}
