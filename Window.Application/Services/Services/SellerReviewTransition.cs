using Microsoft.EntityFrameworkCore;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Market;
namespace Window.Application.Services.Services;
public static class SellerReviewTransition
{
    // The caller owns the transaction for the edit and this transition.
    public static async Task ApplyAsync(WindowDbContext db, ISmsNotificationQueue? queue, ulong userId, CancellationToken ct = default)
    {
        var market = await db.Market.FirstOrDefaultAsync(m => m.UserId == userId && !m.IsDelete, ct)
            ?? throw new InvalidOperationException("The seller has no store.");
        var newCycle = market.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForConfirmPersonalInformations || market.ReviewCycleId == null;
        market.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForConfirmPersonalInformations;
        if (newCycle) market.ReviewCycleId = Guid.NewGuid();
        var profile = await db.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete, ct);
        if (profile != null) profile.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForConfirmPersonalInformations;
        if (newCycle && queue != null) await SellerReviewNotifier.TryEnqueueAsync(db, queue, market.Id, market.ReviewCycleId!.Value, market.MarketName, ct);
    }
}
