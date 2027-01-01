using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class SavedFilterConfiguration : IEntityTypeConfiguration<SavedFilter>
{
    public void Configure(EntityTypeBuilder<SavedFilter> builder)
    {
        builder.Property(f => f.Name).HasMaxLength(SavedFilter.MaxNameLength);
        builder.Property(f => f.NormalizedName).HasMaxLength(SavedFilter.MaxNameLength);
        builder.Property(f => f.Query).HasMaxLength(SavedFilter.MaxQueryLength);
        builder.HasIndex(f => new { f.UserId, f.BoardId, f.NormalizedName }).IsUnique();
        builder.HasOne(f => f.User).WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(f => f.Board).WithMany().HasForeignKey(f => f.BoardId).OnDelete(DeleteBehavior.Cascade);
    }
}
