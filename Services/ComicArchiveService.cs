using SharpCompress.Archives;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Rendering.Skia;

namespace ComicShelf.Services;

public sealed record ComicPageResult(byte[] Bytes, string ContentType, int PageCount);

public sealed class ComicArchiveService
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
    };

    private readonly string _coverCacheDir;

    public ComicArchiveService(string? coverCacheDir = null)
    {
        _coverCacheDir = coverCacheDir ?? Path.Combine(AppContext.BaseDirectory, "cache", "covers");
        Directory.CreateDirectory(_coverCacheDir);
    }

    public int GetPageCount(string filePath)
    {
        if (IsPdf(filePath))
        {
            using var pdf = PdfDocument.Open(filePath, SkiaRenderingParsingOptions.Instance);
            return pdf.NumberOfPages;
        }

        using var stream = File.OpenRead(filePath);
        using var archive = ArchiveFactory.OpenArchive(stream);
        return GetSortedImageEntries(archive).Count;
    }

    public async Task<string> GetOrCreateCoverThumbnailAsync(
        string filePath,
        int maxWidth = 360,
        int quality = 82,
        CancellationToken cancellationToken = default)
    {
        var cacheFileName = $"{ComputeArchiveKey(filePath)}_{maxWidth}.jpg";
        var outputPath = Path.Combine(_coverCacheDir, cacheFileName);

        if (File.Exists(outputPath))
            return outputPath;

        using var original = await DecodeFirstPageBitmapAsync(filePath, cancellationToken)
            ?? throw new InvalidOperationException($"Failed to decode cover image from '{filePath}'.");

        int targetWidth = Math.Min(maxWidth, original.Width);
        int targetHeight = Math.Max(1, (int)Math.Round(original.Height * (targetWidth / (double)original.Width)));

        var info = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var resized = original.Resize(info, SKSamplingOptions.Default)
            ?? throw new InvalidOperationException("Failed to resize cover thumbnail.");

        using var skImage = SKImage.FromBitmap(resized);
        using var encoded = skImage.Encode(SKEncodedImageFormat.Jpeg, quality)
            ?? throw new InvalidOperationException("Failed to encode cover thumbnail.");

        await using var outStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoded.SaveTo(outStream);

        return outputPath;
    }

    public async Task<ComicPageResult?> GetPageAsync(
        string filePath,
        int pageIndex,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0)
            return null;

        if (IsPdf(filePath))
        {
            using var pdf = PdfDocument.Open(filePath, SkiaRenderingParsingOptions.Instance);
            pdf.AddSkiaPageFactory();

            int pdfPageNumber = pageIndex + 1; // PdfPig pages are 1-based
            if (pdfPageNumber < 1 || pdfPageNumber > pdf.NumberOfPages)
                return null;

            using var pngStream = pdf.GetPageAsPng(pdfPageNumber, 1.5f);
            using var pngMs = new MemoryStream();
            await pngStream.CopyToAsync(pngMs, cancellationToken);
            return new ComicPageResult(pngMs.ToArray(), "image/png", pdf.NumberOfPages);
        }

        await using var stream = File.OpenRead(filePath);
        using var archive = ArchiveFactory.OpenArchive(stream);
        var entries = GetSortedImageEntries(archive);

        if (pageIndex >= entries.Count)
            return null;

        var entry = entries[pageIndex];
        await using var entryStream = entry.OpenEntryStream();
        using var ms = new MemoryStream();
        await entryStream.CopyToAsync(ms, cancellationToken);

        return new ComicPageResult(ms.ToArray(), GetContentType(entry.Key ?? string.Empty), entries.Count);
    }

    private static async Task<SKBitmap?> DecodeFirstPageBitmapAsync(string filePath, CancellationToken cancellationToken)
    {
        if (IsPdf(filePath))
        {
            using var pdf = PdfDocument.Open(filePath, SkiaRenderingParsingOptions.Instance);
            pdf.AddSkiaPageFactory();
            if (pdf.NumberOfPages == 0)
                return null;

            using var pngStream = pdf.GetPageAsPng(1, 1.0f);
            using var coverMs = new MemoryStream();
            await pngStream.CopyToAsync(coverMs, cancellationToken);
            coverMs.Position = 0;
            return SKBitmap.Decode(coverMs);
        }

        await using var stream = File.OpenRead(filePath);
        using var archive = ArchiveFactory.OpenArchive(stream);
        var entries = GetSortedImageEntries(archive);
        if (entries.Count == 0)
            return null;

        await using var entryStream = entries[0].OpenEntryStream();
        using var ms = new MemoryStream();
        await entryStream.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;
        return SKBitmap.Decode(ms);
    }

    private static bool IsPdf(string filePath) =>
        Path.GetExtension(filePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    private static List<IArchiveEntry> GetSortedImageEntries(IArchive archive)
    {
        return archive.Entries
            .Where(e => !e.IsDirectory && !string.IsNullOrWhiteSpace(e.Key))
            .Where(e => !Path.GetFileName(e.Key!).StartsWith("__MACOSX", StringComparison.OrdinalIgnoreCase))
            .Where(e => ImageExtensions.Contains(Path.GetExtension(e.Key!)))
            .OrderBy(e => e.Key!.Replace('\\', '/'), new NaturalStringComparer())
            .ToList();
    }

    private static string GetContentType(string entryKey) =>
        Path.GetExtension(entryKey).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            _ => "image/jpeg"
        };

    private static string ComputeArchiveKey(string filePath)
    {
        var full = Path.GetFullPath(filePath).ToLowerInvariant();
        var info = new FileInfo(full);
        var fingerprint = $"{full}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fingerprint));
        return Convert.ToHexString(hash)[..16];
    }

    private sealed class NaturalStringComparer : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            int ix = 0, iy = 0;
            while (ix < x.Length && iy < y.Length)
            {
                if (char.IsDigit(x[ix]) && char.IsDigit(y[iy]))
                {
                    long nx = 0, ny = 0;
                    while (ix < x.Length && char.IsDigit(x[ix])) nx = nx * 10 + (x[ix++] - '0');
                    while (iy < y.Length && char.IsDigit(y[iy])) ny = ny * 10 + (y[iy++] - '0');
                    if (nx != ny) return nx.CompareTo(ny);
                }
                else
                {
                    char cx = char.ToLowerInvariant(x[ix++]);
                    char cy = char.ToLowerInvariant(y[iy++]);
                    if (cx != cy) return cx.CompareTo(cy);
                }
            }

            return x.Length.CompareTo(y.Length);
        }
    }
}