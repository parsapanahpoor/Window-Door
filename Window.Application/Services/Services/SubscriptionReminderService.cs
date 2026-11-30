using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Notification;
namespace Window.Application.Services.Services;

public sealed record SubscriptionReminder(ulong MarketId, ulong UserId, string Mobile, DateTime End, int Days, SmsNotificationKind Kind, string EventKey);

public sealed class SubscriptionReminderService(WindowDbContext db, ISmsNotificationQueue queue, TimeProvider clock)
{
    public static TimeZoneInfo Tehran => TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Iran Standard Time" : "Asia/Tehran");
    public static DateTime TehranNow(TimeProvider clock) => TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Tehran).DateTime;
    // Legacy charge creation uses DateTime.Now. Unspecified persisted values are Tehran wall time.
    public static DateTime LocalEnd(DateTime value) => value.Kind == DateTimeKind.Utc ? TimeZoneInfo.ConvertTimeFromUtc(value, Tehran) : DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
    public static (int Days, SmsNotificationKind Kind)? Evaluate(DateTime end, DateTime now)
    {
        var days = (end.Date - now.Date).Days;
        if (days > 2 || days < -3) return null;
        return (Math.Abs(days), end > now ? SmsNotificationKind.SubscriptionExpiringSeller : SmsNotificationKind.SubscriptionExpiredSeller);
    }
    public async Task<SubscriptionReminder?> GetEligibleAsync(ulong marketId, CancellationToken ct = default)
    {
        var now = TehranNow(clock);
        if (now.Hour < 8) return null;
        var owner = await db.Market.AsNoTracking().Where(m => m.Id == marketId && !m.IsDelete)
            .Join(db.Users.Where(u => !u.IsDelete && !u.IsBan && u.IsMobileConfirm && !EF.Property<bool>(u, MobileLoginKey.Excluded)), m => m.UserId, u => u.Id,
                (m,u) => new { u.Id, u.Mobile }).SingleOrDefaultAsync(ct);
        var mobile = owner == null ? null : MobileNumber.Normalize(owner.Mobile);
        if (mobile == null) return null;
        var periods = await db.MarketChargeInfo.AsNoTracking().Where(c => c.MarketId == marketId && !c.IsDelete && c.EndDate > c.StartDate).OrderBy(c => c.StartDate).Select(c => new { c.StartDate,c.EndDate }).ToListAsync(ct);
        DateTime? end = null;
        foreach (var period in periods)
        {
            var start = LocalEnd(period.StartDate);
            var stop = LocalEnd(period.EndDate);
            if (start <= now) end = end == null || stop > end ? stop : end;
            else if (end != null && start <= end && stop > end) end = stop;
        }
        if (end == null || Evaluate(end.Value, now) is not { } match) return null;
        return new(marketId, owner!.Id, mobile, end.Value, match.Days, match.Kind,
            $"SubscriptionReminder:{marketId}:{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
    }
    public async Task<int> EnqueueTodayAsync(CancellationToken ct = default)
    {
        if (TehranNow(clock).Hour < 8) return 0;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var ids = await db.MarketChargeInfo.Where(c => !c.IsDelete).Select(c => c.MarketId).Distinct().ToListAsync(ct);
        var count = 0;
        foreach (var id in ids)
        {
            var reminder = await GetEligibleAsync(id, ct);
            if (reminder == null) continue;
            if (await db.SmsNotificationOutbox.AnyAsync(row => row.EventKey == reminder.EventKey, ct)) continue;
            var result = await queue.EnqueueAsync(reminder.Kind, reminder.EventKey, reminder.Mobile,
                reminder.MarketId.ToString(CultureInfo.InvariantCulture), reminder.Days.ToString(CultureInfo.InvariantCulture), reminder.End.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture), reminder.UserId, ct);
            if (result is SmsNotificationEnqueueResult.Queued or SmsNotificationEnqueueResult.Disabled) count++;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return count;
    }
}
