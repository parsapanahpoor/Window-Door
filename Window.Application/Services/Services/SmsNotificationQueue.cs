using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Window.Application.Convertors;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Notification;

namespace Window.Application.Services.Services;

public sealed class SmsDispatchHooks
{
    public Func<ulong, CancellationToken, Task>? BeforeClaim { get; init; }
    public Func<ulong, CancellationToken, Task>? AfterClaim { get; init; }
    public Func<ulong, CancellationToken, Task>? BeforeSend { get; init; }
}

public sealed class SmsNotificationQueue(
    WindowDbContext context,
    ISMSService sms,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<SmsNotificationQueue> logger,
    IServiceScopeFactory scopeFactory) : ISmsNotificationQueue
{
    internal const string SellerStatusTemplate = "ChangeSellerInformationStatus";
    private const int MaxAttempts = 5;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    public async Task<SmsNotificationEnqueueResult> EnqueueAsync(
        SmsNotificationKind kind,
        string eventKey,
        string recipientMobile,
        string? token1 = null,
        string? token2 = null,
        string? token3 = null,
        ulong? recipientUserId = null,
        CancellationToken cancellationToken = default)
    {
        var mobile = MobileNumber.Normalize(recipientMobile);
        if (mobile is null || string.IsNullOrWhiteSpace(eventKey))
            return SmsNotificationEnqueueResult.InvalidRecipient;

        var duplicate = await context.SmsNotificationOutbox
            .AsNoTracking()
            .AnyAsync(row => row.EventKey == eventKey && row.RecipientMobile == mobile, cancellationToken);

        var pendingDuplicate = context.SmsNotificationOutbox.Local
            .Any(row => row.EventKey == eventKey && row.RecipientMobile == mobile);

        if (duplicate || pendingDuplicate)
            return SmsNotificationEnqueueResult.Duplicate;

        var (enabled, template) = ReadSettings(kind);
        var now = timeProvider.GetUtcNow();

        context.SmsNotificationOutbox.Add(new SmsNotificationOutbox
        {
            Kind = kind,
            EventKey = eventKey,
            RecipientMobile = mobile,
            RecipientUserId = recipientUserId,
            Token1 = token1,
            Token2 = token2,
            Token3 = token3,
            Status = enabled && template.Length > 0 ? SmsNotificationStatus.Pending : SmsNotificationStatus.Disabled,
            Attempts = 0,
            NextAttemptAtUtc = now,
            CreateDate = DateTime.Now,
            IsDelete = false
        });

        return enabled && template.Length > 0
            ? SmsNotificationEnqueueResult.Queued
            : SmsNotificationEnqueueResult.Disabled;
    }

    public Task<int> DispatchAsync(string workerId, int batchSize = 20, CancellationToken cancellationToken = default)
        => DispatchAsync(workerId, batchSize, null, cancellationToken);

    /// <summary>
    /// Uses a dedicated DbContext from a new scope. Each row is claimed immediately before its
    /// own send; every result write is conditional on the current ClaimToken and Sending state.
    /// </summary>
    public async Task<int> DispatchAsync(string workerId, int batchSize, SmsDispatchHooks? hooks, CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0) return 0;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WindowDbContext>();

        var sent = 0;
        for (var processed = 0; processed < batchSize; processed++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidateNow = timeProvider.GetUtcNow();
            var candidateId = await db.SmsNotificationOutbox
                .AsNoTracking()
                .Where(row => !row.IsDelete
                    && row.NextAttemptAtUtc <= candidateNow
                    && ((row.Status == SmsNotificationStatus.Pending
                            && (row.LeaseUntilUtc == null || row.LeaseUntilUtc < candidateNow))
                        || (row.Status == SmsNotificationStatus.Sending
                            && row.LeaseUntilUtc != null && row.LeaseUntilUtc < candidateNow)))
                .OrderBy(row => row.Id)
                .Select(row => row.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (candidateId == 0) break;

            if (hooks?.BeforeClaim is not null)
                await hooks.BeforeClaim(candidateId, cancellationToken);

            var claimToken = Guid.NewGuid();
            var now = timeProvider.GetUtcNow();
            var claimed = await db.SmsNotificationOutbox
                .Where(row => row.Id == candidateId
                    && !row.IsDelete
                    && row.NextAttemptAtUtc <= now
                    && ((row.Status == SmsNotificationStatus.Pending
                            && (row.LeaseUntilUtc == null || row.LeaseUntilUtc < now))
                        || (row.Status == SmsNotificationStatus.Sending
                            && row.LeaseUntilUtc != null && row.LeaseUntilUtc < now)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.ClaimToken, claimToken)
                    .SetProperty(row => row.LeaseUntilUtc, now + LeaseDuration)
                    .SetProperty(row => row.Status, SmsNotificationStatus.Sending), cancellationToken);

            if (claimed != 1)
                continue;

            if (hooks?.AfterClaim is not null)
                await hooks.AfterClaim(candidateId, cancellationToken);

            var row = await db.SmsNotificationOutbox
                .AsNoTracking()
                .SingleOrDefaultAsync(r => r.Id == candidateId && r.ClaimToken == claimToken, cancellationToken);

            // Never send or write for a lease that was lost while waiting.
            if (row is null || row.LeaseUntilUtc is null || row.LeaseUntilUtc <= timeProvider.GetUtcNow())
            {
                logger.LogWarning("SMS outbox {EventId} lost its lease before send (worker {Worker})", candidateId, workerId);
                continue;
            }

            var (enabled, template) = ReadSettings(row.Kind);
            if (!enabled || template.Length == 0)
            {
                await db.SmsNotificationOutbox
                    .Where(r => r.Id == row.Id && r.ClaimToken == claimToken && r.Status == SmsNotificationStatus.Sending)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(r => r.Status, SmsNotificationStatus.Disabled)
                        .SetProperty(r => r.ClaimToken, (Guid?)null)
                        .SetProperty(r => r.LeaseUntilUtc, (DateTimeOffset?)null), cancellationToken);
                continue;
            }

            if (hooks?.BeforeSend is not null)
                await hooks.BeforeSend(candidateId, cancellationToken);

            // Narrow the race window: re-read ownership and lease right before the external call.
            // A concurrent takeover after this check and before the provider request is still possible.
            var sendNow = timeProvider.GetUtcNow();
            var stillOwned = await db.SmsNotificationOutbox
                .AsNoTracking()
                .AnyAsync(r => r.Id == row.Id
                    && !r.IsDelete
                    && r.Status == SmsNotificationStatus.Sending
                    && r.ClaimToken == claimToken
                    && r.LeaseUntilUtc != null
                    && r.LeaseUntilUtc > sendNow, cancellationToken);

            if (!stillOwned)
            {
                logger.LogWarning("SMS outbox {EventId} lost its claim immediately before send (worker {Worker})", row.Id, workerId);
                continue;
            }

            // Re-check the linked recipient immediately before sending. A changed mobile is not
            // transferred automatically to another account with the same number.
            if (row.RecipientUserId is ulong recipientId)
            {
                var recipient = await db.Users.AsNoTracking()
                    .Where(user => user.Id == recipientId)
                    .Select(user => new { user.IsDelete, user.IsBan, user.IsMobileConfirm, user.Mobile, user.IsAdmin, Excluded = EF.Property<bool>(user, MobileLoginKey.Excluded) })
                    .SingleOrDefaultAsync(cancellationToken);

                var normalized = recipient is null ? null : MobileNumber.Normalize(recipient.Mobile);
                var ineligible = recipient is null || recipient.IsDelete || recipient.IsBan || recipient.Excluded || !recipient.IsMobileConfirm
                    || normalized != row.RecipientMobile;

                if (!ineligible && row.Kind is SmsNotificationKind.SellerRegisteredAdmin or SmsNotificationKind.SellerReviewRequestedAdmin)
                {
                    ineligible = !recipient!.IsAdmin && !await db.UserRoles.AsNoTracking()
                        .AnyAsync(assignment => assignment.UserId == recipientId
                            && !assignment.IsDelete
                            && !assignment.Role.IsDelete
                            && assignment.Role.RoleUniqueName == SellerRegistrationNotifier.AdminRoleUniqueName,
                            cancellationToken);
                }

                if (ineligible)
                {
                    await db.SmsNotificationOutbox
                        .Where(item => item.Id == row.Id && item.ClaimToken == claimToken && item.Status == SmsNotificationStatus.Sending)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(item => item.Status, SmsNotificationStatus.Skipped)
                            .SetProperty(item => item.LastError, "recipient no longer eligible")
                            .SetProperty(item => item.ClaimToken, (Guid?)null)
                            .SetProperty(item => item.LeaseUntilUtc, (DateTimeOffset?)null), cancellationToken);
                    continue;
                }
            }

            var messageToken1 = row.Token1 ?? string.Empty;
            var messageToken3 = row.Token3;
            if (row.Kind is SmsNotificationKind.SubscriptionExpiringSeller or SmsNotificationKind.SubscriptionExpiredSeller)
            {
                var parts = row.EventKey.Split(':');
                SubscriptionReminder? eligible = null;
                if (parts.Length == 3 && parts[0] == "SubscriptionReminder" && ulong.TryParse(parts[1], out var marketId))
                    eligible = await new SubscriptionReminderService(db, this, timeProvider).GetEligibleAsync(marketId, cancellationToken);
                if (eligible == null || eligible.EventKey != row.EventKey || eligible.Mobile != row.RecipientMobile
                    || eligible.Kind != row.Kind || eligible.End.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) != row.Token3)
                {
                    await db.SmsNotificationOutbox.Where(r => r.Id == row.Id && r.ClaimToken == claimToken && r.Status == SmsNotificationStatus.Sending)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, SmsNotificationStatus.Skipped)
                            .SetProperty(r => r.LastError, "subscription reminder is no longer current")
                            .SetProperty(r => r.ClaimToken, (Guid?)null).SetProperty(r => r.LeaseUntilUtc, (DateTimeOffset?)null), cancellationToken);
                    continue;
                }

                var companyName = await db.MarketPersonalInfo.AsNoTracking()
                    .Where(info => !info.IsDelete && info.MarketId == eligible.MarketId && info.UserId == eligible.UserId)
                    .OrderByDescending(info => info.Id)
                    .Select(info => info.CompanyName)
                    .FirstOrDefaultAsync(cancellationToken);
                messageToken1 = !string.IsNullOrWhiteSpace(companyName)
                    ? companyName.Trim()
                    : await db.Market.AsNoTracking()
                        .Where(market => !market.IsDelete && market.Id == eligible.MarketId)
                        .Select(market => market.MarketName)
                        .FirstOrDefaultAsync(cancellationToken) ?? "فروشگاه";

                messageToken3 = eligible.End.ToShamsi();
            }

            string? messageId = null;
            string? providerStatus = null;
            var failed = false;
            try
            {
                var result = await sms.SendLookupSMS(row.RecipientMobile, messageToken1, row.Token2, messageToken3, template);
                if (result is null)
                {
                    failed = true;
                }
                else
                {
                    messageId = result.Messageid.ToString();
                    providerStatus = result.Status.ToString();
                }
            }
            catch (Exception ex)
            {
                failed = true;
                logger.LogWarning("SMS outbox {EventId} provider call failed with {ErrorType} (worker {Worker})", row.Id, ex.GetType().Name, workerId);
            }

            int updated;
            if (failed)
            {
                var nextAttempts = row.Attempts + 1;
                var exhausted = nextAttempts >= MaxAttempts;
                var nextAttemptAt = exhausted
                    ? row.NextAttemptAtUtc
                    : timeProvider.GetUtcNow().AddMinutes(Math.Min(60, Math.Pow(2, nextAttempts)));
                var error = exhausted
                    ? "provider failed or rejected the message after the attempt limit"
                    : "provider failed or rejected the message";

                updated = await db.SmsNotificationOutbox
                    .Where(r => r.Id == row.Id && r.ClaimToken == claimToken && r.Status == SmsNotificationStatus.Sending)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(r => r.Attempts, nextAttempts)
                        .SetProperty(r => r.Status, exhausted ? SmsNotificationStatus.Failed : SmsNotificationStatus.Pending)
                        .SetProperty(r => r.NextAttemptAtUtc, nextAttemptAt)
                        .SetProperty(r => r.LastError, error)
                        .SetProperty(r => r.ClaimToken, (Guid?)null)
                        .SetProperty(r => r.LeaseUntilUtc, (DateTimeOffset?)null), cancellationToken);
            }
            else
            {
                updated = await db.SmsNotificationOutbox
                    .Where(r => r.Id == row.Id && r.ClaimToken == claimToken && r.Status == SmsNotificationStatus.Sending)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(r => r.Status, SmsNotificationStatus.Sent)
                        .SetProperty(r => r.ProviderMessageId, messageId)
                        .SetProperty(r => r.ProviderStatus, providerStatus)
                        .SetProperty(r => r.SentAtUtc, timeProvider.GetUtcNow())
                        .SetProperty(r => r.LastError, (string?)null)
                        .SetProperty(r => r.ClaimToken, (Guid?)null)
                        .SetProperty(r => r.LeaseUntilUtc, (DateTimeOffset?)null), cancellationToken);
            }

            if (updated == 1 && !failed) sent++;
            if (updated == 0)
                logger.LogWarning("SMS outbox {EventId} result discarded because the claim was lost (worker {Worker})", row.Id, workerId);
        }

        return sent;
    }

    private (bool Enabled, string Template) ReadSettings(SmsNotificationKind kind)
    {
        var section = configuration.GetSection($"SmsNotifications:{kind}");
        var statusNotification = kind == SmsNotificationKind.SellerInformationStatusChanged;
        var enabled = bool.TryParse(section["Enabled"], out var value) ? value : statusNotification;
        var template = section["Template"]?.Trim() ?? (statusNotification ? SellerStatusTemplate : string.Empty);
        return (enabled, template);
    }
}
