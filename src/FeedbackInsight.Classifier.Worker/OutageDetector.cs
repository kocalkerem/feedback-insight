using System.ClientModel;
using Azure.Messaging.ServiceBus;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using Polly;

namespace FeedbackInsight.Classifier.Worker;

/// <summary>
/// Tells "nothing can be processed now" apart from "this one message is bad". An unreachable LLM or SQL Server stops
/// receiving at once; any other failure only after several different messages in a row.
/// </summary>
public sealed class OutageDetector
{
    public const int SuspectMessagesBeforeOutage = 3;

    // SQL Server error numbers: command timeout, cannot open database, login failed.
    private const int CommandTimeout = -2;
    private const int CannotOpenDatabase = 4060;
    private const int LoginFailed = 18456;

    // Severity 20 and above ends the connection; "server not reachable" is reported this way too.
    private const byte FatalSeverity = 20;

    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _suspects = [];
    private TaskCompletionSource _outage = NewSignal();
    private int _resumesWithoutSuccess;

    // Completes when an outage is detected; Reset arms a new one.
    public Task OutageDetected
    {
        get { lock (_lock) { return _outage.Task; } }
    }

    // Grows while every resume runs into the same problem, so the next pause is longer.
    public int ResumesWithoutSuccess
    {
        get { lock (_lock) { return _resumesWithoutSuccess; } }
    }

    public void ReportSuccess()
    {
        lock (_lock)
        {
            _suspects.Clear();
            _resumesWithoutSuccess = 0;
        }
    }

    // Returns true when receiving must stop.
    public bool ReportFailure(Guid feedbackId, Exception exception)
    {
        var failure = Classify(exception);
        if (failure is FailureKind.Settlement)
        {
            return false;
        }

        lock (_lock)
        {
            // Redeliveries of one bad message count once.
            _suspects.Add(feedbackId);
            if (failure is FailureKind.Suspect && _suspects.Count < SuspectMessagesBeforeOutage)
            {
                return false;
            }

            _outage.TrySetResult();
            return true;
        }
    }

    // Call only while no message is in flight.
    public void Reset()
    {
        lock (_lock)
        {
            _suspects.Clear();
            _resumesWithoutSuccess++;
            _outage = NewSignal();
        }
    }

    internal static FailureKind Classify(Exception exception) => exception switch
    {
        // Status 0: no response arrived.
        ClientResultException { Status: 0 or 401 or 403 or 408 or 429 or >= 500 } => FailureKind.Outage,
        // ExecutionRejectedException covers Polly's timeout and open circuit.
        HttpRequestException or TimeoutException or OperationCanceledException or ExecutionRejectedException => FailureKind.Outage,
        // EF saw a transient SQL error and used up its retries.
        RetryLimitExceededException => FailureKind.Outage,
        // For example a lost lock: about this delivery only.
        ServiceBusException => FailureKind.Settlement,
        _ when FindSqlException(exception) is
            { Class: >= FatalSeverity } or { Number: CommandTimeout or CannotOpenDatabase or LoginFailed } => FailureKind.Outage,
        _ => FailureKind.Suspect,
    };

    private static SqlException? FindSqlException(Exception? exception)
    {
        while (exception is not (null or SqlException))
        {
            exception = exception.InnerException;
        }

        return exception as SqlException;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal enum FailureKind
{
    Suspect,
    Outage,
    Settlement,
}
