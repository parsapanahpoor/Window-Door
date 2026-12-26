using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using Window.Application.Interfaces;
using Window.Application.CQRS.SellerPanel.SellerChequeInfo.Query.AddOrEditSellerChequeInfo;
using Window.Application.Services;
using Window.Application.Services.Interfaces;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Market;
using Window.Domain.ViewModels.User;
using Window.Domain.ViewModels.User.Ticket;
using Window.Domain.ViewModels.Seller.PersonalInfo;
using Window.Domain.ViewModels.Seller.Contract;
using Window.Domain.ViewModels.Seller.SellerChequeInfo;
using Window.Web.Culture;
using SellerHome = Window.Web.Areas.Seller.Controllers.HomeController;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ApplicationName = typeof(SellerHome).Assembly.GetName().Name,
    ContentRootPath = Path.GetFullPath("../../../../../Window.Web", AppContext.BaseDirectory)
});
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.Configure<RequestLocalizationOptions>(ApplicationRequestLocalization.Configure);
builder.Services.AddControllersWithViews().AddViewLocalization();
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("Fixture", _ => { });
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(provider =>
{
    var fixture = provider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request.Headers["X-Seller-Fixture"].ToString();
    return FixtureService.Create<ISellerService>(name => name switch
    {
        nameof(ISellerService.GetMarketByUserId) => Task.FromResult<Market?>(new Market
        {
            Id = 1,
            UserId = fixture is "employee" or "employee-rejected" ? 2UL : 1UL,
            MarketName = fixture is "clear" ? "فروشگاه آزمایشی" : ""
        }),
        nameof(ISellerService.IsExistSellerPersonalInformations) => Task.FromResult(fixture != "pending"),
        nameof(ISellerService.IsExistAnySellerInfo) => Task.FromResult(fixture != "pending"),
        nameof(ISellerService.GetStoreProfileProgressAsync) => Task.FromResult<StoreProfileProgress?>(fixture switch
        {
            "pending" => new(false, false, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller),
            "setup-links" => new(true, false, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller),
            "setup-sample" => new(true, true, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller),
            "review" => new(true, true, true, MarketPersonalsInfoState.WaitingForConfirmPersonalInformations),
            "rejected" => new(true, true, true, MarketPersonalsInfoState.Rejected),
            "inactive" or "inactive-no-renewal" => new(true, true, true, MarketPersonalsInfoState.DisAcctiveMarketAccount),
            "needs-completion" => new(true, true, true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller),
            "accepted" or "accepted-not-eligible" => new(true, true, true, MarketPersonalsInfoState.AcceptedPersonalInformation),
            "employee" or "employee-rejected" => throw new InvalidOperationException("Employee dashboard queried owner-only progress"),
            "unknown" => null,
            _ => new(true, true, true, MarketPersonalsInfoState.ActiveMarketAccount)
        }),
        nameof(ISellerService.FillListOfPersonalInfoViewModel) or nameof(ISellerService.FillOwnerPersonalInfoViewModel) =>
            Task.FromResult<ListOfPersonalInfoViewModel?>(fixture == "pending" ? null : new ListOfPersonalInfoViewModel
        {
            CompanyName = "فروشگاه نمونه", NationalCode = "0123456789", PeriodTimesOfWork = "۸ تا ۱۶",
            CountryId = 1, StateId = 2, CityId = 3, Resume = "رزومهٔ نمونه", WorkAddress = "آدرس نمونه",
            PhotoOfBusinessLicense = "license.jpg", PhotoOfNationalCode = fixture == "private-docs" ? "private-00000000000000000000000000000001.jpg" : "national.jpg", CompanyLogo = "logo.jpg",
            MarketPersonalsInfoState = fixture switch
            {
                "review" => MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                "rejected" => MarketPersonalsInfoState.Rejected,
                "accepted" or "accepted-not-eligible" => MarketPersonalsInfoState.AcceptedPersonalInformation,
                "setup-links" or "setup-sample" or "needs-completion" or "pending" => MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                _ => MarketPersonalsInfoState.ActiveMarketAccount
            },
            RejectedNote = fixture == "rejected" ? "اصلاح کنید" : null,
            MarketLinks = fixture == "rejected"
                ? [new AddSellerLinksViewModel { Id = 7, LinkTitle = "وب‌سایت فروشگاه", LinkValue = "https://example.test" }]
                : [],
            MarketWorkSamples = fixture == "rejected"
                ? [new AddSellerWorkSampleViewModel { Id = 9, WorkSampleTitle = "پنجرهٔ دوجدارهٔ نمونه", WorkSampleImage = null }]
                : []
        }),
        nameof(ISellerService.UpdateSellerStateAfterEditPersonalInfo) => TestCounters.RecordReviewTransition(),
        nameof(ISellerService.CheckUserCharge) => TestCounters.RecordChargeCheck(),
        nameof(ISellerService.GetSellerStatusSummaryAsync) => Task.FromResult<SellerStatusSummary?>(
            fixture is "employee" or "employee-rejected" ? null : FixtureSummary(fixture)),
        nameof(ISellerService.FillInformationOfSellerStateViewModel) => Task.FromResult(new Window.Domain.ViewModels.Seller.PersonalInfo.InformationOfSellerStateViewModel
        {
            MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount
        }),
        nameof(ISellerService.HasMarketStateForPayAccountCharge) => Task.FromResult(fixture is "accepted" or "accepted-free"),
        nameof(ISellerService.FillMarketChargeInfoViewModel) => Task.FromResult<MarketChargeInfoViewModel?>(new MarketChargeInfoViewModel
        {
            marketId = 1,
            MarketName = "فروشگاه نمونه",
            ChargePrice = fixture == "accepted-free" ? 0 : 120000,
            MarketPersonalsInfoState = MarketPersonalsInfoState.AcceptedPersonalInformation
        }),
        nameof(ISellerService.AddSellerPersonalInfo) => Task.FromResult(AddSellerPersonalInfoResul.Success),
        nameof(ISellerService.UpdateSellerPersonalInfoFromSellerPanel) => Task.FromResult(fixture == "invalid-profile-image" ? UpdateSellerPersonalInfoResul.ImagesNotFound : UpdateSellerPersonalInfoResul.Success),

        nameof(ISellerService.GetSellersInfosState) => Task.FromResult(fixture switch
        {
            "pending" or "setup-links" or "setup-sample" => "WaitingForCompleteInfoFromSeller",
            "review" => "WatingForConfirmInformations",
            "rejected" => "Rejected",
            "inactive" or "inactive-no-renewal" => "DisAcctiveSellerAccount",
            "needs-completion" => "WaitingForCompleteInfoFromSeller",
            "accepted" or "accepted-not-eligible" => "AcceptedPersonalInformation",
            "unknown" => "NewUser",
            "employee-rejected" => "Rejected",
            _ => "ActiveSellerAccount"
        }),
        nameof(ISellerService.IsSellerMaster) => Task.FromResult(fixture is not ("employee" or "employee-rejected")),
        nameof(ISellerService.CountInquiryAppearances) => Task.FromResult(2),
        nameof(ISellerService.CountOfTodayUserInInquiry) => Task.FromResult(12),
        nameof(ISellerService.CountOfMonthUserInInquiry) => Task.FromResult(34),
        nameof(ISellerService.CountOfYearUserInInquiry) => Task.FromResult(56),
        _ => throw new NotSupportedException(name)
    });
});
builder.Services.AddScoped(provider =>
{
    var fixture = provider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request.Headers["X-Seller-Fixture"].ToString();
    return FixtureService.Create<IUserService>(name => name switch
    {
        nameof(IUserService.GetUserById) => Task.FromResult(new User { Id = 1, Mobile = "09120000000", ShopName = "" }),
        nameof(IUserService.FilterUsersForSellerPanel) => Task.FromResult(new FilterUserViewModel
        {
            AllEntitiesCount = 2,
            PageCount = 1,
            StartPage = 1,
            EndPage = 1,
            Entities =
            [
                new User { Id = 10, Username = "کارمند نمونه", Mobile = "09120000001" },
                new User { Id = 11, Username = "کارمند دوم", Mobile = "" }
            ]
        }),
        _ => throw new NotSupportedException(name)
    });
});
builder.Services.AddSingleton(FixtureService.Create<IPermissionService>(name => name == nameof(IPermissionService.IsUserSeller)
    ? Task.FromResult(true)
    : throw new NotSupportedException(name)));
builder.Services.AddScoped(provider =>
{
    var fixture = provider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request.Headers["X-Seller-Fixture"].ToString();
    return FixtureService.Create<IContractService>(name => name switch
{
    nameof(IContractService.AcceptRequestFromSeller) => Task.FromResult(fixture == "inactive" ? ContractAcceptanceResult.SubscriptionRequired : ContractAcceptanceResult.Accepted),
    nameof(IContractService.GetRequestByRequestId) => Task.FromResult<Window.Domain.Entities.Contract.RequestForContract?>(null),
    nameof(IContractService.CountOfUserWaitingContractRequest) => Task.FromResult(78),
    nameof(IContractService.FilterContractRequestSellerSide) => Task.FromResult(new FilterContractRequestSellerSideViewModel
    {
        AllEntitiesCount = 2,
        PageCount = 1,
        StartPage = 1,
        EndPage = 1,
        Entities =
        [
            new Window.Domain.Entities.Contract.RequestForContract
            {
                Id = 21,
                RequestForContractType = Window.Domain.Enums.RequestForContract.RequestForContractType.Waiting,
                CreateDate = new DateTime(2026, 1, 2, 8, 0, 0, DateTimeKind.Utc),
                User = new User { Id = 30, Username = "خریدار نمونه", Mobile = "09120000002" }
            },
            new Window.Domain.Entities.Contract.RequestForContract
            {
                Id = 22,
                RequestForContractType = Window.Domain.Enums.RequestForContract.RequestForContractType.Accepted,
                CreateDate = new DateTime(2026, 1, 3, 8, 0, 0, DateTimeKind.Utc),
                User = new User { Id = 31, Username = "خریدار دوم", Mobile = "09120000003" }
            }
        ]
    }),
    _ => throw new NotSupportedException(name)
});
});
builder.Services.AddSingleton(FixtureService.Create<IProductService>(name => throw new NotSupportedException(name)));
builder.Services.AddScoped(provider =>
{
    var fixture = provider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request.Headers["X-Seller-Fixture"].ToString();
    return FixtureService.Create<ITicketService>((name, _) => name == nameof(ITicketService.FilterSiteTicket)
        ? Task.FromResult(new FilterSiteTicketViewModel
        {
            AllEntitiesCount = fixture == "empty" ? 0 : 1,
            PageCount = 1,
            StartPage = 1,
            EndPage = 1,
            Entities = fixture == "empty"
                ? []
                : [new Window.Domain.Entities.Contact.Ticket
                {
                    Id = 41,
                    Title = "تیکت نمونهٔ پشتیبانی",
                    OnWorking = true,
                    CreateDate = new DateTime(2026, 1, 4, 9, 30, 0, DateTimeKind.Utc)
                }]
        })
        : throw new NotSupportedException(name));
});

builder.Services.AddSingleton(FixtureService.Create<ISender>((name, args) =>
{
    if (name != nameof(ISender.Send)) throw new NotSupportedException(name);
    return args![0] is AddOrEditSellerChequeInfoQuery
        ? Task.FromResult<SellerChequeInfoSellerSideDTO?>(null)
        : args![0] is Window.Application.CQRS.SellerPanel.SellerChequeInfo.Command.AddOrEditSellerChequeInfo.AddOrEditSellerChqueInfoCommand
            ? TestCounters.RecordSaveSubmission()
            : Task.FromResult(true);
}));

builder.Services.AddSingleton(FixtureService.Create<IStateService>(name => name switch
{
    nameof(IStateService.GetAllCountries) => Task.FromResult(new List<Window.Domain.ViewModels.Common.SelectListViewModel> { new() { Id = 1, Title = "ایران" } }),
    nameof(IStateService.GetStateChildren) => Task.FromResult(new List<Window.Domain.ViewModels.Common.SelectListViewModel>
    {
        new() { Id = 2, Title = "استان نمونه" }, new() { Id = 3, Title = "شهر نمونه" }
    }),
    _ => throw new NotSupportedException(name)
}));
builder.Services.AddSingleton(FixtureService.Create<IWalletService>(name => throw new NotSupportedException(name)));
builder.Services.AddSingleton(FixtureService.Create<ISellerPersonalVideoService>(name => name switch
{
    nameof(ISellerPersonalVideoService.FillAddOrEditSellerPersonalVideoDTO) => Task.FromResult<AddOrEditSellerPersonalVideoDTO?>(new AddOrEditSellerPersonalVideoDTO
    {
        Title = "ویدیوی آزمایشی",
        AttachmentFileName = "fixture.mp4"
    }),
    nameof(ISellerPersonalVideoService.EditSellerPersonalVideo) => TestCounters.RecordSaveSubmission(),
    _ => throw new NotSupportedException(name)
}));

await using var app = builder.Build();
app.UseRequestLocalization();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("area", "{area:exists}/{controller=Home}/{action=Index}/{id?}");
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapGet("/__culture", () => string.Join("|", CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name,
    CultureInfo.CurrentCulture.DateTimeFormat.Calendar.GetType().Name, 1.5m.ToString("0.0")));
app.MapGet("/__seller-flash", (HttpContext context, ITempDataDictionaryFactory factory) =>
{
    var messages = factory.GetTempData(context);
    messages["success"] = "Fixture success";
    messages["InfoMessage"] = "Fixture information";
    messages["ErrorMessage"] = "Fixture <b>error</b>";
    messages.Save();
    return Results.Redirect("/Seller");
}).RequireAuthorization();
await app.StartAsync();

var baseUrl = new Uri(app.Urls.Single());
using (var dalClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = baseUrl })
using (var dalResponse = await dalClient.GetAsync("/.well-known/assetlinks.json"))
{
    Require(dalResponse.StatusCode == System.Net.HttpStatusCode.OK, "anonymous TWA asset links endpoint returns 200 without redirects");
    Require(dalResponse.Content.Headers.ContentType?.MediaType == "application/json", "TWA asset links JSON content type");
    using var dalJson = System.Text.Json.JsonDocument.Parse(await dalResponse.Content.ReadAsStringAsync());
    var statement = dalJson.RootElement[0];
    Require(statement.GetProperty("relation")[0].GetString() == "delegate_permission/common.handle_all_urls", "TWA relation");
    var target = statement.GetProperty("target");
    Require(target.GetProperty("namespace").GetString() == "android_app" &&
        target.GetProperty("package_name").GetString() == "ir.panjerehyab.twa" &&
        target.GetProperty("sha256_cert_fingerprints")[0].GetString() ==
            "17:06:4A:14:AE:31:3D:71:97:54:18:52:87:97:D2:31:74:7C:31:75:1E:0E:76:DB:87:AD:C6:24:8D:DA:7F:C8",
        "TWA package and signing certificate match the archived APK");
    Require(dalJson.RootElement.GetArrayLength() == 2, "Android and Bazaar statements are separate");
    var bazaar = dalJson.RootElement[1];
    Require(bazaar.GetProperty("relation")[0].GetString() == "check_validation" &&
        bazaar.GetProperty("target").GetProperty("namespace").GetString() == "cafebazaar_twa" &&
        bazaar.GetProperty("target").GetProperty("package_name").GetString() == "ir.panjerehyab.twa",
        "Cafe Bazaar TWA validation statement");
    Console.WriteLine("PASS: public Android and Bazaar Digital Asset Links endpoint.");
}
using var client = new HttpClient { BaseAddress = baseUrl };
client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
Require(await client.GetStringAsync("/__culture") == "fa-IR|fa-IR|GregorianCalendar|1.5", "Persian default and compatible numeric formatting");
Require(await client.GetStringAsync("/__culture?culture=de-DE") == "fa-IR|fa-IR|GregorianCalendar|1.5", "unsupported culture fallback");
Require(await client.GetStringAsync("/__culture?culture=en-US") == "en-US|en-US|GregorianCalendar|1.5", "explicit query preference");
using var cookieRequest = new HttpRequestMessage(HttpMethod.Get, "/__culture");
cookieRequest.Headers.Add("Cookie", ".AspNetCore.Culture=c=en-US|uic=en-US");
using var cookieResponse = await client.SendAsync(cookieRequest);
Require((await cookieResponse.Content.ReadAsStringAsync()).StartsWith("en-US|en-US|"), "explicit cookie preference");
Require((await client.GetAsync("/Seller")).StatusCode == System.Net.HttpStatusCode.Unauthorized, "anonymous seller route challenge");

var activeSummary = FixtureSummary("master");
Require(activeSummary.Kind == SellerStatusKind.Active
    && activeSummary.Link?.Action == "FilterShopProducts"
    && activeSummary.EndDate > DateTime.Now, "active summary exposes management link and valid end date");
Require(FixtureSummary("active-no-end").EndDate is null, "active summary omits a missing end date");
var expiredActive = FixtureSummary("expired-active");
Require(expiredActive.Kind == SellerStatusKind.Inactive
    && expiredActive.Link?.Action == "MarketChargeInformation"
    && expiredActive.EndDate < DateTime.Now, "an expired active period is shown as inactive with renewal information");
var expiredIncomplete = SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
    new(true, true, true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller), null,
    DateTime.Now.AddDays(-1), false, true, DateTime.Now);
Require(expiredIncomplete.Kind == SellerStatusKind.Inactive,
    "the shared expiry rule also covers an incomplete store with an expired period");
var reviewSummary = FixtureSummary("review");
Require(reviewSummary.Kind == SellerStatusKind.InReview && reviewSummary.Link is null
    && reviewSummary.ResponsibleParty == "پشتیبانی"
    && reviewSummary.Message == "اطلاعات فروشگاه در انتظار بررسی پشتیبانی است. در این مرحله اقدامی از طرف شما لازم نیست.",
    "review summary has the exact message, support ownership and no action");
Require(FixtureSummary("pending").ResponsibleParty == "شما"
    && FixtureSummary("needs-completion").ResponsibleParty == "شما", "actionable incomplete states show the seller as responsible");
var acceptedSummary = FixtureSummary("accepted");
Require(acceptedSummary.Kind == SellerStatusKind.ApprovedAwaitingCharge
    && acceptedSummary.Link?.Action == "MarketChargeInformation"
    && acceptedSummary.Link?.Action != "BankPay", "approved summary opens charge information, not payment");
var notEligibleSummary = FixtureSummary("accepted-not-eligible");
Require(notEligibleSummary.Kind == SellerStatusKind.ApprovedNotEligible
    && notEligibleSummary.Link?.Action != "MarketChargeInformation"
    && notEligibleSummary.Link?.Action != "BankPay", "ineligible summary does not present payment");
Require(FixtureSummary("inactive").Link?.Action == "MarketChargeInformation", "eligible inactive summary offers renewal information");
Require(FixtureSummary("inactive-no-renewal").Link?.Action == "FilterTickets", "ineligible inactive summary offers support follow-up");
Require(FixtureSummary("unknown").Link?.Action == "FilterTickets"
    && FixtureSummary("unknown").EndDate is null, "unknown summary stays neutral without date or payment");

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
{
    Channel = Environment.GetEnvironmentVariable("SELLER_CHECK_BROWSER_CHANNEL")
});
await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
{
    Locale = "en-US",
    HasTouch = true,
    ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" }
});
await context.RouteAsync("**/*", route => new Uri(route.Request.Url).Host == baseUrl.Host ? route.ContinueAsync() : route.AbortAsync());
var page = await context.NewPageAsync();
var response = await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
Require(response?.Status == 200, "authenticated dashboard response");
var brand = page.Locator(".seller-brand");
var brandLogo = brand.Locator("img");
await Assertions.Expect(brand).ToHaveAttributeAsync("href", "/Seller");
Require(await brandLogo.EvaluateAsync<bool>("logo => logo.complete && logo.naturalWidth === 144 && new URL(logo.src).pathname === '/Site/Manifest/logo144.png'"),
    "seller header loads the original Panjerehyab logo");
await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fa-IR");
await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
await Assertions.Expect(page.Locator(".seller-page-heading h1")).ToHaveTextAsync("داشبورد فروشنده");
var storeLink = page.Locator(".seller-page-heading" ).GetByRole(AriaRole.Link, new() { Name = "رفتن به فروشگاه", Exact = true });
await Assertions.Expect(storeLink).ToHaveAttributeAsync("href", "/" );
Require((await page.Locator(".seller-metric dd").AllTextContentsAsync()).SequenceEqual(["12", "34", "56", "78"]), "dashboard counts");
await Assertions.Expect(page.Locator(".seller-notice a")).ToHaveAttributeAsync("href", "/Seller/Account/EditProfile");
await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/ShopProduct/CreateProduct']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/ShopOrder/ManageOrderPage']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/User/AddNewUser']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-shortcuts a").First).ToHaveClassAsync("seller-shortcut seller-store-shortcut");
await Assertions.Expect(page.Locator(".seller-shortcuts .seller-store-badge")).ToHaveTextAsync("فعال");
Require(await page.Locator(".seller-metric").EvaluateAllAsync<bool>("""
    async cards => {
        const backgrounds = cards.map(card => getComputedStyle(card).backgroundImage);
        const illustrations = backgrounds.map(background => background.match(/url\("([^"]+)"\)/)?.[1]);
        if (new Set(backgrounds).size !== 4 || illustrations.some(url => !url)) return false;
        await Promise.all([...new Set(illustrations)].map(async url => {
            const image = new Image();
            image.src = url;
            await image.decode();
        }));
        return new Set(illustrations).size >= 2;
    }
    """), "activity cards have distinct tinted backgrounds and load their illustrations");
var headerStoreStatus = page.Locator("#seller-store-status-button");
await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("فعال"));
await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("data-status", "active");
Require(await headerStoreStatus.EvaluateAsync<bool>("button => getComputedStyle(button).backdropFilter === 'blur(10px)' && getComputedStyle(button).backgroundImage.includes('rgba')"),
    "active status uses a translucent glass background");
await Assertions.Expect(page.Locator(".seller-store-progress")).ToHaveCountAsync(0);
var statusSummary = page.Locator(".seller-status-summary");
Require(await statusSummary.CountAsync() == 1, "owner dashboard renders the store status summary");
await Assertions.Expect(statusSummary).ToHaveAttributeAsync("data-kind", "Active");
await Assertions.Expect(statusSummary.Locator("h2")).ToHaveTextAsync("فروشگاه فعال است");
await Assertions.Expect(statusSummary.Locator(".seller-status-summary-action")).ToHaveAttributeAsync("href", "/Seller/ShopProduct/FilterShopProducts");
Require(!(await statusSummary.InnerHTMLAsync()).Contains("BankPay"), "active summary contains no direct payment link");

foreach (var width in new[] { 320, 390, 767, 768, 1024, 1440 })
{
    await page.SetViewportSizeAsync(width, 720);
    await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToBeVisibleAsync();
    await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync("فعال");
    var statusIcon = await headerStoreStatus.Locator(".seller-store-status-icon").BoundingBoxAsync();
    var statusLabel = await headerStoreStatus.Locator(".seller-store-status-label").BoundingBoxAsync();
    Require(statusIcon is not null && statusLabel is not null
        && statusLabel.X + statusLabel.Width <= statusIcon.X
        && Math.Abs(statusIcon.Y + statusIcon.Height / 2 - statusLabel.Y - statusLabel.Height / 2) < 1,
        $"Persian store status label sits beside the icon at {width}px");
    var logoBox = await brandLogo.BoundingBoxAsync();
    Require(logoBox is { X: >= 0 } && logoBox.X + logoBox.Width <= width
        && Math.Abs(logoBox.Width - logoBox.Height) < 1, $"seller logo fits without distortion at {width}px");
    Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), $"no horizontal overflow at {width}px");
    Require(await page.EvaluateAsync<bool>("""
        () => {
            const style = selector => getComputedStyle(document.querySelector(selector));
            const size = selector => parseFloat(style(selector).fontSize);
            const weight = selector => Number(style(selector).fontWeight);
            return size('.seller-dashboard h2') > size('.seller-store-card-copy strong')
                && size('.seller-store-card-copy strong') > size('.seller-store-card-copy small')
                && weight('.seller-store-card-copy strong') > weight('.seller-store-card-copy small')
                && size('.seller-metric dd') > size('.seller-metric dt')
                && weight('.seller-metric dd') > weight('.seller-metric dt')
                && weight('.seller-navigation-inner > a[aria-current]') > weight('.seller-navigation-inner > a:not([aria-current])');
        }
        """), $"seller dashboard typography hierarchy at {width}px");
    var grid = page.Locator(".seller-shortcuts");
    var columns = await grid.EvaluateAsync<int>("element => getComputedStyle(element).gridTemplateColumns.split(' ').length");
    Require(columns == (width < 768 ? 2 : 4), $"responsive shortcut columns at {width}px");
    var card = grid.Locator("a").First;
    var box = await card.BoundingBoxAsync();
    Require(box is { Height: >= 44, Width: >= 44 }, $"touch target at {width}px");

    var nav = page.Locator(".seller-navigation");
    if (width < 768)
    {
        await Assertions.Expect(nav).ToBeVisibleAsync();
        await Assertions.Expect(nav).ToHaveCSSAsync("position", "fixed");
        await Assertions.Expect(nav.Locator("[aria-current=page]")).ToHaveCountAsync(1);
        await page.EvaluateAsync("document.scrollingElement.scrollTop = document.scrollingElement.scrollHeight");
        var navBox = await nav.BoundingBoxAsync();
        var noticeBox = await page.Locator(".seller-shortcut").Last.BoundingBoxAsync();
        Require(navBox != null && noticeBox != null && noticeBox.Y + noticeBox.Height < navBox.Y,
            $"last dashboard content remains above navigation at {width}px (notice y={noticeBox?.Y}, height={noticeBox?.Height}, nav y={navBox?.Y})");
    }
    else
    {
        await Assertions.Expect(nav).ToBeVisibleAsync();
        await Assertions.Expect(nav).ToHaveCSSAsync("position", "static");
        await Assertions.Expect(page.Locator(".seller-account-name")).ToBeVisibleAsync();
    }
}

await page.SetViewportSizeAsync(320, 720);
await page.EvaluateAsync("document.scrollingElement.scrollTop = 0");
var navigation = page.GetByRole(AriaRole.Navigation, new() { Name = "ناوبری پنل فروشنده" });
await Assertions.Expect(navigation.GetByRole(AriaRole.Link)).ToHaveCountAsync(3);
await navigation.GetByRole(AriaRole.Link, new() { Name = "سفارش‌ها", Exact = true }).TapAsync();
await Assertions.Expect(page).ToHaveURLAsync(new Uri(baseUrl, "/Seller/ShopOrder/ManageOrderPage").AbsoluteUri);
await Assertions.Expect(navigation.GetByRole(AriaRole.Link, new() { Name = "سفارش‌ها" })).ToHaveAttributeAsync("aria-current", "page");
await Assertions.Expect(navigation).ToHaveCSSAsync("position", "fixed");
await navigation.GetByRole(AriaRole.Link, new() { Name = "پشتیبانی", Exact = true }).TapAsync();
await Assertions.Expect(page).ToHaveURLAsync(new Uri(baseUrl, "/Seller/Ticket/FilterTickets").AbsoluteUri);
await Assertions.Expect(navigation.GetByRole(AriaRole.Link, new() { Name = "پشتیبانی" })).ToHaveAttributeAsync("aria-current", "page");
var ticketResponse = await page.GotoAsync(new Uri(baseUrl, "/Seller/Ticket/CreateTicket").AbsoluteUri);
Require(ticketResponse?.Status == 200, "create ticket route");
await Assertions.Expect(navigation.GetByRole(AriaRole.Link, new() { Name = "پشتیبانی" })).ToHaveAttributeAsync("aria-current", "true");
await navigation.GetByRole(AriaRole.Link, new() { Name = "داشبورد", Exact = true }).TapAsync();
await Assertions.Expect(page).ToHaveURLAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(page.Locator(".seller-page-heading h1")).ToBeVisibleAsync();

var more = navigation.GetByRole(AriaRole.Button, new() { Name = "بیشتر" });
var moreItems = navigation.Locator("#seller-more-items");
await Assertions.Expect(moreItems).ToBeHiddenAsync();
var collapsedNav = await navigation.BoundingBoxAsync();
await more.FocusAsync();
await page.Keyboard.PressAsync("Enter");
await Assertions.Expect(more).ToHaveAttributeAsync("aria-expanded", "true");
await Assertions.Expect(navigation.GetByRole(AriaRole.Link, new() { Name = "محصولات فروشگاه", Exact = true })).ToBeVisibleAsync();
var moreBox = await moreItems.BoundingBoxAsync();
var expandedNav = await navigation.BoundingBoxAsync();
Require(moreBox is { X: >= 0 } && moreBox.X + moreBox.Width <= 320 && expandedNav != null
    && collapsedNav != null && expandedNav.Height > collapsedNav.Height
    && moreBox.Y >= expandedNav.Y && moreBox.Y + moreBox.Height <= expandedNav.Y + expandedNav.Height,
    "additional links expand the fixed navigation in place at 320px");
await Assertions.Expect(moreItems).ToHaveCSSAsync("position", "static");
var dashboardShortcuts = page.Locator(".seller-shortcuts a");
await Assertions.Expect(moreItems.GetByRole(AriaRole.Link)).ToHaveCountAsync(await dashboardShortcuts.CountAsync() - 2);
await page.EvaluateAsync("document.scrollingElement.scrollTop = document.scrollingElement.scrollHeight");
var lastShortcut = await dashboardShortcuts.Last.BoundingBoxAsync();
Require(lastShortcut != null && lastShortcut.Y + lastShortcut.Height < expandedNav!.Y,
    "expanded navigation leaves enough room to reach the last dashboard shortcut");
await page.Keyboard.PressAsync("Escape");
await Assertions.Expect(moreItems).ToBeHiddenAsync();
await Assertions.Expect(more).ToBeFocusedAsync();
await more.TapAsync();
await navigation.GetByRole(AriaRole.Link, new() { Name = "افزودن کارمند", Exact = true }).TapAsync();
await Assertions.Expect(page).ToHaveURLAsync(new Uri(baseUrl, "/Seller/User/AddNewUser").AbsoluteUri);
var pageHeading = page.Locator(".seller-page-heading");
await Assertions.Expect(pageHeading.GetByRole(AriaRole.Button, new() { Name = "بازگشت" })).ToBeVisibleAsync();
await Assertions.Expect(pageHeading.Locator(".seller-page-back .fa-arrow-left" )).ToBeVisibleAsync();
var pageTitleBox = await pageHeading.Locator("h1").BoundingBoxAsync();
var pageBackBox = await pageHeading.Locator("[data-seller-back]").BoundingBoxAsync();
var backLabelBox = await pageHeading.Locator(".seller-page-back span").BoundingBoxAsync();
var backArrowBox = await pageHeading.Locator(".seller-page-back i").BoundingBoxAsync();
Require(backLabelBox is not null && backArrowBox is not null && backArrowBox.X + backArrowBox.Width <= backLabelBox.X,
    "back arrow points left and sits before the label");
Require(pageTitleBox is not null && pageBackBox is not null && pageTitleBox.X > pageBackBox.X,
    "RTL title sits right of the back button in the glass header");
Require(await pageHeading.EvaluateAsync<bool>("element => getComputedStyle(element).backdropFilter.includes('blur')"), "page heading uses glass blur" );
Require(await pageHeading.EvaluateAsync<bool>("element => getComputedStyle(element).backgroundImage.includes('255, 231, 208')"), "glass heading keeps a warm peach tint");
await pageHeading.Locator("[data-seller-back]").ClickAsync();
await Assertions.Expect(page).ToHaveURLAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await page.GotoAsync(new Uri(baseUrl, "/Seller/User/AddNewUser").AbsoluteUri);
var formResponse = await page.ReloadAsync();
await Assertions.Expect(more).ToHaveAttributeAsync("data-section-active", "true");
Require(formResponse?.Status == 200, "employee form response");
await Assertions.Expect(navigation.GetByRole(AriaRole.Link)).ToHaveCountAsync(3);
await Assertions.Expect(navigation.Locator(".seller-navigation-inner > a[aria-current]")).ToHaveCountAsync(0);
await Assertions.Expect(navigation).ToHaveCSSAsync("position", "fixed");
Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), "employee form fits narrow viewport");
Require(await page.EvaluateAsync<bool>("async () => (await Promise.all([400, 500, 700].map(w => document.fonts.load(w + ' 16px SellerShabnam', 'پنجره')))).every(faces => faces.length > 0)"),
    "local Shabnam files load in all weights");
Require(await page.Locator("#Username").EvaluateAsync<bool>("field => getComputedStyle(field).fontFamily.startsWith('SellerShabnam')"), "form field uses Shabnam");
await Assertions.Expect(page.Locator("#Username")).ToHaveCSSAsync("font-size", "15px");
await Assertions.Expect(page.Locator("label[for=Username]")).ToHaveCSSAsync("font-weight", "500");
await Assertions.Expect(page.Locator(".seller-page-title")).ToHaveCSSAsync("font-weight", "700");
Require(await navigation.Locator(".fa").First.EvaluateAsync<bool>("icon => getComputedStyle(icon).fontFamily.includes('FontAwesome')"), "navigation retains icon font");
await page.EvaluateAsync("document.scrollingElement.scrollTop = document.scrollingElement.scrollHeight");
var footerEdge = await navigation.BoundingBoxAsync();
var lastField = await page.Locator("label[for=NewAvatar]").BoundingBoxAsync();
Require(footerEdge != null && lastField != null && lastField.Y + lastField.Height <= footerEdge.Y,
    "mobile navigation does not cover employee form");
await page.EvaluateAsync("document.scrollingElement.scrollTop = 0");

var account = page.GetByRole(AriaRole.Button, new() { Name = "حساب فروشنده" });
await Assertions.Expect(account.Locator(".seller-avatar")).ToBeVisibleAsync();
Require(await account.Locator(".seller-avatar").EvaluateAsync<bool>("avatar => avatar.complete && avatar.naturalWidth > 0"), "profile image loaded");
await account.FocusAsync();
await page.Keyboard.PressAsync("Enter");
await Assertions.Expect(account).ToHaveAttributeAsync("aria-expanded", "true");
await Assertions.Expect(page.Locator(".seller-account a[href='/Seller/Account/EditProfile']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-account a[href='/Logout']")).ToBeVisibleAsync();
await page.Keyboard.PressAsync("Escape");
await Assertions.Expect(account).ToHaveAttributeAsync("aria-expanded", "false");

var language = page.GetByRole(AriaRole.Button, new() { Name = "زبان پنل" });
await language.ClickAsync();
await Assertions.Expect(page.Locator(".seller-language a[lang='fa-IR']")).ToHaveAttributeAsync("aria-current", "true");
var english = page.Locator(".seller-language a[lang='en-US']");
await Assertions.Expect(english).ToBeVisibleAsync();
Require((await english.GetAttributeAsync("href"))?.Contains("culture=en-US") == true, "English preference action is available");

await page.GotoAsync(new Uri(baseUrl, "/Seller?culture=en-US").AbsoluteUri);
await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "ltr");
await Assertions.Expect(page.Locator(".seller-page-heading h1")).ToHaveTextAsync("Seller dashboard");
foreach (var fixture in new[] { "employee", "pending" })
{
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = fixture });
    await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
    await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/ShopProduct/CreateProduct']")).ToHaveCountAsync(0);
    await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/Ticket/FilterTickets']")).ToBeVisibleAsync();
    await Assertions.Expect(page.Locator(".seller-shortcuts a[href='/Seller/User'], .seller-shortcuts a[href='/Seller/User/AddNewUser'], #seller-more-items a[href='/Seller/User'], #seller-more-items a[href='/Seller/User/AddNewUser']")).ToHaveCountAsync(0);
    if (fixture == "pending")
    {
        await Assertions.Expect(page.Locator("#seller-overview-title")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".seller-store-progress progress")).ToHaveAttributeAsync("value", "0");
        await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveCountAsync(1);
    }
    else
    {
        await Assertions.Expect(page.Locator(".seller-store-shortcut")).ToHaveCountAsync(0);
        await Assertions.Expect(headerStoreStatus).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".seller-metric")).ToHaveCountAsync(4);
        await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveCountAsync(0);
    }
}

foreach (var (fixture, percent, nextAction, badge) in new[]
{
    ("pending", "0", "AddPersonalInfo", "نیاز به تکمیل"),
    ("setup-links", "33", "ListOfPersonalInfo", "اطلاعات فروشگاه ذخیره شد"),
    ("setup-sample", "67", "ListOfPersonalInfo", "اطلاعات فروشگاه ذخیره شد")
})
{
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = fixture });
    await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
    var progressCard = page.Locator(".seller-notice").Filter(new() { Has = page.Locator("progress") });
    await Assertions.Expect(progressCard.Locator("progress")).ToHaveAttributeAsync("value", percent);
    await Assertions.Expect(progressCard.Locator("a")).ToHaveAttributeAsync("href", "/Seller/SellerPersonalInfo/" + nextAction);
    await Assertions.Expect(page.Locator(".seller-shortcuts .seller-store-badge")).ToHaveTextAsync(badge);
    await Assertions.Expect(progressCard).ToContainTextAsync("این درصد معیار تأیید یا آمادگی ارسال پرونده نیست.");
    if (fixture != "pending")
        await Assertions.Expect(progressCard).ToContainTextAsync("بخش‌های اختیاری");
}

foreach (var (fixture, kind, title, href) in new (string Fixture, string Kind, string Title, string? Href)[]
{
    ("pending", "FirstLogin", "شماره موبایل تأیید شد", "/Seller/SellerPersonalInfo/ManagePersonalInfoLink"),
    ("setup-links", "Incomplete", "اطلاعات الزامی ذخیره شد", "/Seller/SellerPersonalInfo/ListOfPersonalInfo"),
    ("setup-sample", "Incomplete", "اطلاعات الزامی ذخیره شد", "/Seller/SellerPersonalInfo/ListOfPersonalInfo"),
    ("needs-completion", "Incomplete", "اطلاعات الزامی ذخیره شد", "/Seller/SellerPersonalInfo/ListOfPersonalInfo"),
    ("review", "InReview", "در انتظار بررسی پشتیبانی", null),
    ("rejected", "NeedsCorrection", "نیاز به اصلاح اطلاعات", "/Seller/SellerPersonalInfo/ManagePersonalInfoLink"),
    ("accepted", "ApprovedAwaitingCharge", "اطلاعات فروشگاه تأیید شد", "/Seller/SellerPersonalInfo/MarketChargeInformation"),
    ("accepted-not-eligible", "ApprovedNotEligible", "اطلاعات فروشگاه تأیید شد", "/Seller/Ticket/FilterTickets"),
    ("inactive", "Inactive", "فروشگاه غیرفعال است", "/Seller/SellerPersonalInfo/MarketChargeInformation"),
    ("inactive-no-renewal", "Inactive", "فروشگاه غیرفعال است", "/Seller/Ticket/FilterTickets"),
    ("expired-active", "Inactive", "فروشگاه غیرفعال است", "/Seller/SellerPersonalInfo/MarketChargeInformation"),
    ("active-no-end", "Active", "فروشگاه فعال است", "/Seller/ShopProduct/FilterShopProducts"),
    ("unknown", "Unknown", "وضعیت فروشگاه نامشخص است", "/Seller/Ticket/FilterTickets")
})
{
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = fixture });
    await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
    var summary = page.Locator(".seller-status-summary");
    Require(await summary.CountAsync() == 1, $"{fixture} dashboard renders one status summary");
    await Assertions.Expect(summary).ToHaveAttributeAsync("data-kind", kind);
    await Assertions.Expect(summary.Locator("h2")).ToHaveTextAsync(title);
    var summaryAction = summary.Locator(".seller-status-summary-action");
    if (href is null)
    {
        await Assertions.Expect(summaryAction).ToHaveCountAsync(0);
    }
    else
    {
        await Assertions.Expect(summaryAction).ToHaveAttributeAsync("href", href);
    }

    var summaryHtml = await summary.InnerHTMLAsync();
    Require(!summaryHtml.Contains("BankPay"), $"{fixture} summary never links directly to payment");
    if (fixture is "review" or "accepted-not-eligible" or "inactive-no-renewal" or "unknown")
        Require(!summaryHtml.Contains("MarketChargeInformation"), $"{fixture} summary does not present charge as the next step");

    if (fixture == "review")
    {
        await Assertions.Expect(summary).ToContainTextAsync("در این مرحله اقدامی از طرف شما لازم نیست.");
        await Assertions.Expect(summary).ToContainTextAsync("مسئول اقدام: پشتیبانی");
        await Assertions.Expect(summary).ToContainTextAsync("زمان ارسال برای بررسی");
    }
    if (fixture == "pending")
        await Assertions.Expect(summary).ToContainTextAsync("مسئول اقدام: شما");
    if (fixture == "rejected")
        await Assertions.Expect(summary).ToContainTextAsync("اصلاح کنید");
    if (fixture == "active-no-end")
        Require(!summaryHtml.Contains("تاریخ پایان اعتبار"), "active summary without an end date renders no date");
    if (fixture == "expired-active")
    {
        await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("data-status", "inactive");
        await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync("غیرفعال");
        await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("غیرفعال"));
    }
    if (fixture == "unknown")
    {
        Require(!summaryHtml.Contains("تاریخ پایان اعتبار"), "unknown summary renders no date");
        Require(!summaryHtml.Contains("شرایط فعال‌سازی"), "unknown summary does not guess payment eligibility");
    }
}

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" });
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("data-status", "active");
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveAttributeAsync("data-kind", "Active");

Require(TestCounters.ChargeChecks == 0, "dashboard navigation reads status without calling CheckUserCharge");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "pending" });
var addProfileResponse = await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/AddPersonalInfo").AbsoluteUri);
Require(addProfileResponse?.Status == 200, "new owner can open the initial store information form");
await page.SetViewportSizeAsync(360, 800);
Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"),
    "initial store information form fits 360px");
await Assertions.Expect(page.Locator(".seller-field-requirement.is-required").First).ToBeVisibleAsync();
Require(await page.Locator(".seller-field-requirement.is-required").CountAsync() >= 11,
    "initial form marks required text fields and documents");
Require(await page.Locator(".seller-field-requirement.is-optional").CountAsync() >= 1,
    "initial form marks the optional seller type");
await page.Locator("#NationalCode").FillAsync("1234567890");
await page.Locator("#CompanyName").FillAsync("فروشگاه آزمایشی");
await page.Locator("#PeriodTimesOfWork").FillAsync("۸ تا ۱۶");
await page.Locator("#Resume").FillAsync("رزومهٔ آزمایشی");
await page.Locator("#WorkAddress").FillAsync("آدرس آزمایشی");
await page.EvaluateAsync("""
    () => {
        document.querySelector('#CountryId').value = '1';
        document.querySelector('#StateId').innerHTML = '<option value="2" selected>استان آزمایشی</option>';
        document.querySelector('#CityId').innerHTML = '<option value="3" selected>شهر آزمایشی</option>';
    }
    """);
await page.EvaluateAsync("document.querySelector('form').submit()");
await page.WaitForLoadStateAsync(LoadState.Load);
Require(await page.Locator("#CompanyName").InputValueAsync() == "فروشگاه آزمایشی", "invalid initial form preserves the company name");
Require(await page.Locator("#NationalCode").InputValueAsync() == "1234567890", "invalid initial form preserves the national code");
Require(await page.Locator("#CountryId").InputValueAsync() == "1", "invalid initial form preserves the country");
Require(await page.Locator("#StateId").InputValueAsync() == "2", "invalid initial form preserves the province");
Require(await page.Locator("#CityId").InputValueAsync() == "3", "invalid initial form preserves the city");
await Assertions.Expect(page.Locator("[data-valmsg-for='PhotoOfNationalCode']")).ToContainTextAsync("الزامی");
await Assertions.Expect(page.Locator("[data-valmsg-for='PhotoOfBusinessLicense']")).ToContainTextAsync("الزامی");
await Assertions.Expect(page.Locator("[data-valmsg-for='CompanyLogo']")).ToContainTextAsync("الزامی");
// Browser regression: client validation and actual server decoder rejection both retain other File inputs.
await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/AddPersonalInfo").AbsoluteUri);
using var pngImage = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(32, 32);
using var pngStream = new MemoryStream();
pngImage.Save(pngStream, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
var profilePng = pngStream.ToArray();
var goodPhoto = new FilePayload { Name = "synthetic.png", MimeType = "image/png", Buffer = profilePng };
var badPhoto = new FilePayload { Name = "malformed.png", MimeType = "image/png", Buffer = new byte[] { 137, 80, 78, 71 } };
await page.Locator("#NationalCode").FillAsync("۰۱۲۳۴۵۶۷۸۹");
await page.Locator("#CompanyName").FillAsync("فروشگاه آزمایشی");
await page.Locator("#PeriodTimesOfWork").FillAsync("8-16");
await page.Locator("#Resume").FillAsync("رزومهٔ آزمایشی");
await page.Locator("#WorkAddress").FillAsync("آدرس آزمایشی");
await page.EvaluateAsync("""
    () => {
        document.querySelector('#CountryId').value = '1';
        document.querySelector('#StateId').innerHTML = '<option value="2" selected>استان آزمایشی</option>';
        document.querySelector('#CityId').innerHTML = '<option value="3" selected>شهر آزمایشی</option>';
    }
    """);
await page.Locator("#UserAvatar1").SetInputFilesAsync(goodPhoto);
await page.Locator("#UserAvatar2").SetInputFilesAsync(badPhoto);
await page.Locator("#UserAvatar3").SetInputFilesAsync(goodPhoto);
await page.Locator("#CompanyName").FillAsync("");
await page.EvaluateAsync("window.sellerProfileSubmit.submit()");
await Assertions.Expect(page.Locator("[data-valmsg-for=CompanyName]")).Not.ToBeEmptyAsync();
Require(await page.Locator("#UserAvatar1").EvaluateAsync<int>("input => input.files.length") == 1, "initial form retains documents after client validation");
await page.Locator("#CompanyName").FillAsync("فروشگاه آزمایشی");
var profileErrorResponse = page.WaitForResponseAsync(r => r.Url.Contains("AddPersonalInfo") && r.Status == 422);
await page.EvaluateAsync("void window.sellerProfileSubmit.submit()");
await profileErrorResponse;
await Assertions.Expect(page.Locator("[data-valmsg-for=PhotoOfNationalCode]")).ToContainTextAsync("تصویر معتبر نیست");
Require(await page.Locator("#UserAvatar1").EvaluateAsync<int>("input => input.files.length") == 1 &&
    await page.Locator("#UserAvatar3").EvaluateAsync<int>("input => input.files.length") == 1, "initial form retains valid documents after server validation");
await Assertions.Expect(page.Locator("#NationalCode")).ToHaveValueAsync("0123456789");
await page.Locator("#UserAvatar2").SetInputFilesAsync(goodPhoto);
await page.EvaluateAsync("void window.sellerProfileSubmit.submit()");
await page.WaitForURLAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/ListOfPersonalInfo").AbsoluteUri);

// Protected retrieval: synthetic image, owner-only access, no public static copy.
var privateTestFolder = Path.Combine(Path.GetTempPath(), "seller-private-http-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(privateTestFolder);
var previousPrivateFolder = Environment.GetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH");
Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", privateTestFolder);
try
{
    var privateFile = Path.Combine(privateTestFolder, "private-00000000000000000000000000000001.jpg");
    using (var stream = File.Create(privateFile))
        pngImage.Save(stream, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder());
    var privateUrl = new Uri(baseUrl, "/Seller/SellerDocument/Read/national-card").AbsoluteUri;
    await using var anonymousRequest = await playwright.APIRequest.NewContextAsync();
    Require((await anonymousRequest.GetAsync(privateUrl, new() { MaxRedirects = 0 })).Status is 401 or 403 or 302,
        "anonymous requests cannot retrieve owner identity documents");
    var ownerHeaders = new Dictionary<string, string> { ["X-Seller-Fixture"] = "private-docs" };
    var documentResponse = await page.APIRequest.GetAsync(privateUrl, new() { Headers = ownerHeaders });
    Require(documentResponse.Status == 200 && documentResponse.Headers["cache-control"].Contains("no-store"),
        "owner can retrieve their private image with no-store");
    Require((await page.APIRequest.GetAsync(privateUrl, new() { Headers = new Dictionary<string, string> { ["X-Seller-Fixture"] = "employee" } })).Status == 403,
        "employee cannot retrieve owner identity documents");
    Require((await page.APIRequest.GetAsync(privateUrl, new() { Headers = new Dictionary<string, string> { ["X-Seller-Fixture"] = "pending" } })).Status == 404,
        "seller without profile cannot retrieve another seller document");
    Require((await page.APIRequest.GetAsync(new Uri(baseUrl, "/content/images/SellerInfo/main/private-00000000000000000000000000000001.jpg").AbsoluteUri,
        new() { Headers = ownerHeaders })).Status == 404, "private identity image has no public static path");
}
finally
{
    Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", previousPrivateFolder);
    Directory.Delete(privateTestFolder, recursive: true);
}
await page.SetViewportSizeAsync(320, 720);

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "review" });
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await page.ReloadAsync();
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveAttributeAsync("data-kind", "InReview");
await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/PageOfManageSellerInformation?welcome=1").AbsoluteUri);
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveAttributeAsync("data-kind", "InReview");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "inactive" });
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("data-status", "inactive");
await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync("غیرفعال");
Require(await headerStoreStatus.EvaluateAsync<bool>("button => getComputedStyle(button).backdropFilter === 'blur(10px)' && getComputedStyle(button).backgroundImage.includes('rgba')"),
    "inactive status uses a translucent glass background");
foreach (var (fixture, badge, shortLabel) in new[] { ("review", "در انتظار بررسی", "بررسی"), ("rejected", "نیاز به اصلاح", "اصلاح") })
{
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = fixture });
    await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
    await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("data-status", fixture == "review" ? "review" : "correction");
    Require(await headerStoreStatus.EvaluateAsync<bool>("button => getComputedStyle(button).backdropFilter === 'blur(10px)' && getComputedStyle(button).backgroundImage.includes('rgba')"),
        "pending/correction status uses a translucent glass background");
    await Assertions.Expect(page.Locator(".seller-shortcuts .seller-store-badge")).ToHaveTextAsync(badge);
    await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(badge));

    await page.GotoAsync(new Uri(baseUrl, "/Seller/ShopOrder/ManageOrderPage").AbsoluteUri);
    await Assertions.Expect(headerStoreStatus).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex(badge));
    await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToBeVisibleAsync();
    await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync(shortLabel);
    await headerStoreStatus.FocusAsync();
    await page.Keyboard.PressAsync("Enter");
    var storeStatusMenu = page.Locator("#seller-store-status-menu");
    await Assertions.Expect(storeStatusMenu).ToBeVisibleAsync();
    await Assertions.Expect(storeStatusMenu.Locator(".seller-store-badge")).ToHaveTextAsync(badge);
    await Assertions.Expect(storeStatusMenu.Locator("a")).ToHaveAttributeAsync("href", "/Seller/SellerPersonalInfo/PageOfManageSellerInformation");
    var menuBox = await storeStatusMenu.BoundingBoxAsync();
    Require(menuBox is { X: >= 0 } && menuBox.X + menuBox.Width <= 320, "store approval menu fits on narrow screens");
}

var managePath = new Uri(baseUrl, "/Seller/SellerPersonalInfo/PageOfManageSellerInformation").AbsoluteUri;
foreach (var (fixture, kind, href) in new[]
{
    ("review", "InReview", (string?)null),
    ("rejected", "NeedsCorrection", "/Seller/SellerPersonalInfo/ManagePersonalInfoLink"),
    ("accepted", "ApprovedAwaitingCharge", "/Seller/SellerPersonalInfo/MarketChargeInformation")
})
{
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = fixture });
    Require((await page.GotoAsync(managePath))?.Status == 200, $"{fixture} store management page responds");
    var manageSummary = page.Locator(".seller-status-summary");
    Require(await manageSummary.CountAsync() == 1, $"{fixture} store management page renders the status summary");
    Require(await page.Locator(".seller-profile-completion").CountAsync() == 1,
        $"{fixture} store management page renders the saved-profile checklist");
    await Assertions.Expect(manageSummary).ToHaveAttributeAsync("data-kind", kind);
    var manageAction = manageSummary.Locator(".seller-status-summary-action");
    if (href is null)
        await Assertions.Expect(manageAction).ToHaveCountAsync(0);
    else
        await Assertions.Expect(manageAction).ToHaveAttributeAsync("href", href);
    Require(!(await manageSummary.InnerHTMLAsync()).Contains("BankPay"), $"{fixture} management summary never links directly to payment");
}
Require(TestCounters.ChargeChecks > 0, "the existing store management route still performs its charge check");
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "setup-links" });
await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/PageOfManageSellerInformation").AbsoluteUri);
var completion = page.Locator(".seller-profile-completion");
await Assertions.Expect(completion).ToContainTextAsync("اطلاعات و مدارک");
await Assertions.Expect(completion).ToContainTextAsync("ذخیره شده");
await Assertions.Expect(completion).ToContainTextAsync("لینک‌های ارتباطی");
await Assertions.Expect(completion).ToContainTextAsync("ثبت نشده");
await Assertions.Expect(completion).ToContainTextAsync("اختیاری");
await Assertions.Expect(completion).ToContainTextAsync("معیار تأیید یا آمادگی ارسال پرونده نیست");
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveAttributeAsync("data-kind", "Incomplete");
await page.SetViewportSizeAsync(360, 800);
Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"),
    "profile completion checklist fits 360px");
await Assertions.Expect(completion).ToBeVisibleAsync();
var viewEdit = page.Locator(".databox a[href='/Seller/SellerPersonalInfo/ListOfPersonalInfo']");
await Assertions.Expect(viewEdit).ToHaveTextAsync("مشاهده و ویرایش اطلاعات");
await viewEdit.ClickAsync();
var ownerProfilePath = new Uri(baseUrl, "/Seller/SellerPersonalInfo/ListOfPersonalInfo").AbsoluteUri;
await Assertions.Expect(page).ToHaveURLAsync(ownerProfilePath);
await Assertions.Expect(page.Locator("#CompanyName")).ToHaveValueAsync("فروشگاه نمونه");
await Assertions.Expect(page.Locator(".seller-document img[ImageFile='1']")).ToHaveAttributeAsync("src",
    new System.Text.RegularExpressions.Regex("national-card"));
await Assertions.Expect(page.Locator(".seller-link-row")).ToHaveCountAsync(0);
await Assertions.Expect(page.Locator(".seller-work-sample-row")).ToHaveCountAsync(0);
await page.SetViewportSizeAsync(1440, 900);
await Assertions.Expect(page.Locator(".seller-wizard-actions")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("[data-wizard-target]")).ToHaveCountAsync(3);
await page.SetViewportSizeAsync(360, 800);
await Assertions.Expect(page.Locator(".seller-wizard-actions")).ToBeVisibleAsync();
await page.EvaluateAsync("document.scrollingElement.scrollTop = document.scrollingElement.scrollHeight");
var wizardActionBox = await page.Locator(".seller-wizard-actions").BoundingBoxAsync();
var wizardNavigationBox = await page.Locator(".seller-navigation").BoundingBoxAsync();
var lastDocumentBox = await page.Locator(".seller-document").Last.BoundingBoxAsync();
Require(wizardActionBox is not null && wizardNavigationBox is not null
    && wizardActionBox.Y >= 0 && wizardActionBox.Y + wizardActionBox.Height <= wizardNavigationBox.Y,
    "sticky wizard actions stay above the mobile navigation");
Require(lastDocumentBox is not null && lastDocumentBox.Y + lastDocumentBox.Height <= wizardActionBox!.Y,
    "sticky wizard actions do not cover the last document field");
await page.EvaluateAsync("document.scrollingElement.scrollTop = 0");
await Assertions.Expect(page.Locator("[data-wizard-target]")).ToHaveCountAsync(3);
await Assertions.Expect(page.Locator("[data-wizard-target='info']")).ToHaveAttributeAsync("aria-current", "step");
await Assertions.Expect(page.Locator("[data-wizard-prev]")).ToBeHiddenAsync();
await Assertions.Expect(page.Locator("[data-wizard-next]")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("[data-wizard-submit]")).ToBeVisibleAsync();
await page.Locator("#CompanyName").FillAsync("نام حفظ‌شدهٔ مرحله");
await page.Locator("[data-wizard-next]").ClickAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='links']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='info']")).ToBeHiddenAsync();
await Assertions.Expect(page.Locator("[data-wizard-target='links']")).ToHaveAttributeAsync("aria-current", "step");
await page.Locator("[data-wizard-submit]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeVisibleAsync();
await page.Locator("#sellerSubmitReviewModal .modal-footer [data-dismiss=modal]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeHiddenAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='links']")).ToBeVisibleAsync();
await page.Locator("[data-wizard-next]").ClickAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='samples']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("[data-wizard-next]")).ToBeHiddenAsync();
await page.Locator("[data-wizard-submit]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeVisibleAsync();
await page.Locator("#sellerSubmitReviewModal .modal-footer [data-dismiss=modal]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeHiddenAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='samples']")).ToBeVisibleAsync();
await page.Locator("[data-wizard-prev]").ClickAsync();
await page.Locator("[data-wizard-prev]").ClickAsync();
await Assertions.Expect(page.Locator("[data-wizard-step='info']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("#CompanyName")).ToHaveValueAsync("نام حفظ‌شدهٔ مرحله");
var documentInput = page.Locator("#ImageOfNationalCode");
await documentInput.SetInputFilesAsync(new FilePayload
{
    Name = "draft-national.png",
    MimeType = "image/png",
    Buffer = new byte[] { 137, 80, 78, 71 }
});
await page.Locator("[data-wizard-next]").ClickAsync();
await page.Locator("[data-wizard-prev]").ClickAsync();
Require(await documentInput.EvaluateAsync<int>("input => input.files.length") == 1,
    "selected document survives moving between steps");
await documentInput.SetInputFilesAsync(Array.Empty<FilePayload>());
await page.Locator("[data-wizard-submit]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewTitle")).ToHaveTextAsync("ارسال نهایی اطلاعات");
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal .modal-body")).ToContainTextAsync("آیا می‌خواهی پرونده را برای بررسی پشتیبانی ارسال کنی؟");
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal .modal-body")).ToContainTextAsync("لینک‌ها و نمونه‌کارها اختیاری");
await page.Locator("#sellerSubmitReviewModal .modal-footer [data-dismiss=modal]").ClickAsync();
await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeHiddenAsync();
await Assertions.Expect(page).ToHaveURLAsync(ownerProfilePath);
Require(await page.Locator(".seller-operation-notices").CountAsync() == 0, "cancelling the confirmation does not submit the profile");
await page.Locator("[data-wizard-submit]").ClickAsync();
await page.Locator("#sellerSubmitReviewConfirm").ClickAsync();
await page.WaitForURLAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(page.Locator(".seller-operation-notices")).ToContainTextAsync("پرونده برای بررسی پشتیبانی ارسال شد");
await page.GotoAsync(ownerProfilePath);
await Assertions.Expect(page.Locator(".seller-document img[ImageFile='1']")).ToHaveAttributeAsync("src",
    new System.Text.RegularExpressions.Regex("national-card"));

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "pending" });
await page.GotoAsync(managePath);
var firstProfileAction = page.Locator(".seller-status-summary-action");
await Assertions.Expect(firstProfileAction).ToHaveAttributeAsync("href", "/Seller/SellerPersonalInfo/ManagePersonalInfoLink");
await firstProfileAction.ClickAsync();
await Assertions.Expect(page).ToHaveURLAsync(ownerProfilePath);
await Assertions.Expect(page.Locator("[data-wizard-target]")).ToHaveCountAsync(3);
await Assertions.Expect(page.Locator("[data-wizard-submit]")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-document .seller-field-requirement.is-required")).ToHaveCountAsync(3);
var newSellerSubmissionPosts = new List<string>();
void TrackNewSellerSubmission(object? sender, Microsoft.Playwright.IRequest request)
{
    if (request.Method == "POST" && request.Url.Contains("UpdateSellerPersonlInfo", StringComparison.OrdinalIgnoreCase))
        newSellerSubmissionPosts.Add(request.Url);
}
page.Request += TrackNewSellerSubmission;
foreach (var step in new[] { "info", "links", "samples" })
{
    await page.Locator($"[data-wizard-target='{step}']").ClickAsync();
    await page.Locator("[data-wizard-submit]").ClickAsync();
    await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeVisibleAsync();
    await page.Locator("#sellerSubmitReviewModal .modal-footer [data-dismiss=modal]").ClickAsync();
    await Assertions.Expect(page.Locator("#sellerSubmitReviewModal")).ToBeHiddenAsync();
}
page.Request -= TrackNewSellerSubmission;
await Assertions.Expect(page).ToHaveURLAsync(ownerProfilePath);
Require(newSellerSubmissionPosts.Count == 0,
    "new-seller step navigation and confirmation cancel post no final submission");
Require(await page.Locator(".seller-operation-notices").CountAsync() == 0,
    "new-seller confirmation cancel does not submit or create a profile");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "accepted" });
await page.GotoAsync(managePath);
Require(await page.Locator("a[href='/Seller/SellerPersonalInfo/ListOfPersonalInfo']").CountAsync() >= 1,
    "owner management page keeps the profile view/edit action");
Require(await page.Locator("a[href='/Seller/SellerPersonalInfo/MarketChargeInformation']").CountAsync() >= 1,
    "owner management page keeps the charge information action");
await page.GotoAsync(ownerProfilePath);
await Assertions.Expect(page.Locator("[data-wizard-submit]")).ToHaveCountAsync(0);
await Assertions.Expect(page.Locator(".seller-wizard-note")).ToContainTextAsync("فعال نیست");
var normalSave = page.Locator(".seller-profile-save");
await Assertions.Expect(normalSave).ToBeVisibleAsync();
await Assertions.Expect(normalSave).ToHaveTextAsync("ذخیرهٔ تغییرات");
var normalSaveDialog = page.Locator("#sellerSaveChangesModal");
var ordinaryPosts = 0;
void CountOrdinaryPosts(object? sender, Microsoft.Playwright.IRequest request)
{
    if (request.Method == "POST" && request.Url.Contains("UpdateSellerPersonlInfo", StringComparison.OrdinalIgnoreCase))
        ordinaryPosts++;
}
page.Request += CountOrdinaryPosts;
foreach (var step in new[] { "info", "links", "samples" })
{
    await page.Locator($"[data-wizard-target='{step}']").ClickAsync();
    await Assertions.Expect(normalSave).ToBeVisibleAsync();
    await normalSave.ClickAsync();
    await Assertions.Expect(normalSaveDialog).ToBeVisibleAsync();
    await normalSaveDialog.GetByRole(AriaRole.Button, new() { Name = "انصراف" }).ClickAsync();
    await Assertions.Expect(normalSaveDialog).ToBeHiddenAsync();
}
Require(ordinaryPosts == 0, "ordinary save cancel never sends a profile POST");
await normalSave.ClickAsync();
await normalSaveDialog.GetByRole(AriaRole.Button, new() { Name = "تأیید و ذخیره" }).ClickAsync();
await Assertions.Expect(page.Locator(".seller-operation-notices")).ToContainTextAsync("تغییرات اطلاعات فروشگاه ذخیره شد");
Require(ordinaryPosts == 1, "confirmed ordinary save sends exactly one profile POST");
page.Request -= CountOrdinaryPosts;
Require(!(await page.Locator(".seller-operation-notices").InnerHTMLAsync()).Contains("پرونده برای بررسی"),
    "normal save for an active/approved store does not send final review submission");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "accepted" });
var chargeInfoResponse = await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/MarketChargeInformation").AbsoluteUri);
Require(chargeInfoResponse?.Status == 200, "charge information route renders without starting payment");
await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "پرداخت و فعال‌سازی" })).ToBeVisibleAsync();
await Assertions.Expect(page.GetByText("۳۰ روز", new() { Exact = true })).ToBeVisibleAsync();
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "accepted-free" });
await page.ReloadAsync();
await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "فعال‌سازی رایگان" })).ToBeVisibleAsync();
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "accepted-not-eligible" });
await page.ReloadAsync();
await Assertions.Expect(page.Locator("form[action$='/BankPay']")).ToHaveCountAsync(0);
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "accepted" });
Require(page.Url.EndsWith("/Seller/SellerPersonalInfo/MarketChargeInformation", StringComparison.OrdinalIgnoreCase),
    "charge information navigation stays on the information page");

await page.SetViewportSizeAsync(360, 800);
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
var mobileSummary = page.Locator(".seller-status-summary");
var mobileSummaryAction = mobileSummary.Locator(".seller-status-summary-action");
await Assertions.Expect(mobileSummaryAction).ToBeVisibleAsync();
var mobileActionBox = await mobileSummaryAction.BoundingBoxAsync();
Require(mobileActionBox is { Height: >= 44, Width: <= 360 }, "status action is touch-sized and fits 360px without opening the menu");
Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), "status summary has no horizontal overflow at 360px");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "employee" });
var employeeManage = await page.GotoAsync(managePath);
Require(employeeManage?.Status == 200, "employee retains base access to the store management page");
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveCountAsync(0);
await Assertions.Expect(page.Locator(".seller-profile-completion")).ToHaveCountAsync(0);
await Assertions.Expect(page.Locator(".seller-empty")).ToContainTextAsync("مخصوص مالک فروشگاه");
foreach (var ownerHref in new[]
{
    "/Seller/SellerPersonalInfo/ManagePersonalInfoLink",
    "/Seller/SellerPersonalInfo/ListOfPersonalInfo",
    "/Seller/SellerPersonalInfo/MarketChargeInformation",
    "/Seller/SellerPersonalInfo/EditAndCreateVideos",
    "/Seller/SellerChequeInfo/AddOrEditSellerChequeInfo"
})
    await Assertions.Expect(page.Locator($"a[href='{ownerHref}']")).ToHaveCountAsync(0);
Require(!(await page.ContentAsync()).Contains("اصلاح کنید"), "employee response does not contain the owner rejection reason");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "employee-rejected" });
var employeeRejectedDashboard = await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
Require(employeeRejectedDashboard?.Status == 200, "employee dashboard remains available with a rejected owner store");
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveCountAsync(0);
await Assertions.Expect(headerStoreStatus).ToHaveCountAsync(0);
Require(!(await page.ContentAsync()).Contains("نیاز به اصلاح"), "employee dashboard does not expose the owner review state");
var employeeRejectedManage = await page.GotoAsync(managePath);
Require(employeeRejectedManage?.Status == 200, "employee retains base store management access for a rejected owner store");
await Assertions.Expect(page.Locator(".seller-status-summary")).ToHaveCountAsync(0);
Require(!(await page.ContentAsync()).Contains("اصلاح کنید"), "employee management page does not expose the owner rejection reason");
Require(await page.Locator("a[href='/Seller/SellerPersonalInfo/ManagePersonalInfoLink']").CountAsync() == 0,
    "employee management page does not expose owner edit actions");

await page.SetViewportSizeAsync(320, 720);
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" });
await page.GotoAsync(new Uri(baseUrl, "/__seller-flash").AbsoluteUri);
var notices = page.Locator(".seller-notices .seller-notice");
var bell = page.Locator("#seller-notifications-button");
await Assertions.Expect(page.Locator(".seller-dashboard-hero")).ToHaveCountAsync(0);
await Assertions.Expect(page.Locator(".page-header.position-relative")).ToHaveCountAsync(0);
Require(await page.Locator("main > .seller-dashboard > :first-child").GetAttributeAsync("class") == "seller-page-heading",
    "the page title is the first dashboard content");
Require(await page.Locator(".seller-breadcrumb").CountAsync() == 0, "seller pages do not render redundant breadcrumbs");
Require((await notices.EvaluateAllAsync<string[]>("cards => cards.map(card => card.dataset.level)"))
    .SequenceEqual(["warning"]), "operation messages do not become account notices");
var operationNotices = page.Locator(".seller-operation-notices");
await Assertions.Expect(operationNotices).ToContainTextAsync("Fixture <b>error</b>");
await Assertions.Expect(operationNotices.Locator("b")).ToHaveCountAsync(0);
await Assertions.Expect(operationNotices).ToContainTextAsync("Fixture success");
await page.WaitForTimeoutAsync(2000);
await Assertions.Expect(operationNotices).ToBeVisibleAsync();
var operationNoticeBox = await operationNotices.BoundingBoxAsync();
var mobileNavigationBox = await page.Locator(".seller-navigation").BoundingBoxAsync();
Require(operationNoticeBox is { Y: >= 0 } && mobileNavigationBox is not null && operationNoticeBox.Y + operationNoticeBox.Height <= mobileNavigationBox.Y,
    "operation notices remain above the fixed mobile navigation");
await Assertions.Expect(operationNotices).ToHaveCountAsync(0, new() { Timeout = 5000 });
await Assertions.Expect(notices.First.Locator("h3")).ToHaveCSSAsync("font-weight", "700");
await Assertions.Expect(notices.First.Locator("p")).ToHaveCSSAsync("font-size", "15px");
Require((await notices.EvaluateAllAsync<string[]>("cards => cards.map(card => getComputedStyle(card).backgroundColor)"))
    .Distinct().Count() == 1, "the account notice has its severity color");
Require(await notices.EvaluateAllAsync<bool>("""
    cards => {
        const luminance = rgb => rgb.match(/\d+/g).map(channel => Number(channel) / 255)
            .map(channel => channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4)
            .reduce((value, channel, index) => value + channel * [0.2126, 0.7152, 0.0722][index], 0);
        const gradients = cards.map(card => getComputedStyle(card).backgroundImage);
        return new Set(gradients).size === cards.length && cards.every((card, index) => {
            const stops = gradients[index].match(/rgb\([^)]+\)/g);
            if (!stops?.length) return false;
            const text = luminance(getComputedStyle(card.querySelector('p')).color);
            const backgrounds = [getComputedStyle(card).backgroundColor, ...stops];
            return backgrounds.every(color => {
                const surface = luminance(color);
                return (Math.max(text, surface) + 0.05) / (Math.min(text, surface) + 0.05) >= 4.5;
            });
        });
    }
    """), "each severity has a distinct gradient and readable body copy at its lightest stop");
await Assertions.Expect(bell.Locator(".seller-notification-count")).ToHaveTextAsync("1");
await bell.FocusAsync();
await page.Keyboard.PressAsync("Enter");
await Assertions.Expect(bell).ToHaveAttributeAsync("aria-expanded", "true");
var bellMenu = page.Locator(".seller-notification-list");
await Assertions.Expect(bellMenu.GetByRole(AriaRole.Link)).ToHaveCountAsync(1);
var bellBox = await bellMenu.BoundingBoxAsync();
Require(bellBox is { X: >= 0 } && bellBox.X + bellBox.Width <= 320, "notification menu fits narrow viewport");
await bellMenu.GetByRole(AriaRole.Link).First.TapAsync();
Require(new Uri(page.Url).Fragment == "#seller-notice-0", "notification menu links to the matching card");
await page.ReloadAsync();
await Assertions.Expect(notices).ToHaveCountAsync(1);

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "clear" });
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(page.Locator(".seller-dashboard-hero")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-notices .seller-notice")).ToHaveCountAsync(0);
Require(await page.EvaluateAsync<bool>("""
    () => {
        const title = getComputedStyle(document.querySelector('.seller-page-title'));
        const section = getComputedStyle(document.querySelector('.seller-dashboard h2'));
        return parseFloat(title.fontSize) > parseFloat(section.fontSize) && title.fontWeight === '700';
    }
    """), "page title leads the dashboard typography");
var heroArt = page.Locator(".seller-dashboard-hero-art");
await Assertions.Expect(heroArt).ToBeVisibleAsync();
Require(await heroArt.EvaluateAsync<bool>("image => image.complete && image.naturalWidth > 0 && new URL(image.src).pathname.endsWith('/seller-dashboard-window.svg')"),
    "dashboard welcome card loads its window illustration");
await page.SetViewportSizeAsync(1024, 720);
var content = page.Locator("main");
var contentBefore = await content.BoundingBoxAsync();
await more.ClickAsync();
await Assertions.Expect(moreItems).ToBeVisibleAsync();
var contentAfter = await content.BoundingBoxAsync();
Require(contentBefore != null && contentAfter != null && contentAfter.Y > contentBefore.Y,
    "expanded desktop navigation makes space above page content");
await more.ClickAsync();
await page.SetViewportSizeAsync(320, 720);
await Assertions.Expect(notices).ToHaveCountAsync(0);
await bell.ClickAsync();
await Assertions.Expect(bellMenu).ToHaveTextAsync("فعلاً اعلانی برای نمایش وجود ندارد.");

await page.GotoAsync(new Uri(baseUrl, "/Seller?OrderFinalization=true").AbsoluteUri);
await Assertions.Expect(notices).ToHaveCountAsync(0);
Require(await page.EvaluateAsync<bool>("async () => (await fetch('/Seller/ShopOrder/OrderFinalization?orderId=1')).ok"),
    "order confirmation endpoint responds with fixture success");
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(notices).ToHaveCountAsync(0);
await Assertions.Expect(operationNotices).ToContainTextAsync("سفارش با موفقیت تأیید شد");
await page.ReloadAsync();
await Assertions.Expect(notices).ToHaveCountAsync(0);


var profilePath = new Uri(baseUrl, "/Seller/SellerPersonalInfo/ListOfPersonalInfo").AbsoluteUri;
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "rejected" });
Require((await page.GotoAsync(profilePath))?.Status == 200, "owner can open the rejected profile");
await Assertions.Expect(page.Locator("#CompanyName")).ToBeEditableAsync();
await Assertions.Expect(page.Locator(".seller-profile input[type=file]")).ToHaveCountAsync(3);
Require(await page.Locator(".seller-profile .seller-field-requirement.is-required").CountAsync() >= 8,
    "edit form marks required text fields");
Require(await page.Locator(".seller-profile .seller-field-requirement.is-optional").CountAsync() >= 4,
    "edit form marks optional document replacements and seller type");
await Assertions.Expect(page.Locator("#ImageOfNationalCode")).ToBeVisibleAsync();
var workSampleRow = page.Locator(".seller-work-sample-row");
var sellerLinkRow = page.Locator(".seller-link-row");
await page.Locator("[data-wizard-target='samples']").ClickAsync();
await Assertions.Expect(workSampleRow).ToHaveCountAsync(1);
await Assertions.Expect(workSampleRow).ToContainTextAsync("پنجرهٔ دوجدارهٔ نمونه");
await Assertions.Expect(page.Locator(".seller-sample-placeholder")).ToBeVisibleAsync();
await page.Locator("[data-wizard-target='links']").ClickAsync();
await Assertions.Expect(sellerLinkRow).ToContainTextAsync("وب‌سایت فروشگاه");
await Assertions.Expect(sellerLinkRow).ToContainTextAsync("https://example.test");
await Assertions.Expect(page.Locator(".seller-related-add")).ToHaveCountAsync(2);
await Assertions.Expect(page.Locator(".seller-table-delete")).ToHaveCountAsync(2);
var openWorkSample = page.Locator("[data-wizard-step='samples'] .seller-related-add");
await page.Locator("[data-wizard-target='samples']").ClickAsync();
await openWorkSample.PressAsync("Enter");
await Assertions.Expect(page.Locator("#NormalModal")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("#NormalModalTitle")).ToHaveTextAsync("افزودن نمونه‌کار");
await Assertions.Expect(page.Locator("#PersonalWorkSampleForm")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("#WorkSampleTitle")).ToBeEditableAsync();
await Assertions.Expect(page.Locator("#image")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("#PersonalWorkSampleForm input[name=__RequestVerificationToken]")).ToHaveCountAsync(1);
await Assertions.Expect(page.Locator("#WorkSampleTitle")).ToBeFocusedAsync();
await page.Keyboard.PressAsync("Escape");
await Assertions.Expect(page.Locator("#NormalModal")).ToBeHiddenAsync();
await Assertions.Expect(openWorkSample).ToBeFocusedAsync();
await page.Locator("[data-wizard-target='info']").ClickAsync();
var standaloneSamplePage = await page.APIRequest.GetAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/AddWorkSample").AbsoluteUri);
Require(standaloneSamplePage.Status == 404, "work sample creation has no standalone page");
var profileNotice = page.Locator("main .seller-notices");
Require(await profileNotice.CountAsync() > 0, "profile fixture includes an account notice");
if (await profileNotice.CountAsync() > 0)
{
    var noticeBox = await profileNotice.BoundingBoxAsync();
    var profileFormBox = await page.Locator("form.seller-profile-card").BoundingBoxAsync();
    Require(noticeBox is not null && profileFormBox is not null && profileFormBox.Y - (noticeBox.Y + noticeBox.Height) >= 24,
        "seller profile notice has 24px separation from the form");
}
foreach (var width in new[] { 320, 390, 1440 })
{
    await page.SetViewportSizeAsync(width, 720);
    Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), $"seller profile fits {width}px");
    var expectedRowDisplay = width <= 640 ? "grid" : "table-row";
    Require(await workSampleRow.EvaluateAsync<string>("row => getComputedStyle(row).display") == expectedRowDisplay, $"sample table responsive layout at {width}px");
    Require(await sellerLinkRow.EvaluateAsync<string>("row => getComputedStyle(row).display") == expectedRowDisplay, $"link table responsive layout at {width}px");
}

await page.Locator("#CompanyName").FillAsync("نام آزمایشی");
await page.Locator("#CityId").SelectOptionAsync("");
await page.EvaluateAsync("document.getElementById('SubmitForReview').value='true'; document.querySelector('form.seller-profile-card').submit()");
await Assertions.Expect(page.Locator("[data-valmsg-for=CityId]")).ToContainTextAsync("شهر");
await Assertions.Expect(page.Locator("[data-wizard-step='info']")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator("[data-wizard-target='info']")).ToHaveAttributeAsync("aria-current", "step");
await Assertions.Expect(page.Locator("#CompanyName")).ToHaveValueAsync("نام آزمایشی");
await page.Locator("#CityId").SelectOptionAsync("3");
await page.EvaluateAsync("document.getElementById('SubmitForReview').value='true'; document.querySelector('form.seller-profile-card').submit()");
await page.WaitForURLAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(operationNotices).ToContainTextAsync("پرونده برای بررسی پشتیبانی ارسال شد");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "employee" });
Require((await page.APIRequest.GetAsync(profilePath, new() { Headers = new Dictionary<string, string> { ["X-Seller-Fixture"] = "employee" } })).Status == 403, "employee cannot open the owner profile");
var updatePath = new Uri(baseUrl, "/Seller/SellerPersonalInfo/UpdateSellerPersonlInfo").AbsoluteUri;
Require((await page.APIRequest.PostAsync(updatePath)).Status == 400, "profile POST requires an antiforgery token");
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "invalid-profile-image" });
await page.GotoAsync(profilePath);
await page.Locator("#ImageCompanyLogo").SetInputFilesAsync(new FilePayload
{
    Name = "invalid.png",
    MimeType = "image/png",
    Buffer = System.Text.Encoding.UTF8.GetBytes("not an image")
});
await page.Locator("#ImageOfNationalCode").SetInputFilesAsync(goodPhoto);
await page.Locator("[data-wizard-save]").ClickAsync();
await page.Locator("#sellerSaveChangesConfirm").ClickAsync();
await Assertions.Expect(page.Locator("[role=alert].validation-summary-errors")).ToContainTextAsync("تصویر معتبر نیست");

Require(await page.Locator("#ImageOfNationalCode").EvaluateAsync<int>("input => input.files.length") == 1, "wizard retains selected valid photo after server error");
Require(await page.Locator("#ImageCompanyLogo").EvaluateAsync<int>("input => input.files.length") == 1, "wizard retains invalid photo for replacement");
await Assertions.Expect(page).ToHaveURLAsync(profilePath);

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "needs-completion" });
await page.GotoAsync(new Uri(baseUrl, "/Seller").AbsoluteUri);
await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync("ذخیره شد");
await page.GotoAsync(new Uri(baseUrl, "/Seller/ShopOrder/ManageOrderPage").AbsoluteUri);
await Assertions.Expect(headerStoreStatus.Locator(".seller-store-status-label")).ToHaveTextAsync("ناقص");
Require(TestCounters.SaveSubmissions == 0, "view-only navigation does not queue store review");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "active-edit" });
var reviewTransitionBaseline = TestCounters.SaveSubmissions;
await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerPersonalInfo/EditAndCreateVideos").AbsoluteUri);
await page.Locator("#Title").FillAsync("ویدیوی معرفی جدید");
await page.Locator("form button[type=submit]").ClickAsync();
Require(TestCounters.SaveSubmissions == reviewTransitionBaseline + 1, "seller video form submits once to its atomic service");

await page.GotoAsync(new Uri(baseUrl, "/Seller/SellerChequeInfo/AddOrEditSellerChequeInfo").AbsoluteUri);
await page.Locator("#SellerMaximumDays").FillAsync("300");
await page.Locator("#CountOfCheque").FillAsync("3");
await page.Locator("form button[type=submit]").ClickAsync();
Require(TestCounters.SaveSubmissions == reviewTransitionBaseline + 2, "received-cheque form submits once to its atomic command");

// Shared seller panel components on legacy list screens.
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" });
foreach (var route in new[] { "/Seller/User/Index", "/Seller/Contarct/ListOfContracts", "/Seller/Ticket/FilterTickets" })
{
    var listResponse = await page.GotoAsync(new Uri(baseUrl, route).AbsoluteUri);
    Require(listResponse?.Status == 200, $"{route} renders with the shared seller panel");
    Require(await page.Locator(".seller-page-title").CountAsync() == 1, $"{route} renders one page title");
    Require(await page.Locator("table.seller-table tbody tr").CountAsync() >= 1, $"{route} renders fixture rows");
    Require(await page.Locator("table.seller-table tbody tr td[data-label]").CountAsync() >= 1, $"{route} labels table cells");
    Require(await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(sheet => (sheet.href || '').includes('/css/seller-panel.css'))"),
        $"{route} loads the seller panel stylesheet");
    foreach (var width in new[] { 360, 768, 1440 })
    {
        await page.SetViewportSizeAsync(width, 800);
        Require(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), $"{route} has no horizontal overflow at {width}px");
    }

    await page.SetViewportSizeAsync(360, 800);
    Require(await page.Locator("table.seller-table tbody tr").First.EvaluateAsync<string>("row => getComputedStyle(row).display") == "block",
        $"{route} turns table rows into cards at 360px");
    var actions = page.Locator("table.seller-table .seller-row-actions > *");
    if (await actions.CountAsync() > 0)
    {
        var actionBox = await actions.First.BoundingBoxAsync();
        Require(actionBox is { Height: >= 44, Width: >= 44 }, $"{route} keeps list actions touch-sized at 360px");
    }
}

// ACC-01: exercise the actual MVC action, antiforgery form and renewal redirect.
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "inactive" });
await page.GotoAsync(new Uri(baseUrl, "/Seller/Contarct/ListOfContracts").AbsoluteUri);
await page.Locator("form[action*='AcceptRequest'] button").ClickAsync();
Require(page.Url.EndsWith("/Seller/SellerPersonalInfo/MarketChargeInformation", StringComparison.OrdinalIgnoreCase),
    "expired contract acceptance redirects to renewal");
await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" });
await page.GotoAsync(new Uri(baseUrl, "/Seller/Contarct/ListOfContracts").AbsoluteUri);
await page.Locator("form[action*='AcceptRequest'] button").ClickAsync();
Require(page.Url.EndsWith("/Seller/Contarct/ListOfContracts", StringComparison.OrdinalIgnoreCase),
    "active contract acceptance returns to list");

await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "empty" });
Require((await page.GotoAsync(new Uri(baseUrl, "/Seller/Ticket/FilterTickets").AbsoluteUri))?.Status == 200, "empty ticket list renders");
await Assertions.Expect(page.Locator(".seller-empty")).ToBeVisibleAsync();
await Assertions.Expect(page.Locator(".seller-empty")).ToContainTextAsync("موردی برای نمایش وجود ندارد");

var screenshotDir = Environment.GetEnvironmentVariable("SELLER_CHECK_SCREENSHOTS");
if (!string.IsNullOrWhiteSpace(screenshotDir))
{
    Directory.CreateDirectory(screenshotDir);
    await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Seller-Fixture"] = "master" });
    var captures = new (string Route, string Name)[]
    {
        ("/Seller", "dashboard"),
        ("/Seller/SellerPersonalInfo/PageOfManageSellerInformation", "store-management"),
        ("/Seller/SellerPersonalInfo/ListOfPersonalInfo", "store-profile"),
        ("/Seller/User/Index", "employees"),
        ("/Seller/Contarct/ListOfContracts", "contracts"),
        ("/Seller/Ticket/FilterTickets", "tickets")
    };
    foreach (var capture in captures)
    {
        await page.GotoAsync(new Uri(baseUrl, capture.Route).AbsoluteUri);
        foreach (var width in new[] { 360, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(screenshotDir, $"{capture.Name}-{width}.png"),
                FullPage = true
            });
        }
    }
    Console.WriteLine("Screenshots: " + Path.GetFullPath(screenshotDir));
}

Console.WriteLine("PASS: seller dashboard/UI checks, responsive profile, store-state transitions and shared seller panel list components.");

static SellerStatusSummary FixtureSummary(string fixture)
{
    var now = DateTime.Now;
    var active = new StoreProfileProgress(true, true, true, MarketPersonalsInfoState.ActiveMarketAccount);
    var future = now.AddDays(10);
    var past = now.AddDays(-1);
    return fixture switch
    {
        "pending" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
            new(false, false, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller), null, null, false, false, now),
        "setup-links" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
            new(true, false, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller), null, null, false, false, now),
        "setup-sample" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
            new(true, true, false, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller), null, null, false, false, now),
        "needs-completion" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
            new(true, true, true, MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller), null, null, false, false, now),
        "review" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
            new(true, true, true, MarketPersonalsInfoState.WaitingForConfirmPersonalInformations), null, null, false, false, now, now.AddMinutes(-5)),
        "rejected" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.Rejected,
            new(true, true, true, MarketPersonalsInfoState.Rejected), "اصلاح کنید", null, false, false, now),
        "accepted" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.AcceptedPersonalInformation,
            new(true, true, true, MarketPersonalsInfoState.AcceptedPersonalInformation), null, null, true, false, now),
        "accepted-not-eligible" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.AcceptedPersonalInformation,
            new(true, true, true, MarketPersonalsInfoState.AcceptedPersonalInformation), null, null, false, false, now),
        "inactive" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.DisAcctiveMarketAccount,
            new(true, true, true, MarketPersonalsInfoState.DisAcctiveMarketAccount), null, past, false, true, now),
        "inactive-no-renewal" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.DisAcctiveMarketAccount,
            new(true, true, true, MarketPersonalsInfoState.DisAcctiveMarketAccount), null, past, false, false, now),
        "expired-active" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.ActiveMarketAccount,
            active, null, past, false, true, now),
        "active-no-end" => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.ActiveMarketAccount, active, null, null, false, false, now),
        "unknown" => SellerStatusSummaryFactory.Create(true, null, null, null, null, false, false, now),
        _ => SellerStatusSummaryFactory.Create(true, MarketPersonalsInfoState.ActiveMarketAccount, active, null, future, false, false, now)
    };
}

static void Require(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException("Failed: " + description);
}

public class FixtureService : DispatchProxy
{
    private Func<string, object?[]?, object> _respond = null!;

    public static T Create<T>(Func<string, object> respond) where T : class
        => Create<T>((name, _) => respond(name));

    public static T Create<T>(Func<string, object?[]?, object> respond) where T : class
    {
        var proxy = Create<T, FixtureService>();
        ((FixtureService)(object)proxy)._respond = respond;
        return proxy;
    }

    protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
        => _respond(targetMethod!.Name, args);
}

public static class TestCounters
{
    public static int SaveSubmissions;
    public static int ChargeChecks;

    public static Task<bool> RecordSaveSubmission()
    {
        Interlocked.Increment(ref SaveSubmissions);
        return Task.FromResult(true);
    }

    public static Task<bool> RecordChargeCheck()
    {
        Interlocked.Increment(ref ChargeChecks);
        return Task.FromResult(true);
    }

    public static Task RecordReviewTransition()
    {
        Interlocked.Increment(ref SaveSubmissions);
        return Task.CompletedTask;
    }
}

public class FixtureAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.ContainsKey("X-Seller-Fixture"))
            return Task.FromResult(AuthenticateResult.NoResult());

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1")], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
