using ImageMagick;
using ImageMagick.Configuration;
using Microsoft.AspNetCore.Http;
using System.Buffers.Binary;

namespace Window.Application.Security;

/// <summary>Decode untrusted seller photographs into safe, metadata-free JPEGs.
/// Never persist user-provided filenames, original bytes, or metadata.</summary>
public static class SellerDocumentImage
{
    public const int MaxInputBytes = 8 * 1024 * 1024;
    public const uint MaxDimension = 8192;
    public const ulong MaxPixels = 25_000_000;
    private static readonly object DecodeGate = new();
    private static bool _initialized;

    private static void Initialize()
    {
        if (_initialized) return;
        var configuration = ConfigurationFiles.Default;
        configuration.Policy.Data = """
            <policymap>
              <policy domain="delegate" rights="none" pattern="*"/>
              <policy domain="filter" rights="none" pattern="*"/>
              <policy domain="coder" rights="none" pattern="*"/>
              <policy domain="coder" rights="read|write" pattern="{JPEG,PNG,WEBP,HEIC,HEIF}"/>
              <policy domain="path" rights="none" pattern="@*"/>
              <policy domain="resource" name="width" value="8192"/>
              <policy domain="resource" name="height" value="8192"/>
              <policy domain="resource" name="list-length" value="2"/>
              <policy domain="resource" name="memory" value="256MiB"/>
              <policy domain="resource" name="map" value="0"/>
              <policy domain="resource" name="disk" value="0"/>
              <policy domain="resource" name="thread" value="1"/>
              <policy domain="resource" name="time" value="20"/>
            </policymap>
            """;
        MagickNET.Initialize(configuration);
        _initialized = true;
    }

    /// <summary>Only this class can create the normalized marker. Reuse it across
    /// the controller and service; no double decoding of the original upload.</summary>
    public static bool TryNormalize(IFormFile file, out IFormFile? normalized, out string error)
    {
        normalized = null;
        error = "تصویر معتبر نیست؛ لطفاً یک فایل JPG، PNG، WebP یا HEIC انتخاب کنید.";
        if (file is NormalizedFile safe)
        {
            normalized = safe;
            error = string.Empty;
            return true;
        }

        if (file.Length <= 0) return false;
        if (file.Length > MaxInputBytes)
        {
            error = "حجم هر تصویر باید حداکثر ۸ مگابایت باشد.";
            return false;
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".heic" or ".heif" or ""))
            return false;

        try
        {
            using var input = file.OpenReadStream();
            // The bounded buffer also guards callers outside the MVC controller.
            var bytes = new byte[checked((int)file.Length)];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) return false;
            var format = Detect(bytes);
            if (format is null) return false;

            lock (DecodeGate)
            {
                Initialize();
                var settings = new MagickReadSettings { Format = format.Value, FrameIndex = 0, FrameCount = 1 };
                using var image = new MagickImage();
                image.Ping(bytes, settings);
                if (!WithinLimits(image.Width, image.Height))
                {
                    error = "ابعاد تصویر بیش از حد مجاز است؛ لطفاً تصویر کوچک‌تری انتخاب کنید.";
                    return false;
                }

                image.Read(bytes, settings);
                if (!WithinLimits(image.Width, image.Height))
                {
                    error = "ابعاد تصویر بیش از حد مجاز است؛ لطفاً تصویر کوچک‌تری انتخاب کنید.";
                    return false;
                }

                image.AutoOrient();
                image.BackgroundColor = MagickColors.White;
                image.Alpha(AlphaAction.Remove);
                image.ColorSpace = ColorSpace.sRGB;
                image.Strip();
                image.Quality = 92;
                // Keep document detail at a large, predictable output size.
                if (image.Width > 4096 || image.Height > 4096)
                    image.Resize(4096, 4096);
                var jpeg = image.ToByteArray(MagickFormat.Jpeg);
                if (jpeg.Length == 0 || jpeg.Length > MaxInputBytes)
                {
                    error = "حجم تصویر پس از تبدیل بیش از حد مجاز است؛ لطفاً تصویر کوچک‌تری انتخاب کنید.";
                    return false;
                }
                // Thumbnail bytes are rendered from the identical decoded photograph,
                // never by running the original upload through another parser.
                image.Resize(400, 300);
                image.Quality = 85;
                var thumb = image.ToByteArray(MagickFormat.Jpeg);
                normalized = new NormalizedFile(jpeg, thumb, file.Name, file.Headers);
                error = string.Empty;
                return true;
            }
        }
        catch (MagickException)
        {
            // Do not leak original names, native decoder messages, or metadata.
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool WithinLimits(uint width, uint height)
        => width > 0 && height > 0 && width <= MaxDimension && height <= MaxDimension
            && (ulong)width * height <= MaxPixels;

    private static MagickFormat? Detect(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff)
            return MagickFormat.Jpeg;
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return MagickFormat.Png;
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8))
            return MagickFormat.WebP;
        // HEIF is ISO-BMFF. Require an initial, bounded ftyp box and an allowed
        // still-picture brand before calling the HEIC decoder. No SVG/PDF/delegates.
        if (b.Length >= 16 && b.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var end = BinaryPrimitives.ReadUInt32BigEndian(b[..4]);
            if (end < 16 || end > b.Length || end > 4096 || end % 4 != 0) return null;
            if (IsHeifBrand(b.Slice(8, 4))) return MagickFormat.Heic;
            for (var i = 16; i + 4 <= end; i += 4)
                if (IsHeifBrand(b.Slice(i, 4))) return MagickFormat.Heic;
        }
        return null;
    }

    private static bool IsHeifBrand(ReadOnlySpan<byte> brand)
        => brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8)
            || brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("hevx"u8)
            || brand.SequenceEqual("mif1"u8);

    public static void Save(IFormFile normalized, string name, string originalFolder, string? thumbnailFolder = null)
    {
        if (normalized is not NormalizedFile safe || Path.GetFileName(name) != name || Path.GetExtension(name) != ".jpg")
            throw new InvalidOperationException("Only a normalized seller photograph may be written.");
        Directory.CreateDirectory(originalFolder);
        using (var stream = new FileStream(Path.Combine(originalFolder, name), FileMode.CreateNew, FileAccess.Write))
            stream.Write(safe.Jpeg);
        if (thumbnailFolder is null) return;
        Directory.CreateDirectory(thumbnailFolder);
        using var thumbStream = new FileStream(Path.Combine(thumbnailFolder, name), FileMode.CreateNew, FileAccess.Write);
        thumbStream.Write(safe.Thumbnail);
    }

    private sealed class NormalizedFile : IFormFile
    {
        public byte[] Jpeg { get; }
        public byte[] Thumbnail { get; }
        public string ContentType => "image/jpeg";
        public string ContentDisposition => string.Empty;
        public IHeaderDictionary Headers { get; }
        public long Length => Jpeg.LongLength;
        public string Name { get; }
        public string FileName => "normalized.jpg";

        // Header reference is request-scoped only and is never persisted or logged.
        public NormalizedFile(byte[] jpeg, byte[] thumbnail, string originalField, IHeaderDictionary headers)
        {
            Jpeg = jpeg;
            Thumbnail = thumbnail;
            Name = originalField;
            Headers = headers;
        }

        public Stream OpenReadStream() => new MemoryStream(Jpeg, writable: false);
        public void CopyTo(Stream target) => target.Write(Jpeg, 0, Jpeg.Length);
        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
            => target.WriteAsync(Jpeg, 0, Jpeg.Length, cancellationToken);
    }
}
