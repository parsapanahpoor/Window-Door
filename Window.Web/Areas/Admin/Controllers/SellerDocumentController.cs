using Microsoft.AspNetCore.Mvc;
using Window.Application.Security;
using Window.Application.Services.Interfaces;

namespace Window.Web.Areas.Admin.Controllers;

[PermissionChecker("ManageSellersInfo")]
public sealed class SellerDocumentController(ISellerService sellerService) : AdminBaseController
{
    [HttpGet("Admin/SellerDocument/Read/{marketId}/{kind}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Read(ulong marketId, string kind)
    {
        var market = await sellerService.GetMarketByMarketId(marketId);
        if (market is null) return NotFound();
        var profile = await sellerService.FillListOfPersonalInfoViewModel(market.UserId);
        if (profile is null) return NotFound();

        var name = kind switch
        {
            "national-card" => profile.PhotoOfNationalCode,
            "business-license" => profile.PhotoOfBusinessLicense,
            _ => null
        };
        if (!SellerPrivateDocument.TryGetReadPath(name, out var path, out var mime) || !System.IO.File.Exists(path))
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, mime);
    }
}
