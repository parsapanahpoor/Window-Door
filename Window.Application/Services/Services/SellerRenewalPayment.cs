using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Window.Application.StticTools;
using Window.Data.Context;
using Window.Domain.DTOs.ZarinPal;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.Wallet;

namespace Window.Application.Services.Services;

public sealed class SellerRenewalPayment(WindowDbContext db, HttpClient gateway)
{
    public async Task<(string? GatewayUrl, string? Receipt, bool ActivatedFree)> BeginAsync(ulong userId, CancellationToken ct)
    {
        var marketId = await db.MarketUser.Where(item => !item.IsDelete && item.UserId == userId)
            .Select(item => (ulong?)item.MarketId).FirstOrDefaultAsync(ct);
        if (!marketId.HasValue) return default;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SellerFirstMonth.LockAsync(db, marketId.Value, ct);
        var market = await LoadMarketAsync(marketId.Value, userId, ct);
        if (market is null) return default;

        // A pending quote keeps its original amount even if an administrator changes the tariff.
        var pending = await Quotes(market.Id, userId).Where(item => !item.IsFinally).SingleOrDefaultAsync(ct);
        if (pending is not null)
        {
            var pendingAuthority = pending.WalletData.TrackingCode!;
            var receipt = await SettleAsync(market, pending, ct);
            if (receipt is null) return (GatewayUrl(pendingAuthority), null, false);

            await tx.CommitAsync(ct);
            return (null, receipt, false);
        }

        if (market.MarketPersonalsInfoState is not (MarketPersonalsInfoState.AcceptedPersonalInformation
                or MarketPersonalsInfoState.WaitingForPyedFromSeller
                or MarketPersonalsInfoState.DisAcctiveMarketAccount)
            || market.ActivationTariff < 0
            || await db.MarketChargeInfo.AnyAsync(item => item.MarketId == market.Id && !item.IsDelete
                && item.CurrentAccountCharge, ct)
            || (market.FirstMonthTariff.HasValue && !await db.MarketChargeInfo.AnyAsync(
                item => item.MarketId == market.Id && item.UserId == userId && !item.IsDelete, ct)))
            return default;

        if (market.ActivationTariff == 0)
        {
            if (!await SellerService.StageLegacyChargeAsync(db, market, 0)) return default;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (null, null, true);
        }

        if (!await db.MarketPersonalInfo.AnyAsync(item => item.MarketId == market.Id && item.UserId == userId && !item.IsDelete, ct))
            return default;

        using var response = await gateway.PostAsJsonAsync(URLs.requestUrl, new
        {
            merchant_id = FilePaths.merchant,
            amount = market.ActivationTariff,
            description = "شارژ حساب فروشگاه",
            callback_url = $"{FilePaths.SiteAddress.TrimEnd('/')}/ChargeAccount/{market.Id}"
        }, ct);
        if (!response.IsSuccessStatusCode) return default;

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!SellerFirstMonthPayment.TryData(json.RootElement, out var data, out var code) || code != 100
            || !data.TryGetProperty("authority", out var value) || value.ValueKind != JsonValueKind.String)
            return default;

        var authority = value.GetString();
        if (!SellerFirstMonthPayment.IsValidAuthority(authority)
            || await db.WalletData.AnyAsync(item => item.GatewayType == GatewayType.Zarinpal && item.TrackingCode == authority, ct))
            return default;

        db.Wallets.Add(new Wallet
        {
            UserId = userId,
            Price = market.ActivationTariff,
            TransactionType = TransactionType.Deposit,
            PaymentType = PaymentType.ChargeWallet,
            GatewayType = GatewayType.Zarinpal,
            Description = "پرداخت شارژ حساب فروشگاه",
            WalletData = new WalletData
            {
                GatewayType = GatewayType.Zarinpal,
                TrackingCode = authority,
                Token = Purpose(market.Id)
            }
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (GatewayUrl(authority!), null, false);
    }

    public async Task<string?> VerifyAsync(ulong marketId, ulong userId, string? authority, CancellationToken ct)
    {
        if (!SellerFirstMonthPayment.IsValidAuthority(authority)) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SellerFirstMonth.LockAsync(db, marketId, ct);
        var market = await LoadMarketAsync(marketId, userId, ct);
        if (market is null) return null;

        var quote = await Quotes(marketId, userId)
            .SingleOrDefaultAsync(item => item.WalletData.TrackingCode == authority, ct);
        if (quote is null || !string.Equals(quote.WalletData.TrackingCode, authority, StringComparison.Ordinal))
            return null;

        var receipt = await SettleAsync(market, quote, ct);
        if (receipt is null) return null;

        await tx.CommitAsync(ct);
        return receipt;
    }

    private async Task<string?> SettleAsync(Market market, Wallet quote, CancellationToken ct)
    {
        if (quote.IsFinally) return quote.WalletData.ReferenceCode;

        using var response = await gateway.PostAsJsonAsync(URLs.verifyUrl, new
        {
            merchant_id = FilePaths.merchant,
            amount = quote.Price,
            authority = quote.WalletData.TrackingCode
        }, ct);
        if (!response.IsSuccessStatusCode) return null;

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!SellerFirstMonthPayment.TryData(json.RootElement, out var data, out var code) || code is not (100 or 101)
            || !data.TryGetProperty("ref_id", out var reference) || reference.ValueKind != JsonValueKind.Number
            || !reference.TryGetInt64(out var refId) || refId <= 0)
            return null;

        if (!await SellerService.StageLegacyChargeAsync(db, market, quote.Price)) return null;

        var receipt = refId.ToString(CultureInfo.InvariantCulture);
        quote.IsFinally = true;
        quote.WalletData.ReferenceCode = receipt;
        db.Wallets.Add(new Wallet
        {
            UserId = market.UserId,
            Price = quote.Price,
            TransactionType = TransactionType.Withdraw,
            PaymentType = PaymentType.Buy,
            GatewayType = GatewayType.Zarinpal,
            Description = "خرید دوره شارژ فروشگاه",
            IsFinally = true
        });
        await db.SaveChangesAsync(ct);
        return receipt;
    }

    private IQueryable<Wallet> Quotes(ulong marketId, ulong userId)
    {
        var purpose = Purpose(marketId);
        return db.Wallets.Include(item => item.WalletData).Where(item => !item.IsDelete && item.UserId == userId
            && item.GatewayType == GatewayType.Zarinpal && item.TransactionType == TransactionType.Deposit
            && item.PaymentType == PaymentType.ChargeWallet && item.Price > 0
            && item.WalletData.Token == purpose && item.WalletData.TrackingCode != null);
    }

    private Task<Market?> LoadMarketAsync(ulong marketId, ulong userId, CancellationToken ct) =>
        db.Market.SingleOrDefaultAsync(item => item.Id == marketId && item.UserId == userId && !item.IsDelete, ct);

    private static string Purpose(ulong marketId) => $"SellerRenewal:{marketId.ToString(CultureInfo.InvariantCulture)}";

    private static string GatewayUrl(string authority) => URLs.gateWayUrl + Uri.EscapeDataString(authority);
}
