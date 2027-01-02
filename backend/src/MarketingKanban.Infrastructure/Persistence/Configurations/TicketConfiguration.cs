using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(t => t.Title).HasMaxLength(Ticket.MaxTitleLength).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(Ticket.MaxDescriptionLength);
        builder.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);
        // Fractional index keys must sort by bytes, not by the database's language rules.
        builder.Property(t => t.Position).HasMaxLength(100).UseCollation("C").IsRequired();
        // Npgsql maps a uint row version to the xmin system column: no column of our own.
        builder.Property(t => t.Version).IsRowVersion();

        // Safety net behind the atomic counter: a number is never handed out twice on a board.
        builder.HasIndex(t => new { t.BoardId, t.Number }).IsUnique();
        // The board view: a column's tickets in order.
        builder.HasIndex(t => new { t.ColumnId, t.Position });
        builder.HasIndex(t => new { t.BoardId, t.ArchivedAt }); // the Archived tab, newest first
        // The board list (#37): its active tickets without reading the archived ones, which pile up.
        builder.HasIndex(t => new { t.BoardId, t.IsArchived });
        // Due-date reminders (#32, #37): open tickets with a date, a small share of all tickets over time.
        builder.HasIndex(t => t.DueDate).HasDatabaseName("IX_Tickets_DueDate_Open")
            .HasFilter("NOT \"IsArchived\" AND \"CompletedAt\" IS NULL AND \"DueDate\" IS NOT NULL");
        // Search (#33): ILIKE '%term%' on title and description text uses these instead of reading every ticket.
        builder.HasIndex(t => t.Title).HasMethod("gin").HasOperators("gin_trgm_ops");
        builder.HasIndex(t => t.DescriptionText).HasMethod("gin").HasOperators("gin_trgm_ops");
        builder.ToTable(t => t.HasCheckConstraint("CK_Tickets_Number", "\"Number\" > 0"));

        builder.HasOne(t => t.Board).WithMany().HasForeignKey(t => t.BoardId).OnDelete(DeleteBehavior.Cascade);
        // A column with tickets can't be deleted (ColumnService says COLUMN_HAS_TICKETS; this backs it up).
        builder.HasOne(t => t.Column).WithMany().HasForeignKey(t => t.ColumnId).OnDelete(DeleteBehavior.Restrict);
        // Users are disabled, never deleted.
        builder.HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.Reporter).WithMany().HasForeignKey(t => t.ReporterId).OnDelete(DeleteBehavior.Restrict);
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

public sealed class LabelConfiguration : IEntityTypeConfiguration<Label>
{
    public void Configure(EntityTypeBuilder<Label> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(l => l.Name).HasMaxLength(Label.MaxNameLength).IsRequired();
        builder.Property(l => l.NormalizedName).HasMaxLength(Label.MaxNameLength).IsRequired();
        builder.Property(l => l.Color).HasConversion<string>().HasMaxLength(20);
        // Case-insensitive uniqueness per board; LabelService checks first and says LABEL_NAME_TAKEN.
        builder.HasIndex(l => new { l.BoardId, l.NormalizedName }).IsUnique().HasFilter("\"DeletedAt\" IS NULL"); // a deleted one gives its name free
        builder.HasOne(l => l.Board).WithMany().HasForeignKey(l => l.BoardId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TicketLabelConfiguration : IEntityTypeConfiguration<TicketLabel>
{
    public void Configure(EntityTypeBuilder<TicketLabel> builder)
    {
        // Queries that only look at LabelId don't join the label, so its own filter wouldn't reach them.
        builder.HasQueryFilter(DeletedItems.Filter, tl => tl.Label.DeletedAt == null);
        builder.HasKey(tl => new { tl.TicketId, tl.LabelId });
        builder.HasIndex(tl => tl.LabelId);
        builder.HasOne(tl => tl.Ticket).WithMany(t => t.Labels).HasForeignKey(tl => tl.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(tl => tl.Label).WithMany().HasForeignKey(tl => tl.LabelId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TicketActivityConfiguration : IEntityTypeConfiguration<TicketActivity>
{
    public void Configure(EntityTypeBuilder<TicketActivity> builder)
    {
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(40);
        builder.Property(a => a.FieldName).HasMaxLength(CustomField.MaxNameLength);
        builder.HasIndex(a => new { a.TicketId, a.CreatedAt });
        // The board's Activity page (#232), newest first: everything, or what one person did (also who did anything at all).
        builder.HasIndex(a => new { a.BoardId, a.CreatedAt });
        builder.HasIndex(a => new { a.BoardId, a.ActorId, a.CreatedAt });
        builder.HasOne<Board>().WithMany().HasForeignKey(a => a.BoardId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.Ticket).WithMany(t => t.Activity).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.Actor).WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        // A file on a deleted ticket isn't deleted itself: AttachmentService looks at the ticket too.
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(a => a.FileName).HasMaxLength(Attachment.MaxFileNameLength).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(255).IsRequired();
        // Rows go with their ticket; AttachmentService and TicketService delete the files.
        builder.HasOne(a => a.Ticket).WithMany(t => t.Attachments).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.UploadedBy).WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.TicketId);
        // The sweep looks for old inline images per board.
        builder.HasIndex(a => new { a.BoardId, a.IsInline, a.CreatedAt });
    }
}

public sealed class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(c => c.Body).HasMaxLength(Comment.MaxBodyLength).IsRequired();
        // uuid[]; existing comments notified nobody of a mention.
        builder.Property(c => c.NotifiedMentions).HasDefaultValueSql("'{}'::uuid[]");
        // A ticket's comments, newest first.
        builder.HasIndex(c => new { c.TicketId, c.CreatedAt });
        // Search (#259), like the text of a ticket.
        builder.HasIndex(c => c.BodyText).HasMethod("gin").HasOperators("gin_trgm_ops");
        // Kept on archive, removed with the ticket.
        builder.HasOne(c => c.Ticket).WithMany(t => t.Comments).HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TicketWatcherConfiguration : IEntityTypeConfiguration<TicketWatcher>
{
    public void Configure(EntityTypeBuilder<TicketWatcher> builder)
    {
        builder.HasKey(w => new { w.TicketId, w.UserId });
        // Member removal and "what do I watch" go by user.
        builder.HasIndex(w => w.UserId);
        builder.HasOne(w => w.Ticket).WithMany(t => t.Watchers).HasForeignKey(w => w.TicketId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(w => w.User).WithMany().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
