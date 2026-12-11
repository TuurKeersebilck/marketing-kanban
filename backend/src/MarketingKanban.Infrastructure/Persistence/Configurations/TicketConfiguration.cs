using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.Property(t => t.Title).HasMaxLength(Ticket.MaxTitleLength).IsRequired();
        builder.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);
        // Fractional index keys must sort by bytes, not by the database's language rules.
        builder.Property(t => t.Position).HasMaxLength(100).UseCollation("C").IsRequired();
        // Npgsql maps a uint row version to the xmin system column: no column of our own.
        builder.Property(t => t.Version).IsRowVersion();

        // Safety net behind the atomic counter: a number is never handed out twice on a board.
        builder.HasIndex(t => new { t.BoardId, t.Number }).IsUnique();
        // The board view: a column's tickets in order.
        builder.HasIndex(t => new { t.ColumnId, t.Position });
        builder.ToTable(t => t.HasCheckConstraint("CK_Tickets_Number", "\"Number\" > 0"));

        builder.HasOne(t => t.Board).WithMany().HasForeignKey(t => t.BoardId).OnDelete(DeleteBehavior.Cascade);
        // A column with tickets can't be deleted (ColumnService says COLUMN_HAS_TICKETS; this backs it up).
        builder.HasOne(t => t.Column).WithMany().HasForeignKey(t => t.ColumnId).OnDelete(DeleteBehavior.Restrict);
        // Users are disabled, never deleted.
        builder.HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TicketAssigneeConfiguration : IEntityTypeConfiguration<TicketAssignee>
{
    public void Configure(EntityTypeBuilder<TicketAssignee> builder)
    {
        builder.HasKey(a => new { a.TicketId, a.UserId });
        // "Tickets assigned to me" (reminders, a user's lane) and member removal go by user.
        builder.HasIndex(a => a.UserId);
        builder.HasOne(a => a.Ticket).WithMany(t => t.Assignees).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TicketActivityConfiguration : IEntityTypeConfiguration<TicketActivity>
{
    public void Configure(EntityTypeBuilder<TicketActivity> builder)
    {
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(40);
        builder.HasIndex(a => new { a.TicketId, a.CreatedAt });
        builder.HasOne(a => a.Ticket).WithMany(t => t.Activity).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.Actor).WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
