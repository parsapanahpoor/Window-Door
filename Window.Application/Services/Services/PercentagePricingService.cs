using System.Data;
using Microsoft.EntityFrameworkCore;
using Window.Data.Context;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.Pricing;
using Window.Domain.Entities.Product;

namespace Window.Application.Services.Services;

public sealed record PricingSettings(bool IsPercentage, decimal GlobalPercentage, DateTime? SelectedAtUtc, bool CanChangeMode);
public sealed record PricingRow(ulong ItemId, string Name, int? ReferencePrice, decimal? SpecialPercentage,
    bool UseManual, int? ManualPrice, EffectivePrice Effective, string Unit = "ریال");
public sealed record PricingPage(PricingSettings Settings, ulong? ProductId, IReadOnlyList<PricingRow> Rows);
public sealed record ReferenceRow(ulong ItemId, string Name, int? Price, string Unit = "ریال");
public sealed record ReferencePage(ulong? BrandId, IReadOnlyList<ReferenceRow> Rows, IReadOnlyList<ReferenceBrand> Brands, IReadOnlyList<ReferencePriceChange> History);
public sealed record ReferenceBrand(ulong Id, string Name);
public sealed record SellerSegmentRate(ulong UserId, ulong BrandId, SegmentPricing Rate);

public sealed class PercentagePricingService(WindowDbContext context)
{
    public Task<long> ReadRevision() => context.PricingRevisions.AsNoTracking().Where(r => r.Id == 1)
        .Select(r => r.Revision).SingleAsync();

    // Call before other pricing writes inside the same transaction. A rollback undoes the bump.
    public async Task IncrementRevision()
    {
        if (context.Database.CurrentTransaction == null) throw new InvalidOperationException("Pricing updates require a transaction.");
        if (await context.PricingRevisions.Where(r => r.Id == 1).ExecuteUpdateAsync(setters =>
            setters.SetProperty(r => r.Revision, r => r.Revision + 1)) != 1)
            throw new InvalidOperationException("Pricing revision row missing.");
    }

    private IQueryable<Market> Store(ulong actor) => context.MarketUser
        .Where(m => !m.IsDelete && m.UserId == actor && !m.Market.IsDelete)
        .OrderBy(m => m.Id).Select(m => m.Market);

    private static PricingSettings Settings(Market market, ulong actor) =>
        new(market.PricingMode == SellerPricingMode.Percentage, market.GlobalMarkupPercentage,
            market.PricingSelectedAtUtc, market.UserId == actor && market.MarketPersonalsInfoState == MarketPersonalsInfoState.ActiveMarketAccount);

    public async Task<PricingSettings?> GetSettings(ulong actor)
    {
        var market = await Store(actor).AsNoTracking().FirstOrDefaultAsync();
        return market == null ? null : Settings(market, actor);
    }

    public async Task<bool> SaveSettings(ulong actor, SellerPricingMode mode, decimal? percentage)
    {
        if (!Enum.IsDefined(mode) || (mode == SellerPricingMode.Percentage &&
            (!percentage.HasValue || !PricingRules.ValidPercentage(percentage.Value)))) return false;
        await using var tx = await context.Database.BeginTransactionAsync();
        await IncrementRevision();
        var market = await Store(actor).FirstOrDefaultAsync();
        if (market == null || market.UserId != actor || market.MarketPersonalsInfoState != MarketPersonalsInfoState.ActiveMarketAccount) return false;
        market.PricingMode = mode;
        if (mode == SellerPricingMode.Percentage) market.GlobalMarkupPercentage = percentage!.Value;
        market.PricingSelectedAtUtc ??= DateTime.UtcNow;
        market.PricingUpdatedAtUtc = DateTime.UtcNow;
        await context.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    public async Task<PricingPage?> GetPage(ulong actor, ulong? productId)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var revision = await ReadRevision();
            var page = await ReadPage(actor, productId);
            if (revision == await ReadRevision()) return page;
        }
        throw new InvalidOperationException("Pricing changed while loading; please retry.");
    }

    private async Task<PricingPage?> ReadPage(ulong actor, ulong? productId)
    {
        var market = await Store(actor).AsNoTracking().FirstOrDefaultAsync();
        if (market == null) return null;
        var settings = Settings(market, actor);
        var rows = new List<PricingRow>();
        if (productId.HasValue)
        {
            var product = await context.Products.AsNoTracking().Include(p => p.MainBrand).FirstOrDefaultAsync(p =>
                !p.IsDelete && p.Id == productId && p.UserId == market.UserId && !p.MainBrand.IsDelete);
            if (product == null) return null;
            var parts = await context.Segments.AsNoTracking().Where(p => !p.IsDelete &&
                ((product.MainBrand.UPVC && product.MainBrand.Alominum) || (product.MainBrand.UPVC && p.UPVC) || (product.MainBrand.Alominum && p.Aluminum)))
                .OrderBy(p => p.Priority).ThenBy(p => p.Id).ToListAsync();
            var refs = (await context.ReferenceSegmentRates.AsNoTracking().Where(r => r.MainBrandId == product.MainBrandId).ToListAsync()).ToDictionary(r => r.SegmentId);
            var overrides = (await context.SegmentPricingOverrides.AsNoTracking().Where(r => r.UserId == market.UserId && r.MainBrandId == product.MainBrandId).ToListAsync()).ToDictionary(r => r.SegmentId);
            var legacy = (await context.SegmentPricings.AsNoTracking().Where(r => !r.IsDelete && r.ProductId == product.Id).OrderByDescending(r => r.Id).ToListAsync()).ToLookup(r => r.SegmentId);
            foreach (var part in parts)
            {
                var rp = refs.GetValueOrDefault(part.Id)?.Price;
                var o = overrides.GetValueOrDefault(part.Id);
                rows.Add(new(part.Id, part.SegmentName, rp, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice,
                    PricingRules.Calculate(settings.IsPercentage, legacy[part.Id].FirstOrDefault()?.Price, rp,
                        settings.GlobalPercentage, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice), part.Yaragh ? "ریال / ست" : "ریال / متر"));
            }
        }
        else
        {
            var glasses = await context.Glasses.AsNoTracking().Where(g => !g.IsDelete).OrderBy(g => g.Id).ToListAsync();
            var refs = (await context.ReferenceGlassRates.AsNoTracking().ToListAsync()).ToDictionary(r => r.GlassId);
            var overrides = (await context.GlassPricingOverrides.AsNoTracking().Where(r => r.UserId == market.UserId).ToListAsync()).ToDictionary(r => r.GlassId);
            var legacy = (await context.GlassPricings.AsNoTracking().Where(r => !r.IsDelete && r.UserId == market.UserId).OrderByDescending(r => r.Id).ToListAsync()).ToLookup(r => r.GlassId);
            foreach (var glass in glasses)
            {
                var rp = refs.GetValueOrDefault(glass.Id)?.Price;
                var o = overrides.GetValueOrDefault(glass.Id);
                rows.Add(new(glass.Id, glass.GlassName, rp, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice,
                    PricingRules.Calculate(settings.IsPercentage, legacy[glass.Id].FirstOrDefault()?.Price, rp,
                        settings.GlobalPercentage, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice), "ریال / مترمربع"));
            }
        }
        return new(settings, productId, rows);
    }

    public async Task<bool> SaveOverride(ulong actor, ulong? productId, ulong itemId, string operation, decimal? special, int? manual)
    {
        if (operation is not ("special" or "clear" or "manual" or "percentage") ||
            (operation == "special" && (!special.HasValue || !PricingRules.ValidPercentage(special.Value))) ||
            (operation == "manual" && manual is not > 0)) return false;
        await using var tx = await context.Database.BeginTransactionAsync();
        await IncrementRevision();
        var market = await Store(actor).FirstOrDefaultAsync();
        if (market == null || market.PricingMode != SellerPricingMode.Percentage ||
            market.MarketPersonalsInfoState != MarketPersonalsInfoState.ActiveMarketAccount) return false;

        if (productId.HasValue)
        {
            var product = await context.Products.AsNoTracking().Include(p => p.MainBrand).FirstOrDefaultAsync(p =>
                !p.IsDelete && p.Id == productId && p.UserId == market.UserId && !p.MainBrand.IsDelete);
            if (product == null || !await context.Segments.AnyAsync(p => !p.IsDelete && p.Id == itemId &&
                ((product.MainBrand.UPVC && product.MainBrand.Alominum) || (product.MainBrand.UPVC && p.UPVC) || (product.MainBrand.Alominum && p.Aluminum)))) return false;
            var o = await context.SegmentPricingOverrides.FindAsync(market.UserId, product.MainBrandId, itemId);
            if (o == null) { o = new() { UserId = market.UserId, MainBrandId = product.MainBrandId, SegmentId = itemId }; context.SegmentPricingOverrides.Add(o); }
            (o.SpecialPercentage, o.ManualPrice, o.UseManual) = Transition(o.SpecialPercentage, o.ManualPrice, o.UseManual, operation, special, manual);
        }
        else
        {
            if (!await context.Glasses.AnyAsync(g => !g.IsDelete && g.Id == itemId)) return false;
            var o = await context.GlassPricingOverrides.FindAsync(market.UserId, itemId);
            if (o == null) { o = new() { UserId = market.UserId, GlassId = itemId }; context.GlassPricingOverrides.Add(o); }
            (o.SpecialPercentage, o.ManualPrice, o.UseManual) = Transition(o.SpecialPercentage, o.ManualPrice, o.UseManual, operation, special, manual);
        }
        await context.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    public static (decimal? Special, int? Manual, bool UseManual) Transition(decimal? special, int? manual, bool useManual,
        string operation, decimal? newSpecial, int? newManual) => operation switch
        {
            "special" => (newSpecial, manual, useManual),
            "clear" => (null, manual, useManual),
            "manual" => (special, newManual, true),
            "percentage" => (special, manual, false),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

    public async Task<ReferencePage> GetReferences(ulong? brandId)
    {
        var brands = await context.MainBrands.AsNoTracking().Where(b => !b.IsDelete && (b.UPVC || b.Alominum))
            .OrderBy(b => b.BrandName).Select(b => new ReferenceBrand(b.Id, b.BrandName)).ToListAsync();
        var rows = new List<ReferenceRow>();
        if (brandId.HasValue)
        {
            var brand = await context.MainBrands.AsNoTracking().FirstOrDefaultAsync(b => !b.IsDelete && b.Id == brandId && (b.UPVC || b.Alominum));
            if (brand == null) return new(brandId, rows, brands, Array.Empty<ReferencePriceChange>());
            var rates = (await context.ReferenceSegmentRates.AsNoTracking().Where(r => r.MainBrandId == brand.Id).ToListAsync()).ToDictionary(r => r.SegmentId);
            var items = await context.Segments.AsNoTracking().Where(p => !p.IsDelete &&
                ((brand.UPVC && brand.Alominum) || (brand.UPVC && p.UPVC) || (brand.Alominum && p.Aluminum))).OrderBy(p => p.Priority).ThenBy(p => p.Id).ToListAsync();
            rows.AddRange(items.Select(p => new ReferenceRow(p.Id, p.SegmentName, rates.GetValueOrDefault(p.Id)?.Price, p.Yaragh ? "ریال / ست" : "ریال / متر")));
        }
        else
        {
            var rates = (await context.ReferenceGlassRates.AsNoTracking().ToListAsync()).ToDictionary(r => r.GlassId);
            var items = await context.Glasses.AsNoTracking().Where(g => !g.IsDelete).OrderBy(g => g.Id).ToListAsync();
            rows.AddRange(items.Select(g => new ReferenceRow(g.Id, g.GlassName, rates.GetValueOrDefault(g.Id)?.Price, "ریال / مترمربع")));
        }
        var history = await context.ReferencePriceChanges.AsNoTracking().Where(r => r.MainBrandId == brandId)
            .OrderByDescending(r => r.Id).Take(20).ToListAsync();
        return new(brandId, rows, brands, history);
    }

    // Save an entire visible price list atomically. Blank prices are left untouched; no zero-valued reference is stored.
    public async Task<bool> SaveReferences(ulong? brandId, IReadOnlyDictionary<ulong, int?> prices, ulong? adminId = null, IReadOnlyDictionary<ulong, int?>? originals = null)
    {
        if (prices.Count == 0 || prices.Values.Any(p => p.HasValue && p.Value <= 0)) return false;
        await using var tx = await context.Database.BeginTransactionAsync();
        await IncrementRevision();
        var page = await GetReferences(brandId);
        var current = page.Rows.ToDictionary(r => r.ItemId, r => r.Price);
        if (prices.Keys.Any(id => !current.ContainsKey(id)) ||
            (originals != null && prices.Keys.Any(id => !originals.ContainsKey(id)))) return false;
        if (originals != null && prices.Any(pair => pair.Value.HasValue && originals[pair.Key] != pair.Value &&
            current[pair.Key] != originals[pair.Key])) return false;
        foreach (var (id, price) in prices)
        {
            if (!price.HasValue || (originals != null && originals[id] == price)) continue;
            if (current[id] == price) continue;
            var now = DateTime.UtcNow;
            context.ReferencePriceChanges.Add(new ReferencePriceChange
            {
                MainBrandId = brandId, ItemId = id, PreviousPrice = current[id],
                Price = price.Value, UpdatedByUserId = adminId, UpdatedAtUtc = now
            });
            if (brandId.HasValue)
            {
                var r = await context.ReferenceSegmentRates.FindAsync(brandId.Value, id);
                if (r == null) { r = new() { MainBrandId = brandId.Value, SegmentId = id }; context.ReferenceSegmentRates.Add(r); }
                r.Price = price.Value; r.UpdatedAtUtc = now;
            }
            else
            {
                var r = await context.ReferenceGlassRates.FindAsync(id);
                if (r == null) { r = new() { GlassId = id }; context.ReferenceGlassRates.Add(r); }
                r.Price = price.Value; r.UpdatedAtUtc = now;
            }
        }
        await context.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
    public async Task<(List<SellerSegmentRate> Segments, List<GlassPricing> Glass, HashSet<ulong> PercentageSellerIds)> ReadEffectiveRates(
        ulong[] sellerIds, ulong[] brandIds, ulong? glassId = null)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var revision = await ReadRevision();
            var rates = await ReadEffectiveRatesCore(sellerIds, brandIds, glassId);
            if (revision == await ReadRevision()) return rates;
        }
        // Never publish mixed or stale pricing if concurrent updates never settle.
        throw new InvalidOperationException("Pricing changed during inquiry; please retry.");
    }

    private async Task<(List<SellerSegmentRate> Segments, List<GlassPricing> Glass, HashSet<ulong> PercentageSellerIds)> ReadEffectiveRatesCore(
        ulong[] sellerIds, ulong[] brandIds, ulong? glassId)
    {
        var markets = (await context.Market.AsNoTracking().Where(m => !m.IsDelete && sellerIds.Contains(m.UserId))
            .OrderByDescending(m => m.Id).ToListAsync()).GroupBy(m => m.UserId).ToDictionary(g => g.Key, g => g.First());
        var percentage = markets.Values.Where(m => m.PricingMode == SellerPricingMode.Percentage).ToDictionary(m => m.UserId);
        var manualIds = sellerIds.Where(id => !percentage.ContainsKey(id)).ToArray();
        var segments = await context.SegmentPricings.AsNoTracking()
            .Where(r => !r.IsDelete && !r.Product.IsDelete && manualIds.Contains(r.Product.UserId) && brandIds.Contains(r.Product.MainBrandId))
            .Select(r => new SellerSegmentRate(r.Product.UserId, r.Product.MainBrandId, r)).ToListAsync();
        var glasses = await context.GlassPricings.AsNoTracking()
            .Where(r => !r.IsDelete && !r.Glass.IsDelete && manualIds.Contains(r.UserId) && (!glassId.HasValue || r.GlassId == glassId))
            .OrderByDescending(r => r.Id).ToListAsync();
        if (percentage.Count == 0) return (segments, glasses, percentage.Keys.ToHashSet());
        var automaticIds = percentage.Keys.ToArray();
        var products = await context.Products.AsNoTracking().Include(p => p.MainBrand).Where(p =>
            !p.IsDelete && !p.MainBrand.IsDelete && automaticIds.Contains(p.UserId) && brandIds.Contains(p.MainBrandId))
            .OrderByDescending(p => p.Id).ToListAsync();
        var partTypes = await context.Segments.AsNoTracking().Where(s => !s.IsDelete).ToListAsync();
        var referenceParts = (await context.ReferenceSegmentRates.AsNoTracking().Where(r => brandIds.Contains(r.MainBrandId)).ToListAsync())
            .ToDictionary(r => (r.MainBrandId, r.SegmentId));
        var partOverrides = (await context.SegmentPricingOverrides.AsNoTracking().Where(r => automaticIds.Contains(r.UserId) && brandIds.Contains(r.MainBrandId)).ToListAsync())
            .ToDictionary(r => (r.UserId, r.MainBrandId, r.SegmentId));
        foreach (var group in products.GroupBy(p => (p.UserId, p.MainBrandId)))
        {
            // Duplicate legacy product entries for the same brand share the same percentage-mode
            // override so both seller preview and inquiry agree. Only one brand offer is emitted.
            var product = group.First();
            var global = percentage[product.UserId].GlobalMarkupPercentage;
            foreach (var part in partTypes.Where(p => (product.MainBrand.UPVC && product.MainBrand.Alominum) ||
                (product.MainBrand.UPVC && p.UPVC) || (product.MainBrand.Alominum && p.Aluminum)))
            {
                var rp = referenceParts.GetValueOrDefault((product.MainBrandId, part.Id))?.Price;
                var o = partOverrides.GetValueOrDefault((product.UserId, product.MainBrandId, part.Id));
                var price = PricingRules.Calculate(true, null, rp, global, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice);
                if (price.Price.HasValue)
                    segments.Add(new(product.UserId, product.MainBrandId, new SegmentPricing
                    { Id = product.Id, ProductId = product.Id, Product = product, SegmentId = part.Id, Segment = part, Price = price.Price.Value }));
            }
        }
        var glassTypes = await context.Glasses.AsNoTracking().Where(g => !g.IsDelete && (!glassId.HasValue || g.Id == glassId)).ToListAsync();
        var glassRefs = (await context.ReferenceGlassRates.AsNoTracking().Where(r => !glassId.HasValue || r.GlassId == glassId).ToListAsync())
            .ToDictionary(r => r.GlassId);
        var glassOverrides = (await context.GlassPricingOverrides.AsNoTracking().Where(r => automaticIds.Contains(r.UserId)
            && (!glassId.HasValue || r.GlassId == glassId)).ToListAsync()).ToDictionary(r => (r.UserId, r.GlassId));
        foreach (var market in percentage.Values)
            foreach (var glass in glassTypes)
            {
                var rp = glassRefs.GetValueOrDefault(glass.Id)?.Price;
                var o = glassOverrides.GetValueOrDefault((market.UserId, glass.Id));
                var price = PricingRules.Calculate(true, null, rp, market.GlobalMarkupPercentage, o?.SpecialPercentage, o?.UseManual == true, o?.ManualPrice);
                if (price.Price.HasValue) glasses.Add(new GlassPricing { UserId = market.UserId, GlassId = glass.Id, Glass = glass, Price = price.Price.Value });
            }
        return (segments, glasses, percentage.Keys.ToHashSet());
    }

}
