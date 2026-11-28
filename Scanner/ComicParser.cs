using System.Text.RegularExpressions;

namespace ComicShelf.Scanner;

public enum ComicFormat
{
    SingleIssue,
    TradePaperback,
    Omnibus,
    PdfDocument
}

public sealed record ComicMetadata(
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
    bool IsStandalone
);

public static partial class ComicParser
{
    [GeneratedRegex(@"^(?<Pub>.+?)\s+Week\+?\s*\((?<Week>\d{2}-\d{2}-\d{4})\)$", RegexOptions.IgnoreCase)]
    private static partial Regex WeekFolderRegex();

    [GeneratedRegex(@"\((?<Year>19\d{2}|20\d{2})\)")]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"\bv(?<Vol>\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeRegex();

    [GeneratedRegex(@"^(?<Series>.+?)\s+(?<Issue>\d{2,4})(?:\s|$|\()", RegexOptions.IgnoreCase)]
    private static partial Regex IssueRegex();

    public static ComicMetadata Parse(string rootPath, string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(filePath);
        var relativeDir = Path.GetRelativePath(rootPath, Path.GetDirectoryName(filePath) ?? rootPath);
        var parts = relativeDir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        string publisher = "Unknown";
        string? releaseWeek = null;
        bool inCollections = parts.Any(p => p.Equals("Collections", StringComparison.OrdinalIgnoreCase)
                                        || p.Equals("Trades", StringComparison.OrdinalIgnoreCase));

        if (parts.Length > 0)
        {
            var weekMatch = WeekFolderRegex().Match(parts[0]);
            if (weekMatch.Success)
            {
                releaseWeek = weekMatch.Groups["Week"].Value;
                var rawPub = weekMatch.Groups["Pub"].Value.Trim();
                publisher = rawPub.StartsWith("0-day", StringComparison.OrdinalIgnoreCase) ? "Mixed / Hitlist" : rawPub;
            }
            else
            {
                publisher = parts[0];
            }

            if (parts.Length > 1 && !parts[1].Equals("Collections", StringComparison.OrdinalIgnoreCase))
            {
                if (publisher == "Mixed / Hitlist")
                    publisher = parts[1];
            }
        }

        if (ext == ".pdf")
        {
            return new ComicMetadata(
                filePath, Path.GetFileName(filePath), ext, publisher, releaseWeek,
                inCollections, fileNameWithoutExt, null, ComicFormat.PdfDocument,
                null, null, ExtractYear(fileNameWithoutExt), true);
        }

        var cleanName = Regex.Replace(fileNameWithoutExt, @"\s*\([^)]*\)", "").Trim();

        int? year = ExtractYear(fileNameWithoutExt);
        bool isOmnibus = Regex.IsMatch(cleanName, @"\bOmnibus\b", RegexOptions.IgnoreCase);

        var volMatch = VolumeRegex().Match(cleanName);
        int? volume = volMatch.Success ? int.Parse(volMatch.Groups["Vol"].Value) : null;

        var issueMatch = IssueRegex().Match(cleanName);
        int? issue = (!volMatch.Success && !isOmnibus && issueMatch.Success)
            ? int.Parse(issueMatch.Groups["Issue"].Value)
            : null;

        ComicFormat format = issue.HasValue
            ? ComicFormat.SingleIssue
            : isOmnibus
                ? ComicFormat.Omnibus
                : ComicFormat.TradePaperback;

        string seriesTitle = cleanName;
        string? subtitle = null;

        if (format == ComicFormat.SingleIssue && issueMatch.Success)
        {
            seriesTitle = issueMatch.Groups["Series"].Value.Trim();
        }
        else if (volMatch.Success)
        {
            seriesTitle = cleanName[..volMatch.Index].Trim(" -–".ToCharArray());
            var afterVol = cleanName[(volMatch.Index + volMatch.Length)..].Trim(" -–".ToCharArray());
            if (!string.IsNullOrWhiteSpace(afterVol))
                subtitle = afterVol;
        }
        else if (isOmnibus)
        {
            seriesTitle = Regex.Replace(cleanName, @"\bOmnibus\b", "", RegexOptions.IgnoreCase).Trim(" -–".ToCharArray());
        }

        bool isStandalone = format != ComicFormat.SingleIssue && !volume.HasValue;

        return new ComicMetadata(
            filePath, Path.GetFileName(filePath), ext, publisher, releaseWeek,
            inCollections, seriesTitle, subtitle, format, issue, volume, year, isStandalone);
    }

    private static int? ExtractYear(string input)
    {
        var match = YearRegex().Match(input);
        return match.Success ? int.Parse(match.Groups["Year"].Value) : null;
    }
}