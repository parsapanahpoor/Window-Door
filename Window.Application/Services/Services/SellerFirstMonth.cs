using Microsoft.EntityFrameworkCore;
using Window.Data.Context;
using Window.Domain.Entities.Market;

namespace Window.Application.Services.Services;

public static class SellerFirstMonth
{
    public static bool CanPay(Market market) =>
        market.FirstMonthTariff is > 0 && market.FirstMonthPaymentReference is null
        && market.MarketPersonalsInfoState is
            MarketPersonalsInfoState.WaitingForConfirmPersonalInformations or
            MarketPersonalsInfoState.Rejected or
            MarketPersonalsInfoState.WaitingForPyedFromSeller or
            MarketPersonalsInfoState.AcceptedPersonalInformation;

    public static bool IsApproved(Market market) => market.MarketPersonalsInfoState is
        MarketPersonalsInfoState.WaitingForPyedFromSeller or MarketPersonalsInfoState.AcceptedPersonalInformation;

    // The calling transaction must hold a lock on the market row.
    public static void Activate(WindowDbContext db, Market market, MarketPersonalInfo profile, int amount)
    {
        var activatedAt = DateTime.Now;
        db.MarketChargeInfo.Add(new MarketChargeInfo
        {
            MarketId = market.Id,
            UserId = market.UserId,
            CreateDate = activatedAt,
            StartDate = activatedAt,
            EndDate = activatedAt.AddDays(30),
            CurrentAccountCharge = true,
            Price = amount
        });
        market.MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount;
        profile.MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount;
    }

    public static Task LockAsync(WindowDbContext db, ulong marketId, CancellationToken ct = default) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM dbo.Market WITH (UPDLOCK, ROWLOCK) WHERE Id = {marketId} AND IsDelete = 0", ct);
}
