using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class BoardConfiguration : IEntityTypeConfiguration<Board>
{
    public void Configure(EntityTypeBuilder<Board> builder)
    {
        builder.Property(b => b.Name).HasMaxLength(Board.MaxNameLength).IsRequired();
        builder.Property(b => b.Subtitle).HasMaxLength(Board.MaxSubtitleLength);
        builder.Property(b => b.Prefix).HasMaxLength(6).IsRequired();
        builder.HasIndex(b => b.Prefix).IsUnique();
        builder.Ignore(b => b.PrefixLocked);
        builder.Property(b => b.FieldOrder).HasDefaultValueSql("'{}'::text[]");
        builder.Property(b => b.HiddenFields).HasDefaultValueSql("'{}'::text[]");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Boards_Prefix", "\"Prefix\" ~ '^[A-Z]{2,6}$'");
            t.HasCheckConstraint("CK_Boards_TicketCounter", "\"TicketCounter\" >= 0");
        });
    }
}

public sealed class ColumnConfiguration : IEntityTypeConfiguration<Column>
{
    public void Configure(EntityTypeBuilder<Column> builder)
    {
        builder.Property(c => c.Name).HasMaxLength(Column.MaxNameLength).IsRequired();
        builder.Property(c => c.Category).HasConversion<string>().HasMaxLength(20);
        // Fractional index keys must sort by bytes, not by the database's language rules.
        builder.Property(c => c.Position).HasMaxLength(100).UseCollation("C").IsRequired();
        builder.HasIndex(c => new { c.BoardId, c.Position });
        // The database keeps "exactly one Backlog column per board" even if code gets it wrong.
        builder.HasIndex(c => c.BoardId).IsUnique().HasFilter("\"Category\" = 'Backlog'")
            .HasDatabaseName("IX_Columns_OneBacklogPerBoard");
        builder.HasOne(c => c.Board).WithMany(b => b.Columns).HasForeignKey(c => c.BoardId).OnDelete(DeleteBehavior.Cascade);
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
