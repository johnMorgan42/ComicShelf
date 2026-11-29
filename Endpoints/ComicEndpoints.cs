using ComicShelf.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ComicShelf.Endpoints;

public interface IComicCatalogService
{
    Task<ComicItemRecord?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
}

public sealed record ComicItemRecord(
    int Id,
    string FilePath,
    string SeriesTitle,
    int? IssueNumber,
    int LastReadPage,
    int? PageCount = null,
    bool IsRead = false
);

public sealed record SaveProgressRequest(int PageIndex, int? PageCount = null, bool? IsRead = null);

public sealed record ComicPageInfoResponse(
    int Id,
    string SeriesTitle,
    int? IssueNumber,
    int PageCount,
    int LastReadPage,
    string CoverUrl,
    bool IsRead = false
);

public static class ComicEndpoints
{
    public static IEndpointRouteBuilder MapComicEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/comics");

        group.MapGet("/", async (SqliteComicCatalogService catalog, CancellationToken ct) =>
        {
            var items = await catalog.GetAllAsync(ct);
            return TypedResults.Ok(items);
        }).WithName("GetAllComics");

        group.MapPost("/rescan", async (SqliteComicCatalogService catalog, IConfiguration config, CancellationToken ct) =>
        {
            var libraryPath = config["LibraryPath"] ?? @"E:\COMICS";
            await catalog.ScanLibraryAsync(libraryPath);
            var items = await catalog.GetAllAsync(ct);
            return TypedResults.Ok(new { count = items.Count, items });
        }).WithName("RescanComicLibrary");

        group.MapGet("/{id:int}/cover", GetCoverAsync)
            .WithName("GetComicCover");

        group.MapGet("/{id:int}/pages/{pageIndex:int}", GetPageAsync)
            .WithName("GetComicPage");

        group.MapGet("/{id:int}/info", GetComicInfoAsync)
            .WithName("GetComicInfo");

        group.MapPost("/{id:int}/progress", SaveProgressAsync)
            .WithName("SaveComicProgress");

        group.MapGet("/{id:int}/download", DownloadComicAsync)
            .WithName("DownloadComic");

        return app;
    }

    private static async Task<Results<PhysicalFileHttpResult, NotFound>> GetCoverAsync(
        int id,
        IComicCatalogService catalog,
        ComicArchiveService archives,
        HttpContext httpContext,
        int? width,
        CancellationToken cancellationToken)
    {
        var comic = await catalog.GetByIdAsync(id, cancellationToken);
        if (comic is null || !File.Exists(comic.FilePath))
            return TypedResults.NotFound();

        int maxWidth = Math.Clamp(width ?? 360, 120, 1200);
        var coverPath = await archives.GetOrCreateCoverThumbnailAsync(
            comic.FilePath,
            maxWidth: maxWidth,
            cancellationToken: cancellationToken);

        httpContext.Response.Headers.CacheControl = "public,max-age=86400";
        return TypedResults.PhysicalFile(coverPath, "image/jpeg");
    }

    private static async Task<Results<FileContentHttpResult, NotFound, BadRequest<string>>> GetPageAsync(
        int id,
        int pageIndex,
        IComicCatalogService catalog,
        ComicArchiveService archives,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (pageIndex < 0)
            return TypedResults.BadRequest("pageIndex must be 0 or greater.");

        var comic = await catalog.GetByIdAsync(id, cancellationToken);
        if (comic is null || !File.Exists(comic.FilePath))
            return TypedResults.NotFound();

        var page = await archives.GetPageAsync(comic.FilePath, pageIndex, cancellationToken);
        if (page is null)
            return TypedResults.NotFound();

        httpContext.Response.Headers.CacheControl = "private,max-age=3600";
        httpContext.Response.Headers["X-Page-Count"] = page.PageCount.ToString();

        return TypedResults.Bytes(page.Bytes, contentType: page.ContentType);
    }

    private static async Task<Results<Ok<ComicPageInfoResponse>, NotFound>> GetComicInfoAsync(
        int id,
        IComicCatalogService catalog,
        ComicArchiveService archives,
        SqliteComicCatalogService sqliteCatalog,
        CancellationToken cancellationToken)
    {
        var comic = await catalog.GetByIdAsync(id, cancellationToken);
        if (comic is null || !File.Exists(comic.FilePath))
            return TypedResults.NotFound();

        int pageCount = archives.GetPageCount(comic.FilePath);
        await sqliteCatalog.SetPageCountAsync(comic.Id, pageCount, cancellationToken);

        bool isRead = comic.IsRead || (pageCount > 0 && comic.LastReadPage >= pageCount - 1);

        return TypedResults.Ok(new ComicPageInfoResponse(
            comic.Id,
            comic.SeriesTitle,
            comic.IssueNumber,
            pageCount,
            comic.LastReadPage,
            $"/api/comics/{comic.Id}/cover",
            isRead));
    }

    private static async Task<Results<Ok, BadRequest<string>>> SaveProgressAsync(
        int id,
        SaveProgressRequest request,
        SqliteComicCatalogService catalog,
        CancellationToken cancellationToken)
    {
        if (request.PageIndex < 0)
            return TypedResults.BadRequest("PageIndex must be 0 or greater.");

        await catalog.UpdateProgressAsync(id, request.PageIndex, request.PageCount, request.IsRead, cancellationToken);
        return TypedResults.Ok();
    }

    private static async Task<Results<PhysicalFileHttpResult, NotFound>> DownloadComicAsync(
        int id,
        IComicCatalogService catalog,
        CancellationToken cancellationToken)
    {
        var comic = await catalog.GetByIdAsync(id, cancellationToken);
        if (comic is null || !File.Exists(comic.FilePath))
            return TypedResults.NotFound();

        var contentType = Path.GetExtension(comic.FilePath).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".cbz" => "application/vnd.comicbook+zip",
            ".cbr" => "application/vnd.comicbook-rar",
            _ => "application/octet-stream"
        };

        var fileName = Path.GetFileName(comic.FilePath);
        return TypedResults.PhysicalFile(
            comic.FilePath,
            contentType: contentType,
            fileDownloadName: fileName,
            enableRangeProcessing: true);
    }
}