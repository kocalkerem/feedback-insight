using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FeedbackInsight.Data;

// Used only by `dotnet ef`; migrations are generated without a live database.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FeedbackDbContext>
{
    public FeedbackDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FeedbackDbContext>()
            .UseSqlServer("Server=design-time;Database=feedbackdb")
            .Options);
}
