using System.Globalization;
using ComicShelf.Endpoints;
using ComicShelf.Scanner;
using Microsoft.Data.Sqlite;

namespace ComicShelf.Services;

public sealed record ComicCatalogEntry(
    int Id,
    string FilePath,
    string FileName,
    string Extension,
    string Publisher,
    string? ReleaseWeek,
    bool InCollectionsFolder,
    string SeriesTitle,
    string? Subtitle,
    ComicFormat Format,
    int? IssueNumber,
    int? VolumeNumber,
    int? Year,
    bool IsStandalone,
    int LastReadPage,
    int? PageCount,
    bool IsRead
);

public sealed class SqliteComicCatalogService : IComicCatalogService
{
    private readonly string _connectionString;

    public SqliteComicCatalogService(string? dbPath = null)
    {
        var resolvedPath = dbPath ?? Path.Combine(AppContext.BaseDirectory, "data", "comicshelf.db");
        var dir = Path.GetDirectoryName(resolvedPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = resolvedPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        EnsureSchema();
    }

    private SqliteConnection CreateConnection() => new(_connectionString);

    private void EnsureSchema()
    {
        using var conn = CreateConnection();
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Comics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                FilePath TEXT NOT NULL UNIQUE,
                FileName TEXT NOT NULL,
                Extension TEXT NOT NULL,
                Publisher TEXT NOT NULL,
                ReleaseWeek TEXT NULL,
                InCollectionsFolder INTEGER NOT NULL DEFAULT 0,
                SeriesTitle TEXT NOT NULL,
                Subtitle TEXT NULL,
                Format TEXT NOT NULL,
                IssueNumber INTEGER NULL,
                VolumeNumber INTEGER NULL,
                Year INTEGER NULL,
                IsStandalone INTEGER NOT NULL DEFAULT 0,
                LastReadPage INTEGER NOT NULL DEFAULT 0,
                PageCount INTEGER NULL,
                IsRead INTEGER NOT NULL DEFAULT 0,
                DateIndexed TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Comics_Publisher_Week ON Comics (Publisher, ReleaseWeek);
            CREATE INDEX IF NOT EXISTS IX_Comics_Series_Format ON Comics (SeriesTitle, Format, VolumeNumber, IssueNumber);
            """;
        cmd.ExecuteNonQuery();

        EnsureColumnExists(conn, "IsRead", "INTEGER NOT NULL DEFAULT 0");
    }

    private static void EnsureColumnExists(SqliteConnection conn, string columnName, string columnDefinition)
    {
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "PRAGMA table_info(Comics);";

        using var reader = checkCmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return;
        }

        using var alterCmd = conn.CreateCommand();
        alterCmd.CommandText = $"ALTER TABLE Comics ADD COLUMN {columnName} {columnDefinition};";
        alterCmd.ExecuteNonQuery();
    }

    public async Task<int> ScanLibraryAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(rootPath))
            return 0;

        HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase) { ".cbz", ".cbr", ".pdf" };

        var parsedItems = Directory
            .EnumerateFiles(rootPath, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f)))
            .Select(f => ComicParser.Parse(rootPath, f))
            .ToList();

        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        var nowIso = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        foreach (var item in parsedItems)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = """
                INSERT INTO Comics (
                    FilePath, FileName, Extension, Publisher, ReleaseWeek,
                    InCollectionsFolder, SeriesTitle, Subtitle, Format,
                    IssueNumber, VolumeNumber, Year, IsStandalone, DateIndexed
                )
                VALUES (
                    $filePath, $fileName, $ext, $publisher, $releaseWeek,
                    $inCollections, $seriesTitle, $subtitle, $format,
                    $issueNumber, $volumeNumber, $year, $isStandalone, $dateIndexed
                )
                ON CONFLICT(FilePath) DO UPDATE SET
                    FileName = excluded.FileName,
                    Extension = excluded.Extension,
                    Publisher = excluded.Publisher,
                    ReleaseWeek = excluded.ReleaseWeek,
                    InCollectionsFolder = excluded.InCollectionsFolder,
                    SeriesTitle = excluded.SeriesTitle,
                    Subtitle = excluded.Subtitle,
                    Format = excluded.Format,
                    IssueNumber = excluded.IssueNumber,
                    VolumeNumber = excluded.VolumeNumber,
                    Year = excluded.Year,
                    IsStandalone = excluded.IsStandalone,
                    DateIndexed = excluded.DateIndexed;
                """;

            cmd.Parameters.AddWithValue("$filePath", item.FilePath);
            cmd.Parameters.AddWithValue("$fileName", item.FileName);
            cmd.Parameters.AddWithValue("$ext", item.Extension);
            cmd.Parameters.AddWithValue("$publisher", item.Publisher);
            cmd.Parameters.AddWithValue("$releaseWeek", (object?)item.ReleaseWeek ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$inCollections", item.InCollectionsFolder ? 1 : 0);
            cmd.Parameters.AddWithValue("$seriesTitle", item.SeriesTitle);
            cmd.Parameters.AddWithValue("$subtitle", (object?)item.Subtitle ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$format", item.Format.ToString());
            cmd.Parameters.AddWithValue("$issueNumber", (object?)item.IssueNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$volumeNumber", (object?)item.VolumeNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$year", (object?)item.Year ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$isStandalone", item.IsStandalone ? 1 : 0);
            cmd.Parameters.AddWithValue("$dateIndexed", nowIso);

            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return parsedItems.Count;
    }

    public async Task<ComicItemRecord?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, FilePath, SeriesTitle, IssueNumber, LastReadPage, PageCount, IsRead
            FROM Comics
            WHERE Id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new ComicItemRecord(
            Id: reader.GetInt32(0),
            FilePath: reader.GetString(1),
            SeriesTitle: reader.GetString(2),
            IssueNumber: reader.IsDBNull(3) ? null : reader.GetInt32(3),
            LastReadPage: reader.GetInt32(4),
            PageCount: reader.IsDBNull(5) ? null : reader.GetInt32(5),
            IsRead: !reader.IsDBNull(6) && reader.GetInt32(6) != 0
        );
    }

    public async Task<IReadOnlyList<ComicCatalogEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ComicCatalogEntry>();

        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, FilePath, FileName, Extension, Publisher, ReleaseWeek,
                   InCollectionsFolder, SeriesTitle, Subtitle, Format,
                   IssueNumber, VolumeNumber, Year, IsStandalone, LastReadPage, PageCount, IsRead
            FROM Comics
            ORDER BY SeriesTitle ASC, VolumeNumber ASC, IssueNumber ASC, Year ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            Enum.TryParse<ComicFormat>(reader.GetString(9), out var format);

            results.Add(new ComicCatalogEntry(
                Id: reader.GetInt32(0),
                FilePath: reader.GetString(1),
                FileName: reader.GetString(2),
                Extension: reader.GetString(3),
                Publisher: reader.GetString(4),
                ReleaseWeek: reader.IsDBNull(5) ? null : reader.GetString(5),
                InCollectionsFolder: reader.GetInt32(6) != 0,
                SeriesTitle: reader.GetString(7),
                Subtitle: reader.IsDBNull(8) ? null : reader.GetString(8),
                Format: format,
                IssueNumber: reader.IsDBNull(10) ? null : reader.GetInt32(10),
                VolumeNumber: reader.IsDBNull(11) ? null : reader.GetInt32(11),
                Year: reader.IsDBNull(12) ? null : reader.GetInt32(12),
                IsStandalone: reader.GetInt32(13) != 0,
                LastReadPage: reader.GetInt32(14),
                PageCount: reader.IsDBNull(15) ? null : reader.GetInt32(15),
                IsRead: !reader.IsDBNull(16) && reader.GetInt32(16) != 0
            ));
        }

        return results;
    }

    public async Task UpdateLastReadPageAsync(int id, int pageIndex, CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Comics
            SET LastReadPage = $page,
                IsRead = CASE
                    WHEN PageCount IS NOT NULL AND PageCount > 0 AND $page >= PageCount - 1 THEN 1
                    ELSE IsRead
                END
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$page", Math.Max(0, pageIndex));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetPageCountAsync(int id, int pageCount, CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Comics
            SET PageCount = $pageCount,
                IsRead = CASE
                    WHEN $pageCount > 0 AND LastReadPage >= $pageCount - 1 THEN 1
                    ELSE IsRead
                END
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$pageCount", pageCount);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateProgressAsync(int id, int pageIndex, int? pageCount, bool? isRead, CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Comics
            SET LastReadPage = $pageIndex,
                PageCount = COALESCE($pageCount, PageCount),
                IsRead = CASE
                    WHEN $isRead = 1 THEN 1
                    WHEN $pageCount IS NOT NULL AND $pageCount > 0 AND $pageIndex >= $pageCount - 1 THEN 1
                    WHEN PageCount IS NOT NULL AND PageCount > 0 AND $pageIndex >= PageCount - 1 THEN 1
                    ELSE COALESCE($isRead, IsRead)
                END
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$pageIndex", Math.Max(0, pageIndex));
        cmd.Parameters.AddWithValue("$pageCount", (object?)pageCount ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$isRead", isRead.HasValue ? (isRead.Value ? 1 : 0) : DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}