using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class RecurringTaskConfiguration : IEntityTypeConfiguration<RecurringTask>
{
    public void Configure(EntityTypeBuilder<RecurringTask> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(r => r.Title).HasMaxLength(Ticket.MaxTitleLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Ticket.MaxDescriptionLength);
        builder.Property(r => r.Priority).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Frequency).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(r => r.Rule);
        // The generator (#31) looks for due templates.
        builder.HasIndex(r => r.NextRunDate);
        builder.HasIndex(r => r.BoardId);
        builder.HasOne(r => r.Board).WithMany().HasForeignKey(r => r.BoardId).OnDelete(DeleteBehavior.Cascade);
        // Deleting a column a template uses is refused (COLUMN_HAS_RECURRING_TICKETS), like one with tickets.
        builder.HasOne(r => r.Column).WithMany().HasForeignKey(r => r.ColumnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.Assignees).WithOne().HasForeignKey(a => a.RecurringTaskId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(r => r.Labels).WithOne().HasForeignKey(l => l.RecurringTaskId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RecurringTaskAssigneeConfiguration : IEntityTypeConfiguration<RecurringTaskAssignee>
{
    public void Configure(EntityTypeBuilder<RecurringTaskAssignee> builder)
    {
        builder.HasKey(a => new { a.RecurringTaskId, a.UserId });
        builder.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RecurringTaskLabelConfiguration : IEntityTypeConfiguration<RecurringTaskLabel>
{
    public void Configure(EntityTypeBuilder<RecurringTaskLabel> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, l => l.Label.DeletedAt == null);
        builder.HasKey(l => new { l.RecurringTaskId, l.LabelId });
        // A deleted label leaves the templates that used it.
        builder.HasOne(l => l.Label).WithMany().HasForeignKey(l => l.LabelId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RecurringOccurrenceConfiguration : IEntityTypeConfiguration<RecurringOccurrence>
{
    public void Configure(EntityTypeBuilder<RecurringOccurrence> builder)
    {
        // UNIQUE (RecurringTaskId, OccurrenceDate): the generator can never create a date twice.
        builder.HasKey(o => new { o.RecurringTaskId, o.OccurrenceDate });
        builder.HasOne<RecurringTask>().WithMany().HasForeignKey(o => o.RecurringTaskId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Ticket>().WithMany().HasForeignKey(o => o.TicketId).OnDelete(DeleteBehavior.SetNull);
    }
}
