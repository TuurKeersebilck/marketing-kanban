using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class CustomFieldConfiguration : IEntityTypeConfiguration<CustomField>
{
    public void Configure(EntityTypeBuilder<CustomField> builder)
    {
        builder.HasQueryFilter(DeletedItems.Filter, x => x.DeletedAt == null);
        builder.Property(f => f.Name).HasMaxLength(CustomField.MaxNameLength).IsRequired();
        builder.Property(f => f.NormalizedName).HasMaxLength(CustomField.MaxNameLength).IsRequired();
        builder.Property(f => f.Type).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(f => f.Key);
        builder.HasIndex(f => new { f.BoardId, f.NormalizedName }).IsUnique().HasFilter("\"DeletedAt\" IS NULL"); // a deleted one gives its name free
        builder.HasOne(f => f.Board).WithMany().HasForeignKey(f => f.BoardId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class CustomFieldOptionConfiguration : IEntityTypeConfiguration<CustomFieldOption>
{
    public void Configure(EntityTypeBuilder<CustomFieldOption> builder)
    {
        builder.Property(o => o.Name).HasMaxLength(CustomField.MaxNameLength).IsRequired();
        builder.Property(o => o.NormalizedName).HasMaxLength(CustomField.MaxNameLength).IsRequired();
        builder.ToTable("CustomFieldOptions");
        // Names are unique per field too: BoardFieldService checks it, because two options can swap names in one save.
        builder.HasIndex(o => new { o.FieldId, o.Position });
        builder.HasOne(o => o.Field).WithMany(f => f.Options).HasForeignKey(o => o.FieldId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TicketFieldValueConfiguration : IEntityTypeConfiguration<TicketFieldValue>
{
    public void Configure(EntityTypeBuilder<TicketFieldValue> builder)
    {
        // Queries that only look at FieldId don't join the field, so its own filter wouldn't reach them.
        builder.HasQueryFilter(DeletedItems.Filter, v => v.Field.DeletedAt == null);
        builder.HasKey(v => new { v.TicketId, v.FieldId });
        // "How many tickets have this", and deleting a field or an option.
        builder.HasIndex(v => v.FieldId);
        builder.HasIndex(v => v.OptionId);
        builder.Property(v => v.Value).HasMaxLength(CustomField.MaxTextLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_TicketFieldValues_One", "(\"Value\" IS NULL) <> (\"OptionId\" IS NULL)"));
        builder.HasOne(v => v.Ticket).WithMany(t => t.FieldValues).HasForeignKey(v => v.TicketId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(v => v.Field).WithMany().HasForeignKey(v => v.FieldId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(v => v.Option).WithMany().HasForeignKey(v => v.OptionId).OnDelete(DeleteBehavior.Cascade);
    }
}
