using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Window.Web.Controllers;

/// <summary>Public Digital Asset Links statement for the existing Android TWA.</summary>
public sealed class AndroidAssetLinksController : ControllerBase
{
    // Public certificate fingerprint extracted from the archived signed Android APK.
    // The signing private key and passwords must never be stored in this repository.
    private const string SigningCertificateSha256 =
        "17:06:4A:14:AE:31:3D:71:97:54:18:52:87:97:D2:31:74:7C:31:75:1E:0E:76:DB:87:AD:C6:24:8D:DA:7F:C8";

    [AllowAnonymous]
    [HttpGet("/.well-known/assetlinks.json")]
    public IActionResult GetAssetLinks()
    {
        return new JsonResult(new object[]
        {
            new
            {
                relation = new[] { "delegate_permission/common.handle_all_urls" },
                target = new
                {
                    @namespace = "android_app",
                    package_name = "ir.panjerehyab.twa",
                    sha256_cert_fingerprints = new[] { SigningCertificateSha256 }
                }
            },
            // Cafe Bazaar checks this separate statement during TWA submission.
            new
            {
                relation = new[] { "check_validation" },
                target = new
                {
                    @namespace = "cafebazaar_twa",
                    package_name = "ir.panjerehyab.twa"
                }
            }
        });
    }
}
