using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Notification;

namespace Window.Application.Services.Services;

public static class SellerReviewNotifier
{
    /// <summary>
    /// Enqueues one admin message per review cycle. The caller owns the transaction and only calls
    /// this when a new cycle starts; the outbox unique key also prevents duplicates per recipient.
    /// </summary>
    public static async Task<int> TryEnqueueAsync(
        WindowDbContext db,
        ISmsNotificationQueue queue,
        ulong marketId,
        Guid reviewCycleId,
        string storeName,
        CancellationToken cancellationToken = default)
    {
        var recipients = await AdminRecipients.GetEligibleAsync(db, cancellationToken);

        foreach (var recipient in recipients)
        {
            await queue.EnqueueAsync(
                SmsNotificationKind.SellerReviewRequestedAdmin,
                $"SellerReviewRequested:{marketId}:{reviewCycleId:N}",
                recipient.Mobile,
                marketId.ToString(),
                storeName,
                recipientUserId: recipient.Id,
                cancellationToken: cancellationToken);
        }

        return recipients.Count;
    }
}
