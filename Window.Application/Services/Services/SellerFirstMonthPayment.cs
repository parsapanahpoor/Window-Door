using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Window.Application.StticTools;
using Window.Data.Context;
using Window.Domain.DTOs.ZarinPal;
using Window.Domain.Entities.Market;

namespace Window.Application.Services.Services;

public sealed class SellerFirstMonthPayment(WindowDbContext db, HttpClient gateway)
{
    public async Task<string?> BeginAsync(ulong userId, CancellationToken ct)
    {
        var id = await FindOwnedMarketAsync(userId, ct);
        if (!id.HasValue) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SellerFirstMonth.LockAsync(db, id.Value, ct);
        var market = await LoadOwnedMarketAsync(id.Value, userId, ct);
        if (market is null || !SellerFirstMonth.CanPay(market)) return null;

        if (market.FirstMonthAuthority is null)
        {
            using var response = await gateway.PostAsJsonAsync(URLs.requestUrl, new
            {
                merchant_id = FilePaths.merchant,
                amount = market.FirstMonthTariff!.Value,
                description = "شارژ ماه اول فروشگاه",
                callback_url = $"{FilePaths.SiteAddress}/Seller/SellerPersonalInfo/FirstMonthReturn/{market.Id}"
            }, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!TryData(json.RootElement, out var data, out var code) || code != 100
                || !data.TryGetProperty("authority", out var value) || value.ValueKind != JsonValueKind.String)
                return null;

            var authority = value.GetString();
            if (!IsValidAuthority(authority)) return null;
            market.FirstMonthAuthority = authority;
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return URLs.gateWayUrl + Uri.EscapeDataString(market.FirstMonthAuthority!);
    }

    public async Task<bool> VerifyAsync(ulong marketId, ulong userId, string? authority, CancellationToken ct)
    {
        if (!IsValidAuthority(authority)) return false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SellerFirstMonth.LockAsync(db, marketId, ct);
        var market = await LoadOwnedMarketAsync(marketId, userId, ct);

        if (market is null || market.FirstMonthAuthority != authority || market.FirstMonthTariff is not > 0)
            return false;
        if (market.FirstMonthPaymentReference is not null) return true;
        if (!SellerFirstMonth.CanPay(market)) return false;

        var profile = await db.MarketPersonalInfo.SingleOrDefaultAsync(
            item => !item.IsDelete && item.UserId == userId && item.MarketId == market.Id, ct);
        if (profile is null) return false;

        using var response = await gateway.PostAsJsonAsync(URLs.verifyUrl, new
        {
            merchant_id = FilePaths.merchant,
            amount = market.FirstMonthTariff.Value,
            authority
        }, ct);
        if (!response.IsSuccessStatusCode) return false;
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!TryData(json.RootElement, out var data, out var code) || code is not (100 or 101)
            || !data.TryGetProperty("ref_id", out var reference) || reference.ValueKind != JsonValueKind.Number || !reference.TryGetInt64(out var refId) || refId <= 0)
            return false;

        market.FirstMonthPaymentReference = refId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (SellerFirstMonth.IsApproved(market))
        {
            SellerFirstMonth.Activate(db, market, profile, market.FirstMonthTariff.Value);
            market.ActivationTariff = 0;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private Task<ulong?> FindOwnedMarketAsync(ulong userId, CancellationToken ct) =>
        db.Market.Where(item => !item.IsDelete && item.UserId == userId)
            .Select(item => (ulong?)item.Id).SingleOrDefaultAsync(ct);

    private Task<Market?> LoadOwnedMarketAsync(ulong marketId, ulong userId, CancellationToken ct) =>
        db.Market.SingleOrDefaultAsync(item => !item.IsDelete && item.Id == marketId && item.UserId == userId, ct);

    internal static bool IsValidAuthority(string? authority) =>
        authority is { Length: > 0 and <= 64 } && authority.All(char.IsAsciiLetterOrDigit);

    internal static bool TryData(JsonElement root, out JsonElement data, out int code)
    {
        code = 0;
        data = default;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out data)
            && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("code", out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out code);
    }
}
