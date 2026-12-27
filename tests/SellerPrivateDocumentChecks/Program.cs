using Window.Application.Security;
using Window.Application.StticTools;

var oldPath = Environment.GetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH");
var root = Path.Combine(Path.GetTempPath(), "seller-document-check-" + Guid.NewGuid().ToString("N"));
try
{
    Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", root);
    var name = "private-" + Guid.NewGuid().ToString("N") + ".jpg";
    Require(SellerPrivateDocument.IsPrivateName(name), "canonical new name recognized");
    Require(SellerPrivateDocument.TryGetReadPath(name, out var path, out var mime), "valid private name resolves");
    Require(path == Path.Combine(root, name) && mime == "image/jpeg", "private name stays outside public path");
    Require(SellerPrivateDocument.TryGetReadPath("legacy.jpg", out path, out mime) && path == Path.Combine(FilePaths.SellerInfoPathServer, "legacy.jpg"), "legacy compatibility");
    Require(SellerPrivateDocument.TryGetReadPath("legacy.PNG", out _, out mime) && mime == "image/png", "legacy image/png");

    foreach (var invalid in new[] { "../secret.jpg", @"..\secret.jpg", "/secret.jpg", @"C:\secret.jpg", "file.jpg:evil", "private-bad.jpg", "Private-bad.jpg", "file.svg", "file.html", "file.jpg.exe", "file..jpg" })
        Require(!SellerPrivateDocument.TryGetReadPath(invalid, out _, out _), "unsafe legacy/private name rejected");

    Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "private"));
    try
    {
        _ = FilePaths.SellerPrivateDocumentPathServer;
        throw new Exception("webroot configuration was accepted");
    }
    catch (InvalidOperationException) { }
    Console.WriteLine("Seller private document storage checks passed.");
}
finally
{
    Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", oldPath);
}
static void Require(bool result, string scenario)
{
    if (!result) throw new InvalidOperationException(scenario);
}
