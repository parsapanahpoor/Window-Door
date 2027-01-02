using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Window.Application.Services.Services;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Brand;
using Window.Domain.Entities.Glass;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.Pricing;
using Window.Domain.Entities.Product;
using Window.Domain.Entities.Segment;
using Window.Domain.Entities.Location;
using Window.Domain.Enums.SellerType;

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

static void Price(int? expected, EffectivePriceSource source, bool automatic, int? legacy, int? reference,
    decimal global, decimal? special = null, bool manualEnabled = false, int? manual = null)
{
    var actual = PricingRules.Calculate(automatic, legacy, reference, global, special, manualEnabled, manual);
    Check(actual == new EffectivePrice(expected, source),
        $"Price={expected}; source={source}; auto={automatic}; base={reference}; global={global}; special={special}; manual={manualEnabled}");
}

Price(99, EffectivePriceSource.LegacyManual, false, 99, 100000, 20, 30, true, 145000);
Price(null, EffectivePriceSource.Missing, false, null, 100000, 20);
Price(120000, EffectivePriceSource.GlobalPercentage, true, 99, 100000, 20);
Price(180000, EffectivePriceSource.GlobalPercentage, true, 99, 150000, 20);
Price(130000, EffectivePriceSource.SpecialPercentage, true, 99, 100000, 20, 30);
Price(195000, EffectivePriceSource.SpecialPercentage, true, 99, 150000, 20, 30);
Price(145000, EffectivePriceSource.ManualOverride, true, 99, 150000, 20, 30, true, 145000);
Price(145000, EffectivePriceSource.ManualOverride, true, 99, null, 20, 30, true, 145000);
Price(null, EffectivePriceSource.Missing, true, 99, null, 20);
Price(null, EffectivePriceSource.Missing, true, 99, 0, 20);
Price(null, EffectivePriceSource.Missing, true, 99, 100000, 20, 30, true, 0);
Price(100000, EffectivePriceSource.GlobalPercentage, true, null, 100000, 0);
Price(100000, EffectivePriceSource.SpecialPercentage, true, null, 100000, 20, 0);
Price(2, EffectivePriceSource.GlobalPercentage, true, null, 1, 50);
Price(null, EffectivePriceSource.Missing, true, null, int.MaxValue, 1);
Price(int.MaxValue, EffectivePriceSource.GlobalPercentage, true, null, int.MaxValue, 0);
Check(!PricingRules.ValidPercentage(-1) && !PricingRules.ValidPercentage(1000.01m) && !PricingRules.ValidPercentage(1.001m), "Reject negative, excessive and sub-cent markup");
Check(PricingRules.ValidPercentage(0) && PricingRules.ValidPercentage(2.75m) && PricingRules.ValidPercentage(1000), "Allow zero and two-decimal markup");

Check(PricingRules.TryParsePercentage("۱۲٫۵", out var persian) && persian == 12.5m, "Accept Persian digits and decimal separator");
Check(!PricingRules.TryParsePercentage("1,000", out _), "Reject ambiguous separators");
var state = PercentagePricingService.Transition(null, null, false, "special", 30, null);
Check(state == (30m, null, false), "Set special markup");
state = PercentagePricingService.Transition(state.Special, state.Manual, state.UseManual, "manual", null, 145000);
Check(state == (30m, 145000, true), "Manual wins and saved special remains");
state = PercentagePricingService.Transition(state.Special, state.Manual, state.UseManual, "percentage", null, null);
Check(state == (30m, 145000, false), "Return to saved special");
state = PercentagePricingService.Transition(state.Special, state.Manual, state.UseManual, "clear", null, null);
Check(state == (null, 145000, false), "Clear special and fall back to global");
state = PercentagePricingService.Transition(30m, 145000, true, "clear", null, null);
Check(state == (null, 145000, true), "Clearing special while manual retains manual");
state = PercentagePricingService.Transition(null, 145000, true, "special", 15m, null);
Check(state == (15m, 145000, true), "Editing special while manual retains manual");

var designOptions = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(
    "Server=127.0.0.1;Database=PricingDesignOnly;Integrated Security=true;TrustServerCertificate=true").Options;
await using (var ctx = new WindowDbContext(designOptions))
{
    var migrations = ctx.Database.GetMigrations().ToArray();
    var migration = migrations.Single(x => x.EndsWith("_AddSellerPercentagePricing"));
    var previous = migrations[Array.IndexOf(migrations, migration) - 1];
    var sql = ctx.GetService<IMigrator>().GenerateScript(previous, migration);
    Check(sql.Contains("PricingRevisions") && sql.Contains("ReferenceSegmentRates") &&
        sql.Contains("GlassPricingOverrides") && sql.Contains("PricingSelectedAtUtc"), "Generate additive SQL migration offline");
    Check(!sql.Contains("DROP TABLE [SegmentPricings]") && !sql.Contains("DROP TABLE [GlassPricings]") &&
        sql.Contains("DEFAULT 0"), "Legacy manual data kept with default manual mode");
    var rollback = ctx.GetService<IMigrator>().GenerateScript(migration, previous);
    Check(!rollback.Contains("DROP TABLE [SegmentPricings]") && !rollback.Contains("DROP TABLE [GlassPricings]"), "Rollback keeps legacy manual tables");
}

if (Environment.GetEnvironmentVariable("PERCENTAGE_CHECK_BROWSER") is { Length: > 0 } browser)
    await PricingViewChecks.Run(browser);

if (args.Length == 0)
{
    Console.WriteLine("PASS offline rules, transitions and migration SQL. SQL Server integration NOT RUN (supply a local instance).");
    return;
}

var instance = args.Single();
if (!(instance.StartsWith("(localdb)\\", StringComparison.OrdinalIgnoreCase) ||
      instance == "localhost" || instance.StartsWith("localhost\\", StringComparison.OrdinalIgnoreCase) ||
      instance == "." || instance.StartsWith(".\\", StringComparison.OrdinalIgnoreCase)))
    throw new ArgumentException("Only a local SQL Server instance is permitted.");
var connection = new SqlConnectionStringBuilder
{
    DataSource = instance, InitialCatalog = "PricingChecks_" + Guid.NewGuid().ToString("N"),
    IntegratedSecurity = true, TrustServerCertificate = true
}.ConnectionString;
var options = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(connection).Options;
await using var db = new WindowDbContext(options);
try
{
    await db.Database.EnsureCreatedAsync();
    User Seller(string n, string mobile) => new()
    {
        Username = n, Mobile = mobile, Password = "fixture", EmailActivationCode = "fixture", MobileActivationCode = "fixture", IsMobileConfirm = true
    };
    var owner = Seller("Owner", "09100000091");
    var foreign = Seller("Foreign", "09100000092");
    var market = new Market { User = owner, MarketName = "Test market", MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount };
    var foreignMarket = new Market { User = foreign, MarketName = "Foreign market", MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount };
    var brand = new MainBrand { BrandName = "Brand", UPVC = true };
    var part = new Segment { SegmentName = "Part X", UPVC = true };
    var part2 = new Segment { SegmentName = "Part Y", UPVC = true };
    var glass = new Glass { GlassName = "Glass" };
    var stateRow = new State { Title = "Fixture", UniqueName = "fixture" };
    db.AddRange(owner, foreign, market, foreignMarket, brand, part, part2, glass, stateRow);
    await db.SaveChangesAsync();
    var product = new Product { UserId = owner.Id, MainBrandId = brand.Id, CountryId = stateRow.Id, StateId = stateRow.Id, CityId = stateRow.Id, SellerType = SellerType.UPC };
    var duplicate = new Product { UserId = owner.Id, MainBrandId = brand.Id, CountryId = stateRow.Id, StateId = stateRow.Id, CityId = stateRow.Id, SellerType = SellerType.UPC };
    db.AddRange(product, duplicate, new MarketUsers { UserId = owner.Id, MarketId = market.Id, RoleId = 3 },
        new MarketUsers { UserId = foreign.Id, MarketId = foreignMarket.Id, RoleId = 3 });
    await db.SaveChangesAsync();
    db.SegmentPricings.Add(new SegmentPricing { ProductId = product.Id, SegmentId = part.Id, Price = 99000 });
    db.GlassPricings.Add(new GlassPricing { UserId = owner.Id, GlassId = glass.Id, Price = 20000 });
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
    var service = new PercentagePricingService(db);
    var initial = await service.GetSettings(owner.Id);
    Check(initial is { IsPercentage: false, SelectedAtUtc: null }, "Existing store manual until explicit selection");
    Check(await service.SaveReferences(brand.Id, new Dictionary<ulong, int?> { [part.Id] = 100000, [part2.Id] = 50000 }), "Save brand reference rates");
    Check(await service.SaveReferences(null, new Dictionary<ulong, int?> { [glass.Id] = 25000 }), "Save glass reference");
    Check(await service.SaveSettings(owner.Id, SellerPricingMode.Percentage, 20), "Select percentage");
    var selected = await service.GetSettings(owner.Id);
    Check(selected is { IsPercentage: true, SelectedAtUtc: not null, GlobalPercentage: 20 }, "Persist first selection");
    Check(await service.SaveSettings(foreign.Id, SellerPricingMode.Percentage, 20), "Enable percentage in second store");
    Check(!await service.SaveOverride(foreign.Id, product.Id, part.Id, "manual", null, 1), "Reject foreign product");
    var view = await service.GetPage(owner.Id, product.Id);
    Check(view!.Rows.Single(r => r.ItemId == part.Id).Effective.Price == 120000, "Global price shown in UI model");
    Check(await service.SaveOverride(owner.Id, product.Id, part.Id, "special", 30, null), "Set special");
    Check((await service.GetPage(owner.Id, duplicate.Id))!.Rows.Single(r => r.ItemId == part.Id).Effective.Price == 130000,
        "Duplicate brand product shares exact effective rate");
    Check(await service.SaveOverride(owner.Id, product.Id, part.Id, "manual", null, 145000), "Manual wins");
    Check(await service.SaveReferences(brand.Id, new Dictionary<ulong, int?> { [part.Id] = 150000 }), "Admin updates base");
    Check(!await service.SaveReferences(brand.Id, new Dictionary<ulong, int?> { [part.Id] = 200000 }, owner.Id,
        new Dictionary<ulong, int?> { [part.Id] = 100000 }), "Reject stale admin edit");
    Check((await service.GetReferences(brand.Id)).History.Any(c => c.PreviousPrice == 100000 && c.Price == 150000), "Audit reference change");
    var rates = await service.ReadEffectiveRates(new[] { owner.Id }, new[] { brand.Id }, glass.Id);
    Check(rates.Segments.Single(r => r.Rate.SegmentId == part.Id).Rate.Price == 145000 &&
          rates.Glass.Single().Price == 30000, "Inquiry reads current effective segment and glass");
    Check(await service.SaveOverride(owner.Id, product.Id, part.Id, "percentage", null, null), "Resume special");
    rates = await service.ReadEffectiveRates(new[] { owner.Id }, new[] { brand.Id }, glass.Id);
    Check(rates.Segments.Single(r => r.Rate.SegmentId == part.Id).Rate.Price == 195000, "New reference applied to special");
    Check(await service.SaveOverride(owner.Id, product.Id, part.Id, "clear", null, null), "Clear special");
    Check((await service.GetPage(owner.Id, product.Id))!.Rows.Single(r => r.ItemId == part.Id).Effective.Price == 180000, "Return to global");
    await Task.WhenAll(UpdateRates(), ReadDuringUpdate());
    async Task UpdateRates()
    {
        await using var writer = new WindowDbContext(options);
        Check(await new PercentagePricingService(writer).SaveReferences(brand.Id,
            new Dictionary<ulong, int?> { [part.Id] = 200000, [part2.Id] = 80000 }), "Atomic admin batch");
    }
    async Task ReadDuringUpdate()
    {
        for (var i = 0; i < 10; i++)
        {
            await using var reader = new WindowDbContext(options);
            var batch = await new PercentagePricingService(reader).ReadEffectiveRates(new[] { owner.Id }, new[] { brand.Id }, glass.Id);
            var x = batch.Segments.Single(r => r.Rate.SegmentId == part.Id).Rate.Price;
            var y = batch.Segments.Single(r => r.Rate.SegmentId == part2.Id).Rate.Price;
            Check((x == 180000 && y == 60000) || (x == 240000 && y == 96000), "No mixed old/new price batch");
        }
    }
    Check(await service.SaveSettings(owner.Id, SellerPricingMode.Manual, null), "Switch back to manual");
    Check((await service.GetPage(owner.Id, product.Id))!.Rows.Single(r => r.ItemId == part.Id).Effective.Price == 99000, "Original manual price untouched");
    Check((await service.GetSettings(owner.Id))!.SelectedAtUtc == selected!.SelectedAtUtc, "First choice timestamp retained");
    Console.WriteLine("PASS SQL integration.");
}
finally { await db.Database.EnsureDeletedAsync(); }
