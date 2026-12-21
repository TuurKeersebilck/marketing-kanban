using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class McpConnectionConfiguration : IEntityTypeConfiguration<McpConnection>
{
    public void Configure(EntityTypeBuilder<McpConnection> builder)
    {
        builder.Property(c => c.ClientName).HasMaxLength(100);
        builder.Property(c => c.RedirectHost).HasMaxLength(255);
        builder.Property(c => c.RedirectUri).HasMaxLength(500);
        builder.Property(c => c.CodeChallenge).HasMaxLength(43);
        foreach (var hash in new[] { nameof(McpConnection.ClientIdHash), nameof(McpConnection.CodeHash), nameof(McpConnection.AccessTokenHash),
                     nameof(McpConnection.RefreshTokenHash), nameof(McpConnection.PreviousRefreshTokenHash) })
            builder.Property(hash).HasMaxLength(64);
        builder.HasIndex(c => c.UserId);
        builder.HasIndex(c => c.CodeHash).IsUnique();
        builder.HasIndex(c => c.AccessTokenHash).IsUnique();
        builder.HasIndex(c => c.RefreshTokenHash).IsUnique();
        builder.HasIndex(c => c.PreviousRefreshTokenHash);
        builder.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class McpCallConfiguration : IEntityTypeConfiguration<McpCall>
{
    public void Configure(EntityTypeBuilder<McpCall> builder)
    {
        builder.Property(c => c.Tool).HasMaxLength(50);
        builder.Property(c => c.Target).HasMaxLength(100);
        builder.Property(c => c.Error).HasMaxLength(300);
        builder.HasIndex(c => new { c.ConnectionId, c.At });
        builder.HasOne(c => c.Connection).WithMany().HasForeignKey(c => c.ConnectionId).OnDelete(DeleteBehavior.Cascade);
    }
}
