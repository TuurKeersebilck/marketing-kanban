using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class DeletionConfiguration : IEntityTypeConfiguration<Deletion>
{
    public void Configure(EntityTypeBuilder<Deletion> builder)
    {
        builder.Property(d => d.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.Name).HasMaxLength(Deletion.MaxNameLength).IsRequired();
        builder.HasIndex(d => d.ItemId).IsUnique();
        builder.HasIndex(d => new { d.BoardId, d.DeletedAt }); // the Activity page, newest first
        builder.HasIndex(d => d.DeletedAt); // the cleanup
        builder.HasOne(d => d.Board).WithMany().HasForeignKey(d => d.BoardId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(d => d.Ticket).WithMany().HasForeignKey(d => d.TicketId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(d => d.Author).WithMany().HasForeignKey(d => d.AuthorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(d => d.DeletedBy).WithMany().HasForeignKey(d => d.DeletedById).OnDelete(DeleteBehavior.Restrict);
    }
}
