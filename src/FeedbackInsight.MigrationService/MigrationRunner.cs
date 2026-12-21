using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.MigrationService;

// Applies pending migrations once, then stops the host so dependants can start.
public class MigrationRunner(
    IServiceProvider serviceProvider,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationRunner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<FeedbackDbContext>();

            // Retries transient SQL failures as one unit, since the container may still be warming up.
            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(() => dbContext.Database.MigrateAsync(stoppingToken));

            logger.LogInformation("Database migrations applied.");
        }
        catch (Exception ex)
        {
            // Non-zero exit tells Aspire (and later a Kubernetes Job) that the migration failed.
            logger.LogError(ex, "Database migration failed.");
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }
}
