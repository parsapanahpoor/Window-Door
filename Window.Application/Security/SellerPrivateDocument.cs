using Window.Application.StticTools;

namespace Window.Application.Security;

/// <summary>Storage naming and safe lookup for national-card and business-license files.
/// All new files are normalized JPEGs in a non-public directory.</summary>
public static class SellerPrivateDocument
{
    private const string Prefix = "private-";

    public static bool IsPrivateName(string? name)
        => name is not null
            && name.Length == Prefix.Length + 32 + 4
            && name.StartsWith(Prefix, StringComparison.Ordinal)
            && name.EndsWith(".jpg", StringComparison.Ordinal)
            && Guid.TryParseExact(name.Substring(Prefix.Length, 32), "N", out _);

    public static bool TryGetReadPath(string? name, out string path, out string mime)
    {
        path = string.Empty;
        mime = string.Empty;
        // The name is taken from the authorized database record, never accepted
        // from the request. Reject legacy malformed names and directory traversal.
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255
            || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            || name.Contains("..", StringComparison.Ordinal))
            return false;

        if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!IsPrivateName(name)) return false;
            path = Path.Combine(FilePaths.SellerPrivateDocumentPathServer, name);
            mime = "image/jpeg";
            return true;
        }

        // Old seller documents were stored alongside work samples; do not
        // move/delete them implicitly during this compatibility release.
        mime = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => string.Empty
        };
        if (mime.Length == 0) return false;
        path = Path.Combine(FilePaths.SellerInfoPathServer, name);
        return true;
    }
}
