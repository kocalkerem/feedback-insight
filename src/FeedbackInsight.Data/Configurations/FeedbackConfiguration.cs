using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FeedbackInsight.Data.Configurations;

public class FeedbackConfiguration : IEntityTypeConfiguration<Feedback>
{
    public const int MaxTextLength = 4000;
    public const int MaxSourceLength = 50;
    public const int MaxCustomerRefLength = 100;

    public void Configure(EntityTypeBuilder<Feedback> builder)
    {
        // Id comes from the message, so the primary key doubles as the idempotency guard.
        // Nonclustered: SQL Server sorts uniqueidentifier by its last bytes, so UUID v7 would fragment a clustered key.
        builder.HasKey(f => f.Id).IsClustered(false);
        builder.Property(f => f.Id).ValueGeneratedNever();

        builder.Property(f => f.Text).HasMaxLength(MaxTextLength);
        builder.Property(f => f.Source).HasMaxLength(MaxSourceLength);
        builder.Property(f => f.CustomerRef).HasMaxLength(MaxCustomerRefLength);
        builder.Property(f => f.Category).HasMaxLength(50);
        builder.Property(f => f.ClassifierVersion).HasMaxLength(50);
        builder.Property(f => f.Sentiment).HasConversion<string>().HasMaxLength(20);
        builder.Property(f => f.Urgency).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(f => f.ReceivedAt).IsClustered();
    }
}
