using ComicShelf.Endpoints;
using ComicShelf.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddSingleton<ComicArchiveService>();
builder.Services.AddSingleton<SqliteComicCatalogService>();
builder.Services.AddSingleton<IComicCatalogService>(sp => sp.GetRequiredService<SqliteComicCatalogService>());

var app = builder.Build();

var catalog = app.Services.GetRequiredService<SqliteComicCatalogService>();
await catalog.ScanLibraryAsync(@"E:\COMICS");

app.UseStaticFiles();
app.UseRouting();

app.MapGet("/", (HttpContext ctx, IWebHostEnvironment env) =>
{
    var indexPath = Path.Combine(env.WebRootPath, "index.html");
    if (!File.Exists(indexPath))
        return Results.NotFound("wwwroot/index.html not found.");

    ctx.Response.ContentType = "text/html; charset=utf-8";
    return Results.File(indexPath, "text/html; charset=utf-8");
});

app.MapRazorPages();
app.MapComicEndpoints();

app.Run();