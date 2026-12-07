using Microsoft.EntityFrameworkCore;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Market;
namespace Window.Application.Services.Services;
public static class SellerReviewTransition
{
    // The caller owns the transaction for the edit and this transition.
    public static async Task ApplyAsync(WindowDbContext db, ISmsNotificationQueue? queue, ulong userId,
        CancellationToken ct = default, bool force = false)
    {
        if (force)
            await db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM [Market] WITH (UPDLOCK, ROWLOCK) WHERE [UserId] = {0} AND [IsDelete] = 0",
                new object[] { userId }, ct);

        var market = await db.Market.FirstOrDefaultAsync(m => m.UserId == userId && !m.IsDelete, ct)
            ?? throw new InvalidOperationException("The seller has no store.");

        // Initial and correction saves stay drafts until the seller explicitly submits.
        if (!force && market.MarketPersonalsInfoState is MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            or MarketPersonalsInfoState.Rejected)
            return;

        if (force && market.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
            && market.ReviewCycleId != null)
            return;

        var newCycle = market.MarketPersonalsInfoState != MarketPersonalsInfoState.WaitingForConfirmPersonalInformations || market.ReviewCycleId == null;
        market.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForConfirmPersonalInformations;
        if (newCycle)
        {
            market.ReviewCycleId = Guid.NewGuid();
            // Only an explicit submission records the submission time. Automatic edits
            // may start a cycle but must not borrow or invent an explicit timestamp.
            market.ReviewSubmittedAtUtc = force ? DateTime.UtcNow : null;
        }
        var profile = await db.MarketPersonalInfo.FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDelete, ct);
        if (profile != null) profile.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForConfirmPersonalInformations;
        if (newCycle && queue != null) await SellerReviewNotifier.TryEnqueueAsync(db, queue, market.Id, market.ReviewCycleId!.Value, market.MarketName, ct);
    }
}
