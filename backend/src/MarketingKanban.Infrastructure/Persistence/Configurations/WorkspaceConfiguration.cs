using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> builder)
    {
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Name).HasMaxLength(100).IsRequired();
        builder.Property(w => w.TimeZone).HasMaxLength(64).IsRequired();
        builder.Property(w => w.LogoContentType).HasMaxLength(20);
        // Only one row can ever exist.
        builder.ToTable(t => t.HasCheckConstraint("CK_Workspace_Singleton", $"\"Id\" = {Workspace.SingletonId}"));
        builder.HasData(new Workspace { Id = Workspace.SingletonId });
    }
}
