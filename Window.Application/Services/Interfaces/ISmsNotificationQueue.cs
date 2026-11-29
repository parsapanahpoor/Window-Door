using Window.Domain.Entities.Notification;

namespace Window.Application.Services.Interfaces;

public enum SmsNotificationEnqueueResult
{
    Queued,
    Duplicate,
    InvalidRecipient,
    Disabled
}

public interface ISmsNotificationQueue
{
    /// <summary>
    /// Adds an outbox row to the caller's unit of work. It never saves, sends or commits.
    /// The caller must call SaveChanges/Commit for the row to persist or roll back with it.
    /// </summary>
    Task<SmsNotificationEnqueueResult> EnqueueAsync(
        SmsNotificationKind kind,
        string eventKey,
        string recipientMobile,
        string? token1 = null,
        string? token2 = null,
        string? token3 = null,
        ulong? recipientUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims and processes a bounded batch. Each row is claimed immediately before its own
    /// send and a result is written only if the worker still owns that claim. A provider
    /// timeout is ambiguous (the service may have accepted the message); delivery is therefore
    /// at-least-once in that case and no exactly-once guarantee is made.
    /// </summary>
    Task<int> DispatchAsync(string workerId, int batchSize = 20, CancellationToken cancellationToken = default);
}
