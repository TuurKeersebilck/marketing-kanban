using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.Property(u => u.DisplayName).HasMaxLength(100).IsRequired();
        builder.Property(u => u.WorkspaceRole).HasConversion<string>().HasMaxLength(20);
        // Identity's EmailIndex, made unique: one account per email (invites rely on it).
        builder.HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
        // Safety net: enabling someone at the moment they are erased can't bring the account back (#240).
        builder.ToTable(t => t.HasCheckConstraint("CK_Users_Erased", "\"ErasedAt\" IS NULL OR \"IsDisabled\""));
    }
}
