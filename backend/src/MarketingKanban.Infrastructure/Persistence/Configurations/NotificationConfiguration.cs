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
