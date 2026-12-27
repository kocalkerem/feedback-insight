namespace FeedbackInsight.Classifier.Worker;

// Waits until every dependency works again.
public sealed class RecoveryProbe(
    IEnumerable<IDependencyCheck> checks,
    TimeProvider timeProvider,
    ILogger<RecoveryProbe> logger)
{
    // The last delay repeats.
    internal static readonly TimeSpan[] Delays =
        [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)];

    public async Task WaitUntilAvailableAsync(int firstAttempt, CancellationToken cancellationToken)
    {
        for (var attempt = firstAttempt; ; attempt++)
        {
            await Task.Delay(Delays[Math.Min(attempt, Delays.Length - 1)], timeProvider, cancellationToken);
            if (await AreAllAvailableAsync(cancellationToken))
            {
                return;
            }
        }
    }

    private async Task<bool> AreAllAvailableAsync(CancellationToken cancellationToken)
    {
        foreach (var check in checks)
        {
            try
            {
                await check.CheckAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("{Check} still fails: {Error}", check.GetType().Name, ex.Message);
                return false;
            }
        }

        return true;
    }
}
