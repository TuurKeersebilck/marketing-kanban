using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class NotificationDefaultConfiguration : IEntityTypeConfiguration<NotificationDefault>
{
    public void Configure(EntityTypeBuilder<NotificationDefault> builder)
    {
        builder.HasKey(d => d.Event);
        builder.Property(d => d.Event).HasConversion<string>().HasMaxLength(40);
    }
}

public sealed class UserNotificationPreferenceConfiguration : IEntityTypeConfiguration<UserNotificationPreference>
{
    public void Configure(EntityTypeBuilder<UserNotificationPreference> builder)
    {
        builder.HasKey(p => new { p.UserId, p.Event });
        builder.Property(p => p.Event).HasConversion<string>().HasMaxLength(40);
        // Users are disabled, never deleted.
        builder.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PendingNotificationConfiguration : IEntityTypeConfiguration<PendingNotification>
{
    public void Configure(EntityTypeBuilder<PendingNotification> builder)
    {
        builder.Property(n => n.Event).HasConversion<string>().HasMaxLength(40);
        builder.Property(n => n.Text).HasMaxLength(PendingNotification.MaxTextLength).IsRequired();
        // The digest groups by recipient and ticket and looks for groups whose first row is old enough.
        builder.HasIndex(n => new { n.RecipientId, n.TicketId, n.CreatedAt });
        builder.HasIndex(n => n.CreatedAt);
        // A deleted ticket sends nothing.
        builder.HasOne(n => n.Ticket).WithMany().HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Cascade);
        // Neither does a deleted comment (#216). The index is for that delete.
        builder.HasIndex(n => n.CommentId).HasFilter("\"CommentId\" IS NOT NULL");
        builder.HasOne<Comment>().WithMany().HasForeignKey(n => n.CommentId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(n => n.Recipient).WithMany().HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(n => n.Actor).WithMany().HasForeignKey(n => n.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InboxItemConfiguration : IEntityTypeConfiguration<InboxItem>
{
    public void Configure(EntityTypeBuilder<InboxItem> builder)
    {
        builder.Property(n => n.Event).HasConversion<string>().HasMaxLength(40);
        builder.Property(n => n.Text).HasMaxLength(PendingNotification.MaxTextLength).IsRequired();
        // The bell reads a person's newest first and counts their unread ones; the cleanup goes by age.
        builder.HasIndex(n => new { n.RecipientId, n.CreatedAt });
        builder.HasIndex(n => new { n.RecipientId, n.TicketId }).HasFilter("\"ReadAt\" IS NULL");
        builder.HasIndex(n => n.CreatedAt);
        builder.HasOne(n => n.Ticket).WithMany().HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Cascade);
        // A deleted comment leaves the bell (#216). The index is for that delete.
        builder.HasIndex(n => n.CommentId).HasFilter("\"CommentId\" IS NOT NULL");
        builder.HasOne<Comment>().WithMany().HasForeignKey(n => n.CommentId).OnDelete(DeleteBehavior.Cascade);
        // Users are disabled, never deleted.
        builder.HasOne(n => n.Recipient).WithMany().HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(n => n.Actor).WithMany().HasForeignKey(n => n.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SentReminderConfiguration : IEntityTypeConfiguration<SentReminder>
{
    public void Configure(EntityTypeBuilder<SentReminder> builder)
    {
        // Once per ticket, person, kind and due date, also with two instances sending at once.
        builder.HasKey(r => new { r.TicketId, r.UserId, r.Kind, r.DueDate });
        builder.Property(r => r.Kind).HasConversion<string>().HasMaxLength(40);
        builder.HasOne<Ticket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
