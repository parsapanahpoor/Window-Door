using Microsoft.AspNetCore.Mvc;
using Window.Application.Extensions;
using Window.Application.Security;
using Window.Application.Services.Interfaces;

namespace Window.Web.Areas.Seller.Controllers;

public sealed class SellerDocumentController(ISellerService sellerService) : SellerBaseController
{
    [HttpGet("Seller/SellerDocument/Read/{kind}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Read(string kind)
    {
        var userId = User.GetUserId();
        if (!await sellerService.IsSellerMaster(userId)) return Forbid();
        var profile = await sellerService.FillOwnerPersonalInfoViewModel(userId);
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
