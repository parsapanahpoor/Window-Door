using ImageMagick;
using Microsoft.AspNetCore.Http;
using Window.Application.Security;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
static IFormFile Upload(byte[] bytes, string name, string mime)
    => new FormFile(new MemoryStream(bytes, false), 0, bytes.Length, "file", name)
    { Headers = new HeaderDictionary(), ContentType = mime };

// Initializes the restricted decoder with harmless invalid bytes.
Assert(!SellerDocumentImage.TryNormalize(Upload([0xff, 0xd8, 0xff], "invalid.jpg", "image/jpeg"), out _, out _),
    "Truncated JPEG should be rejected");
foreach (var (format, ext) in new[] {
    (MagickFormat.Jpeg, ".jpg"), (MagickFormat.Png, ".png"),
    (MagickFormat.WebP, ".webp"), (MagickFormat.Heic, ".heic") })
{
    using var synthetic = new MagickImage(MagickColors.LightBlue, 320, 240);
    var bytes = synthetic.ToByteArray(format);
    // Generic MIME is legitimate for several browser/phone upload combinations.
    Assert(SellerDocumentImage.TryNormalize(Upload(bytes, "mobile" + ext, "application/octet-stream"),
        out var normalized, out var error), "Could not normalize " + format + ": " + error);
    Assert(normalized != null && normalized.ContentType == "image/jpeg"
        && normalized.FileName == "normalized.jpg", "Expected canonical JPEG");
    Assert(SellerDocumentImage.TryNormalize(normalized!, out var reused, out _)
        && ReferenceEquals(normalized, reused), "Decoder repeated for normalized bytes");

    var folder = Path.Combine(Path.GetTempPath(), "seller-image-check-" + Guid.NewGuid().ToString("N"));
    try
    {
        SellerDocumentImage.Save(normalized!, "private-test.jpg", folder);
        using var decoded = new MagickImage(Path.Combine(folder, "private-test.jpg"));
        Assert(decoded.Format == MagickFormat.Jpeg && decoded.Width == 320 && decoded.Height == 240,
            "Saved file is not the expected JPEG");
        Assert(decoded.GetExifProfile() == null, "EXIF profile must be removed");
        Assert(Directory.GetFiles(folder).Length == 1, "Private upload unexpectedly wrote a thumbnail");
        Assert(!Directory.Exists(Path.Combine(folder, "thumb")), "Private upload exposed a thumbnail");
    }
    finally { Directory.Delete(folder, recursive: true); }
}
Assert(!SellerDocumentImage.TryNormalize(Upload("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(),
    "fake.png", "image/png"), out _, out _), "SVG spoof accepted");
Assert(!SellerDocumentImage.TryNormalize(Upload(new byte[SellerDocumentImage.MaxInputBytes + 1],
    "large.heic", "image/heic"), out _, out _), "Oversized upload accepted");
using (var oversized = new MagickImage(MagickColors.White, 6000, 5000))
{
    var png = oversized.ToByteArray(MagickFormat.Png);
    Assert(!SellerDocumentImage.TryNormalize(Upload(png, "huge.png", "image/png"), out _, out _),
        "25MP pixel budget exceeded");
}
Console.WriteLine("Seller mobile document image checks passed.");
