using Microsoft.EntityFrameworkCore;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Notification;

namespace Window.Application.Services.Services;

/// <summary>
/// Generates the new-seller notification once per store, inside the caller's transaction.
/// The caller must SaveChanges for the flag and outbox rows to persist or roll back together.
/// </summary>
public static class SellerRegistrationNotifier
{
    public const string AdminRoleUniqueName = "Admin";

    public static async Task<bool> TryEnqueueAsync(
        WindowDbContext db,
        ISmsNotificationQueue queue,
        ulong marketId,
        CancellationToken cancellationToken = default)
    {
        var market = await db.Market.AsNoTracking().FirstOrDefaultAsync(m => m.Id == marketId && !m.IsDelete, cancellationToken);
        if (market is null || market.SellerRegistrationNotifiedAtUtc is not null) return false;

        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == market.UserId, cancellationToken);
        if (owner is null || owner.IsDelete || owner.IsBan || !owner.IsMobileConfirm) return false;
        if (MobileNumber.Normalize(owner.Mobile) is null) return false;

        // Claim the one-time event atomically. A concurrent writer sees 0 and does nothing.
        var claimed = await db.Market
            .Where(item => item.Id == market.Id && !item.IsDelete && item.SellerRegistrationNotifiedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.SellerRegistrationNotifiedAtUtc, DateTime.UtcNow), cancellationToken);

        if (claimed != 1) return false;

        var adminRoleIds = await db.UserRoles.AsNoTracking()
            .Where(assignment => !assignment.IsDelete
                && !assignment.Role.IsDelete
                && assignment.Role.RoleUniqueName == AdminRoleUniqueName)
            .Select(assignment => assignment.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var admins = await db.Users.AsNoTracking()
            .Where(user => !user.IsDelete && !user.IsBan && user.IsMobileConfirm
                && !EF.Property<bool>(user, MobileLoginKey.Excluded)
                && (user.IsAdmin || adminRoleIds.Contains(user.Id)))
            .Select(user => new { user.Id, user.Mobile })
            .ToListAsync(cancellationToken);

        // One message per normalized mobile; a multi-role admin is included once.
        var recipients = admins
            .Select(admin => new { admin.Id, Mobile = MobileNumber.Normalize(admin.Mobile) })
            .Where(admin => admin.Mobile is not null)
            .GroupBy(admin => admin.Mobile!)
            .Select(group => group.OrderBy(admin => admin.Id).First())
            .ToList();

        // The flag was claimed above; the caller's transaction persists the outbox rows with it.
        foreach (var recipient in recipients)
        {
            await queue.EnqueueAsync(
                SmsNotificationKind.SellerRegisteredAdmin,
                $"SellerRegistered:{market.Id}",
                recipient.Mobile!,
                market.Id.ToString(),
                market.MarketName,
                recipientUserId: recipient.Id,
                cancellationToken: cancellationToken);
        }

        return true;
    }
}
