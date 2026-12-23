using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MarketingKanban.Infrastructure.Persistence.Configurations;

public sealed class FeedbackReportConfiguration : IEntityTypeConfiguration<FeedbackReport>
{
    public void Configure(EntityTypeBuilder<FeedbackReport> builder)
    {
        builder.Property(r => r.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Summary).HasMaxLength(FeedbackReport.MaxSummaryLength).IsRequired();
        builder.Property(r => r.AppVersion).HasMaxLength(FeedbackReport.MaxVersionLength).IsRequired();
        // The page: open or done, newest first. And the limit: one person's of the last day.
        builder.HasIndex(r => new { r.DoneAt, r.CreatedAt });
        builder.HasIndex(r => new { r.ReporterId, r.CreatedAt });
        builder.HasOne(r => r.Reporter).WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.Answers).WithOne().HasForeignKey(a => a.ReportId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class FeedbackAnswerConfiguration : IEntityTypeConfiguration<FeedbackAnswer>
{
    public void Configure(EntityTypeBuilder<FeedbackAnswer> builder)
    {
        builder.ToTable("FeedbackAnswers");
        builder.HasKey(a => new { a.ReportId, a.Question });
        builder.Property(a => a.Question).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Text).HasMaxLength(FeedbackReport.MaxAnswerLength).IsRequired();
    }
}
