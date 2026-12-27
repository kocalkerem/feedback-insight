using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Classifier.Worker;

// Throws while the dependency cannot do its part of processing a message.
public interface IDependencyCheck
{
    Task CheckAsync(CancellationToken cancellationToken);
}

public sealed class SqlCheck(IServiceScopeFactory scopeFactory) : IDependencyCheck
{
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FeedbackDbContext>();
        // Reads the real table, so a missing schema or permission fails too.
        await dbContext.Feedback.AnyAsync(f => f.Id == Guid.Empty, cancellationToken);
    }
}

public sealed class LlmCheck(IFeedbackClassifier classifier) : IDependencyCheck
{
    // Unique text, so the gateway cache cannot answer for the model.
    public Task CheckAsync(CancellationToken cancellationToken) =>
        classifier.ClassifyAsync($"Connection check {Guid.NewGuid():N}", cancellationToken);
}
