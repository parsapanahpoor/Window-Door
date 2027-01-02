using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Playwright;
using Window.Application.Services.Services;
using Window.Domain.Entities.Pricing;

internal static class PricingViewChecks
{
    internal static async Task Run(string executable)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Window.Web.Areas.Seller.Controllers.ProductController).Assembly.GetName().Name,
            ContentRootPath = Path.GetFullPath("../../../../../Window.Web", AppContext.BaseDirectory)
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
        builder.Services.AddControllersWithViews().AddViewLocalization().AddApplicationPart(typeof(PricingFixtureController).Assembly);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        await using var app = builder.Build();
        app.MapControllers();
        app.MapControllerRoute("areas", "{area:exists}/{controller=Home}/{action=Index}/{id?}");
        await app.StartAsync();
        try
        {
            var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new()
            {
                ExecutablePath = executable == "playwright" ? null : executable,
                Headless = true,
                Args = new[] { "--no-sandbox" }
            });
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
            static void Check(bool ok, string description)
            {
                if (!ok) throw new InvalidOperationException(description);
                Console.WriteLine("PASS browser " + description);
            }
            page.SetDefaultTimeout(10000);
            Check((await page.GotoAsync(url + "/pricing-fixture/first"))?.Ok == true, "fixture renders first pricing page");
            Check(await page.Locator("#pricingFirstChoice").EvaluateAsync<bool>("el => el.open"), "first visit opens real Razor modal");
            Check(await page.Locator("#pricingFirstMode option").CountAsync() == 3, "modal has explicit choice");
            await page.Locator("#pricingFirstMode").SelectOptionAsync("Percentage");
            await page.Locator("#pricingFirstPercent").FillAsync("20.5");
            Check(await page.Locator("#pricingFirstPercent").InputValueAsync() == "20.5", "markup input accepts decimals");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 2, "mode forms include anti-forgery tokens");
            await page.GetByRole(AriaRole.Button, new() { Name = "بعداً" }).ClickAsync();
            Check(!await page.Locator("#pricingFirstChoice").EvaluateAsync<bool>("el => el.open"), "cancel closes modal without a POST");
            await page.GotoAsync(url + "/pricing-fixture/selected");
            Check(await page.Locator("#pricingFirstChoice").CountAsync() == 0, "returning seller does not see modal");
            Check(await page.Locator("#pricingModeSelect").InputValueAsync() == "Percentage", "current pricing method stays visible");
            await page.GotoAsync(url + "/pricing-fixture/rates");
            Check(await page.Locator("button[value=percentage]").CountAsync() == 1, "manual override shows percentage restore action");
            Check(await page.Locator("button[value=clear]").CountAsync() == 1, "special markup shows clear action");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 4, "override forms include anti-forgery tokens");
            Check(await page.Locator("body").InnerTextAsync() is var text && text.Contains("قیمت مؤثر") && text.Contains("قیمت نامشخص"), "effective and missing price states rendered");
            await page.GotoAsync(url + "/pricing-fixture/staff");
            Check(await page.Locator("#pricingModeSelect").CountAsync() == 0 && await page.Locator("#pricingFirstChoice").CountAsync() == 0,
                "staff cannot change store-wide method in the rendered controls");
            await page.GotoAsync(url + "/pricing-fixture/admin");
            Check(await page.Locator("input[name='prices[1]']").InputValueAsync() == "100000", "admin shows existing reference");
            Check(await page.Locator("input[name='prices[2]']").InputValueAsync() == "", "admin distinguishes missing references");
            Check(await page.Locator("input[name='originals[1]']").InputValueAsync() == "100000", "admin posts original value for stale-edit protection");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 1, "admin mutation has anti-forgery token");
            Check((await page.Locator("body").InnerTextAsync()).Contains("۲۰ تغییر آخر قیمت مرجع"), "admin price history is visible");
        }
        finally { await app.StopAsync(); }
    }
}

public sealed class PricingFixtureController : Controller
{
    [HttpGet("/pricing-fixture/{state}")]
    public IActionResult Get(string state)
    {
        var selected = state != "first";
        var settings = new PricingSettings(selected, 20, selected ? DateTime.UtcNow : null, state != "staff");
        ViewData["PricingProductId"] = 42UL;
        if (state == "admin")
        {
            var history = new[] { new ReferencePriceChange { ItemId = 1, MainBrandId = 42, PreviousPrice = 90000, Price = 100000, UpdatedAtUtc = DateTime.UtcNow } };
            return PartialView("/Areas/Admin/Views/Segment/ReferencePrices.cshtml", new ReferencePage(42,
                new[] { new ReferenceRow(1, "قطعه X", 100000), new ReferenceRow(2, "قطعه Y", null) },
                new[] { new ReferenceBrand(42, "برند آزمایشی") }, history));
        }
        if (state == "rates")
        {
            var rows = new[]
            {
                new PricingRow(1, "قطعه X", 100000, 30, true, 145000, new(145000, EffectivePriceSource.ManualOverride)),
                new PricingRow(2, "قطعه Y", null, null, false, null, new(null, EffectivePriceSource.Missing))
            };
            return PartialView("/Areas/Seller/Views/Product/_PercentageRates.cshtml", new PricingPage(settings, 42, rows));
        }
        return PartialView("/Areas/Seller/Views/Product/_PricingMode.cshtml", settings);
    }
}
