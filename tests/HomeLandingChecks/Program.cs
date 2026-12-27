using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Window.Web.Controllers;
var home = new HomeController(null!, null!, null!, null!, null!, null!, null!);
var result = (ViewResult)await home.Index(CancellationToken.None);
if (result.Model != null || result.ViewName != null) throw new Exception("Root must select standalone Index without a catalog model.");
var root = Directory.GetCurrentDirectory();
var page = File.ReadAllText(Path.Combine(root, "Window.Web/Views/Home/Index.cshtml"));
if (!page.Contains("Layout = null") || !page.Contains("مرجع قیمت گذاری درب و پنجره در ایران") || !page.Contains("asp-action=\"ShopLanding\"")) throw new Exception("Landing content or shop link missing.");
if (Regex.Matches(page, "<span class=\"landing-card-image\"><img ").Count != 4)
    throw new Exception("Home must contain exactly four image cards.");
if (!page.Contains("asp-controller=\"InquiryProduct\" asp-action=\"InquiryStep1\""))
    throw new Exception("Inquiry card destination missing.");
var sellerCard = page.IndexOf("asp-controller=\"Identity\" asp-action=\"Login\"", StringComparison.Ordinal);
var assistantCard = page.IndexOf("landing-card landing-card-disabled", StringComparison.Ordinal);
if (sellerCard < 0 || assistantCard <= sellerCard || !page[sellerCard..assistantCard].Contains("ورود به پنل فروشندگان"))
    throw new Exception("Seller sign-in must link to Login and precede the disabled assistant.");
var assistant = Regex.Match(page, "<div class=\"landing-card landing-card-disabled\".*?</div>", RegexOptions.Singleline).Value;
if (!assistant.Contains("aria-disabled=\"true\"") || !assistant.Contains("دستیار هوشمند پنجره یاب") || assistant.Contains("<a ") || !page.Contains("filter: grayscale(1)"))
    throw new Exception("Assistant must be labeled, grayscale and noninteractive.");
if (page.Contains("fara-zaman.ir") || page.Contains("TermsConditions"))
    throw new Exception("Removed footer links must not appear on the landing.");
foreach (Match asset in Regex.Matches(page, "(?:src|href)=\"(/Landing/[^\"]+)\""))
    if (!File.Exists(Path.Combine(root, "Window.Web/wwwroot", asset.Groups[1].Value.TrimStart('/')))) throw new Exception("Missing asset: " + asset.Groups[1].Value);
if (!page.Contains("<partial name=\"_SiteFavicon\" />") || page.Contains("/admin/img/favicon.png"))
    throw new Exception("Home must use the shared site favicon.");
var favicon = File.ReadAllText(Path.Combine(root, "Window.Web/Views/Shared/_SiteFavicon.cshtml"));
var faviconPath = Regex.Match(favicon, "href=\"~/([^\"]+)\"").Groups[1].Value;
if (string.IsNullOrWhiteSpace(faviconPath) || !File.Exists(Path.Combine(root, "Window.Web/wwwroot", faviconPath)))
    throw new Exception("The shared favicon must point to an existing asset.");
var shop = File.ReadAllText(Path.Combine(root, "Window.Web/Views/Shop/ShopLanding.cshtml"));
foreach (var name in new[] { "_LastestProducts", "_LastestSellers", "_PopularBrands" })
    if (!shop.Contains($"~/Views/Home/{name}.cshtml") || !File.Exists(Path.Combine(root, $"Window.Web/Views/Home/{name}.cshtml"))) throw new Exception("Shop partial missing: " + name);
Console.WriteLine("PASS: database-free home action, historical content, four cards and disabled assistant, Landing assets and shop partial paths.");

// The old relative Apple touch icon was missing, and some MVC document heads
// omitted icon references or selected other images. Centralize all entry points.
string Source(string file) => File.ReadAllText(Path.Combine(root, "Window.Web", file));
void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var headerCoverage = new Dictionary<string, string>
{
    ["Views/Home/Index.cshtml"] = "_SiteFavicon",
    ["Views/Home/Test.cshtml"] = "_SiteFavicon",
    ["Views/Shared/_NewHeaderReferences.cshtml"] = "_SiteFavicon",
    ["Views/Shared/_SiteLayout.cshtml"] = "_NewHeaderReferences",
    ["Views/InquiryProduct/_InquiryLayout.cshtml"] = "_NewHeaderReferences",
    ["Views/Shared/_ShopLayout.cshtml"] = "_SiteFavicon",
    ["Views/Shared/Identity/_AccountLayout.cshtml"] = "_SiteFavicon",
    ["Views/Shared/Identity/_IdentityLayout.cshtml"] = "_SiteFavicon",
    ["Views/Order/ShowFactor.cshtml"] = "_SiteFavicon",
    ["Areas/Admin/Views/Shared/_AdminHeaderReferences.cshtml"] = "_SiteFavicon",
    ["Areas/Admin/Views/Shared/_AdminLayout.cshtml"] = "_AdminHeaderReferences",
    ["Areas/Seller/Views/Shared/_SellerHeaderReferences.cshtml"] = "_SiteFavicon",
    ["Areas/Seller/Views/Shared/_SellerLayout.cshtml"] = "_SellerHeaderReferences",
    ["Areas/Seller/Views/Shared/_IdentityLayout.cshtml"] = "_SiteFavicon",
    ["Areas/UserPanel/Views/Shared/_UserPanelHeaderReferences.cshtml"] = "_SiteFavicon",
    ["Areas/UserPanel/Views/Shared/_UserPanelLayout.cshtml"] = "_UserPanelHeaderReferences"
};
foreach (var entry in headerCoverage)
{
    var html = Source(entry.Key);
    Require(Regex.IsMatch(html, $"<partial name=\"(?:~/Views/Shared/)?{entry.Value}(?:\\.cshtml)?\""),
        $"Missing shared branding head in {entry.Key}.");
    Require(!Regex.IsMatch(html, "rel=\"(?:apple-touch-icon|manifest|(?:shortcut )?icon)\""),
        $"Duplicate or divergent branding reference in {entry.Key}.");
}

var wwwroot = Path.Combine(root, "Window.Web", "wwwroot");
void CheckPng(string path, int size)
{
    byte[] data = File.ReadAllBytes(Path.Combine(wwwroot, path));
    Require(data.Length > 29 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        $"Invalid PNG: {path}");
    Require(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4)) == size &&
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4)) == size,
        $"Incorrect icon dimensions: {path}");
    Require(data[25] == 2, $"Expected opaque RGB icon: {path}");
}
Require(favicon.Contains("rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"~/apple-touch-icon.png\" asp-append-version=\"true\""),
    "Missing explicit root-level Apple touch icon.");
Require(favicon.Contains("rel=\"manifest\" href=\"~/Site/Manifest/manifest.json\" asp-append-version=\"true\""),
    "Manifest reference must be root-relative and versioned.");
CheckPng("apple-touch-icon.png", 180);
CheckPng("apple-touch-icon-precomposed.png", 180);
CheckPng("favicon-16x16.png", 16);
CheckPng("favicon-32x32.png", 32);
var ico = File.ReadAllBytes(Path.Combine(wwwroot, "favicon.ico"));
Require(ico.Length >= 70 && BitConverter.ToUInt16(ico, 0) == 0 &&
    BitConverter.ToUInt16(ico, 2) == 1 && BitConverter.ToUInt16(ico, 4) == 4, "Invalid multi-size ICO.");
for (var index = 0; index < 4; index++)
{
    int offset = 6 + index * 16;
    int dimension = new[] { 16, 32, 48, 64 }[index];
    Require(ico[offset] == dimension && ico[offset + 1] == dimension, "ICO icon size missing.");
    uint length = BitConverter.ToUInt32(ico, offset + 8);
    uint dataOffset = BitConverter.ToUInt32(ico, offset + 12);
    Require(dataOffset + length <= ico.Length && length > 24, "ICO image data bounds.");
}
using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(wwwroot, "Site/Manifest/manifest.json")));
var manifest = document.RootElement;
Require(manifest.GetProperty("start_url").GetString() == "/?utm_source=homescreen", "PWA launch URL must remain unchanged.");
Require(manifest.GetProperty("display").GetString() == "standalone", "PWA display mode must remain standalone.");
var icons = manifest.GetProperty("icons").EnumerateArray().ToArray();
foreach (var icon in icons)
{
    string url = icon.GetProperty("src").GetString()!;
    string name = url.Split('?')[0];
    Require(url.Contains("?v=") && File.Exists(Path.Combine(wwwroot, "Site/Manifest", name)), "Missing or unversioned manifest icon: " + name);
    if (icon.GetProperty("type").GetString() == "image/png")
        CheckPng("Site/Manifest/" + name, int.Parse(icon.GetProperty("sizes").GetString()!.Split('x')[0]));
}
foreach (var pair in new[] { ("192x192", "any"), ("512x512", "any"), ("1024x1024", "any"), ("512x512", "maskable"), ("1024x1024", "maskable") })
    Require(icons.Any(icon => icon.GetProperty("sizes").GetString() == pair.Item1 &&
        icon.GetProperty("purpose").GetString() == pair.Item2 && icon.GetProperty("type").GetString() == "image/png"),
        $"Missing manifest icon: {pair.Item1} {pair.Item2}.");
Console.WriteLine("PASS: shared branding heads, root-level Apple icons, multi-size ICO, opaque PWA icons and versioned manifest URLs.");
