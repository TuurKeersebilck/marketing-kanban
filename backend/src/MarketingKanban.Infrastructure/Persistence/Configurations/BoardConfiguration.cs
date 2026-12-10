using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class BoardConfiguration : IEntityTypeConfiguration<Board>
{
    public void Configure(EntityTypeBuilder<Board> builder)
    {
        builder.Property(b => b.Name).HasMaxLength(100).IsRequired();
        builder.Property(b => b.Prefix).HasMaxLength(6).IsRequired();
        builder.HasIndex(b => b.Prefix).IsUnique();
    }
}

public sealed class BoardMemberConfiguration : IEntityTypeConfiguration<BoardMember>
{
    public void Configure(EntityTypeBuilder<BoardMember> builder)
    {
        builder.HasKey(m => new { m.BoardId, m.UserId });
        // "Which boards is this user on" is the hot query (every permission check, the sidebar).
        builder.HasIndex(m => m.UserId);
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);

        builder.HasOne(m => m.Board).WithMany(b => b.Members).HasForeignKey(m => m.BoardId)
            .OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted: refuse a delete that would silently drop memberships.
        builder.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
