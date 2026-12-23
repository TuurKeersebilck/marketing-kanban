using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> builder)
    {
        builder.Property(i => i.Email).HasMaxLength(256);
        builder.Property(i => i.NormalizedEmail).HasMaxLength(256);
        builder.Property(i => i.TokenHash).HasMaxLength(64);
        builder.Property(i => i.WorkspaceRole).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(i => i.TokenHash).IsUnique();
        // One open invite per email (#190).
        builder.HasIndex(i => i.NormalizedEmail).IsUnique().HasFilter("\"AcceptedAt\" IS NULL");

        builder.HasMany(i => i.Boards).WithOne().HasForeignKey(b => b.InviteId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(i => i.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InviteBoardConfiguration : IEntityTypeConfiguration<InviteBoard>
{
    public void Configure(EntityTypeBuilder<InviteBoard> builder)
    {
        builder.HasKey(b => new { b.InviteId, b.BoardId });
        builder.Property(b => b.Role).HasConversion<string>().HasMaxLength(20);
        // A deleted board leaves the invite: accepting it still works, for what is left.
        builder.HasOne(b => b.Board).WithMany().HasForeignKey(b => b.BoardId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.Property(t => t.TokenHash).HasMaxLength(64);
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.UserId);
        builder.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
