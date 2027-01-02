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
        app.UseStaticFiles();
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
            async Task Go(string state)
            {
                Check((await page.GotoAsync(url + "/pricing-fixture/" + state))?.Ok == true, "fixture renders " + state);
                await page.AddStyleTagAsync(new() { Url = url + "/css/seller-shell.css" });
                await page.AddStyleTagAsync(new() { Url = url + "/css/percentage-pricing.css" });
                await page.EvaluateAsync("() => {document.body.classList.add('seller-shell');document.body.style.padding='12px';}");
                await page.AddScriptTagAsync(new() { Url = url + "/js/percentage-pricing.js" });
            }
            async Task Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("PERCENTAGE_UI_SCREENSHOTS") is { Length: > 0 } dir)
                {
                    Directory.CreateDirectory(dir);
                    await page.ScreenshotAsync(new() { Path = Path.Combine(dir, name + ".png"), FullPage = true });
                }
            }
            await Go("first");
            Check(await page.Locator("#pricingFirstChoice").EvaluateAsync<bool>("el => el.open"), "first visit opens real Razor modal");
            Check(await page.Locator("#pricingFirstMode option").CountAsync() == 3, "modal has explicit choice");
            await page.Locator("#pricingFirstChoice [data-pct-choice=Percentage]").ClickAsync();
            Check(await page.Locator("#pricingFirstMode").InputValueAsync() == "Percentage", "mode card selects percentage");
            await page.Locator("#pricingFirstPercent").FillAsync("۲۰٫۵");
            Check(await page.Locator("#pricingFirstPercent").InputValueAsync() == "20.5", "markup input accepts Persian decimals");
            Check((await page.Locator("#pricingFirstExample").InnerTextAsync()).Contains("۱۲۰"), "live markup preview");
            Check(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 2"), "first modal fits mobile viewport");
            await Capture("first-modal");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 2, "mode forms include anti-forgery tokens");
            await page.GetByRole(AriaRole.Button, new() { Name = "بعداً" }).ClickAsync();
            Check(!await page.Locator("#pricingFirstChoice").EvaluateAsync<bool>("el => el.open"), "cancel closes modal without a POST");
            await Go("selected");
            Check(await page.Locator("#pricingFirstChoice").CountAsync() == 0, "returning seller does not see modal");
            Check(await page.Locator("#pricingModeSelect").InputValueAsync() == "Percentage", "current pricing method stays visible");
            await Go("rates");
            Check(await page.Locator("button[value=percentage]").CountAsync() == 1, "manual override shows percentage restore action");
            Check(await page.Locator("button[value=clear]").CountAsync() == 1, "special markup shows clear action");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 5, "override and restore forms include anti-forgery tokens");
            Check(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 2"), "compact cards fit mobile viewport");
            await page.Locator("[data-pct-filter=missing]").ClickAsync();
            Check(await page.Locator("[data-pct-rate]:visible").CountAsync() == 1, "missing price filter");
            await page.Locator("[data-pct-filter=all]").ClickAsync();
            await page.Locator("#pctPartSearch").FillAsync("Y");
            Check(await page.Locator("[data-pct-rate]:visible").CountAsync() == 1, "part search filter");
            await page.Locator("#pctPartSearch").FillAsync("");
            await page.Locator("[data-pct-rate]").First.Locator("summary").ClickAsync();
            await page.Locator("#special-1").FillAsync("۳۵");
            Check(await page.Locator("#special-1").InputValueAsync() == "35" &&
                (await page.Locator("[data-pct-special-preview]").First.InnerTextAsync()).Contains("۱۳۵"), "special markup live preview with Persian input");
            await page.SetViewportSizeAsync(1366, 900);
            await Capture("seller-rates");
            await page.SetViewportSizeAsync(390, 844);
            Check(await page.Locator("body").InnerTextAsync() is var text && text.Contains("قیمت مؤثر") && text.Contains("قیمت نامشخص"), "effective and missing price states rendered");
            await Go("staff");
            Check(await page.Locator("#pricingModeSelect").CountAsync() == 0 && await page.Locator("#pricingFirstChoice").CountAsync() == 0,
                "staff cannot change store-wide method in the rendered controls");
            await Go("admin");
            Check(await page.Locator("input[name='prices[1]']").InputValueAsync() == "100000", "admin shows existing reference");
            Check(await page.Locator("input[name='prices[2]']").InputValueAsync() == "", "admin distinguishes missing references");
            Check(await page.Locator("input[name='originals[1]']").InputValueAsync() == "100000", "admin posts original value for stale-edit protection");
            Check(await page.Locator("input[name=__RequestVerificationToken]").CountAsync() == 1, "admin mutation has anti-forgery token");
            Check((await page.Locator("body").InnerTextAsync()).Contains("۲۰ تغییر آخر قیمت مرجع"), "admin price history is visible");
            await page.Locator("[data-pct-only-missing]").CheckAsync();
            Check(await page.Locator("[data-pct-reference-row]:visible").CountAsync() == 1, "admin missing-reference filter");
            await page.Locator("[data-pct-only-missing]").UncheckAsync();
            await page.Locator("input[name='prices[2]']").FillAsync("۱۲۳۴۵");
            Check(await page.Locator("input[name='prices[2]']").InputValueAsync() == "12345", "admin price normalizes Persian digits");
            Check(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 2"), "admin reference cards fit mobile viewport");
            await page.SetViewportSizeAsync(1366, 900);
            await Capture("admin-rates");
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
