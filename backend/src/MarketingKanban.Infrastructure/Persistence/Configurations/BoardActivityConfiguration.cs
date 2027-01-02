using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class BoardActivityConfiguration : IEntityTypeConfiguration<BoardActivity>
{
    public void Configure(EntityTypeBuilder<BoardActivity> builder)
    {
        builder.Property(a => a.Subject).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Detail).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Name).IsRequired();
        builder.Property(a => a.OldPeople).HasDefaultValueSql("'{}'::uuid[]");
        builder.Property(a => a.NewPeople).HasDefaultValueSql("'{}'::uuid[]");
        builder.HasIndex(a => new { a.BoardId, a.CreatedAt }); // the Activity page, newest first
        builder.HasOne(a => a.Board).WithMany().HasForeignKey(a => a.BoardId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(a => a.Actor).WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
