using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class DescriptionTemplateConfiguration : IEntityTypeConfiguration<DescriptionTemplate>
{
    public void Configure(EntityTypeBuilder<DescriptionTemplate> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(t => t.Name).HasMaxLength(DescriptionTemplate.MaxNameLength).IsRequired();
        builder.Property(t => t.NormalizedName).HasMaxLength(DescriptionTemplate.MaxNameLength).IsRequired();
        builder.Property(t => t.Body).HasMaxLength(Ticket.MaxDescriptionLength).IsRequired();
        builder.HasIndex(t => new { t.BoardId, t.NormalizedName }).IsUnique().HasFilter("\"DeletedAt\" IS NULL"); // a deleted one gives its name free
        builder.HasOne(t => t.Board).WithMany().HasForeignKey(t => t.BoardId).OnDelete(DeleteBehavior.Cascade);
    }
}
