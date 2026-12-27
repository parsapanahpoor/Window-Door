using ImageMagick;
using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.AspNetCore.Http;
using Window.Application.Security;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
static IFormFile Upload(byte[] bytes, string name, string mime)
    => new FormFile(new MemoryStream(bytes, false), 0, bytes.Length, "file", name)
    { Headers = new HeaderDictionary(), ContentType = mime };

// Generate PNG fixtures without invoking an unrestricted or pseudo-format native coder.
static byte[] SolidPng(int width, int height)
{
    using var png = new MemoryStream();
    png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    void Chunk(string type, byte[] payload)
    {
        Span<byte> value = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(value, payload.Length);
        png.Write(value);
        var name = System.Text.Encoding.ASCII.GetBytes(type);
        png.Write(name);
        png.Write(payload);
        uint crc = 0xffffffff;
        foreach (var b in name.Concat(payload))
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(value, ~crc);
        png.Write(value);
    }
    var ihdr = new byte[13];
    BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
    BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
    ihdr[8] = 8; ihdr[9] = 2;
    Chunk("IHDR", ihdr);
    using var compressed = new MemoryStream();
    using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
    {
        var row = new byte[1 + width * 3];
        Array.Fill(row, (byte)170);
        row[0] = 0;
        for (int y = 0; y < height; y++) zlib.Write(row);
    }
    Chunk("IDAT", compressed.ToArray());
    Chunk("IEND", []);
    return png.ToArray();
}

// Initializes the restricted decoder with harmless invalid bytes.
Assert(!SellerDocumentImage.TryNormalize(Upload([0xff, 0xd8, 0xff], "invalid.jpg", "image/jpeg"), out _, out _),
    "Truncated JPEG should be rejected");
foreach (var (format, ext) in new[] {
    (MagickFormat.Jpeg, ".jpg"), (MagickFormat.Png, ".png"),
    (MagickFormat.WebP, ".webp"), (MagickFormat.Heic, ".heic") })
{
    using var synthetic = new MagickImage(SolidPng(320, 240), MagickFormat.Png);
    // Independent 320x240 solid-color HEIC encoded with libheif via pillow-heif.
    // HEIC is read-only in some Magick builds, so do not require its encoder.
    var bytes = format == MagickFormat.Heic
        ? Convert.FromBase64String("AAAAHGZ0eXBoZWljAAAAAG1pZjFoZWljbWlhZgAAAVZtZXRhAAAAAAAAACFoZGxyAAAAAAAAAABwaWN0AAAAAAAAAAAAAAAAAAAAACJpbG9jAAAAAERAAAEAAQAAAAABegABAAAAAAAAAHMAAAAjaWluZgAAAAAAAQAAABVpbmZlAgAAAAABAABodmMxAAAAAA5waXRtAAAAAAABAAAA1mlwcnAAAAC3aXBjbwAAAHhodmNDAQNwAAAAkAAAAAAAPPAA/P34+AAADwNgAAEAGEABDAH//wNwAAADAJAAAAMAAAMAPLoCQGEAAQArQgEBA3AAAAMAkAAAAwAAAwA8oAoIDxZbqSSmubgIaDAgAAADAyAAAAMAIWIAAQAHRAHBcrBiQAAAABNjb2xybmNseAABAA0ABoAAAAAUaXNwZQAAAAAAAAFAAAAA8AAAABBwaXhpAAAAAAMICAgAAAAXaXBtYQAAAAAAAAABAAEEgQIDBAAAAHttZGF0AAAAbygBrwTyGlUSgEEyacv/uV/+R9ZR//8WhpPRxgzsYM5OKdCKEOqUAAADAAADAHlAAGVS9UoAAAMAAAMAAAMAAAMAABpwAAADAAADAAADAAADAAADAABfQAAAAwAAAwAAAwAAAwAAAwAAAwAAAwADHg==")
        : synthetic.ToByteArray(format);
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
// Simulate an iPhone JPEG whose pixels are landscape while EXIF orientation 6
// tells a viewer to rotate 90 degrees clockwise. This is a genuine TIFF/EXIF APP1
// segment, not a mock orientation property.
using (var landscape = new MagickImage(SolidPng(320, 240), MagickFormat.Png))
{
    var jpeg = landscape.ToByteArray(MagickFormat.Jpeg);
    byte[] orientationApp1 =
    [
        0xff, 0xe1, 0x00, 0x22, // APP1 segment, 34 bytes including length
        0x45, 0x78, 0x69, 0x66, 0x00, 0x00, // Exif signature
        0x49, 0x49, 0x2a, 0x00, 0x08, 0x00, 0x00, 0x00, // little-endian TIFF header
        0x01, 0x00, // one IFD entry
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00, // Orientation=6
        0x00, 0x00, 0x00, 0x00 // no next IFD
    ];
    using var withExif = new MemoryStream();
    withExif.Write(jpeg.AsSpan(0, 2));
    withExif.Write(orientationApp1);
    withExif.Write(jpeg.AsSpan(2));
    var fixture = withExif.ToArray();
    using var decodedSource = new MagickImage(fixture, MagickFormat.Jpeg);
    Assert(decodedSource.GetExifProfile() != null && decodedSource.Orientation == Orientation.RightTop,
        "Expected genuine EXIF orientation 6 in the upload fixture");
    Assert(SellerDocumentImage.TryNormalize(Upload(fixture, "rotated.jpg", "image/jpeg"),
        out var normalizedRotation, out var error), "EXIF-oriented upload failed: " + error);
    using var rotated = new MagickImage(normalizedRotation!.OpenReadStream(), MagickFormat.Jpeg);
    Assert(rotated.Width == 240 && rotated.Height == 320, "EXIF orientation did not rotate pixels");
    Assert(rotated.GetExifProfile() == null, "EXIF must be stripped after applying orientation");
}
Assert(!SellerDocumentImage.TryNormalize(Upload("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(),
    "fake.png", "image/png"), out _, out _), "SVG spoof accepted");
Assert(!SellerDocumentImage.TryNormalize(Upload(new byte[SellerDocumentImage.MaxInputBytes + 1],
    "large.heic", "image/heic"), out _, out _), "Oversized upload accepted");
Assert(!SellerDocumentImage.TryNormalize(Upload(SolidPng(6000, 5000), "huge.png", "image/png"), out _, out _),
    "25MP pixel budget exceeded");
Console.WriteLine("Seller mobile document image checks passed.");
