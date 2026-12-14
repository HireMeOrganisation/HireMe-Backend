using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Services.Ai;
using HireMe.Services.Configurator;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace HireMe.Services.CvGeneration;

/// <summary>
/// Safely extracts readable CV/profile text and structured per-document/per-page records
/// from uploaded PDF, plain-text/Markdown, and ZIP files.
/// </summary>
[Service]
[Autowire]
public partial class ProfileFileExtractorService
{
    private const int DefaultMaxFileSizeMb = 25;
    private const int MaxZipEntries = 50;
    private const int MaxCombinedChars = 45_000;
    private const int MaxVirtualDocumentsTotalChars = 500_000;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".json", ".yaml", ".yml", ".html", ".htm", ".xml"
    };

    private readonly IConfiguratorService _configuratorService;
    private readonly ILogger<ProfileFileExtractorService> _logger;

    public ProfileFileExtractorService(
        IConfiguratorService configuratorService,
        ILogger<ProfileFileExtractorService> logger)
    {
        _configuratorService = configuratorService;
        _logger = logger;
    }

    public async Task<(bool Success, string ErrorMessage, string ExtractedText, List<string> ProcessedFiles)>
        ExtractTextFromUploadsAsync(
            IReadOnlyList<IFormFile> files,
            CancellationToken cancellationToken = default)
    {
        var (ok, error, docs) = await ExtractDocumentsFromUploadsAsync(files, cancellationToken);
        if (!ok)
            return (false, error, string.Empty, []);

        var processedFiles = docs.Select(d => d.Name).ToList();
        var combined = BuildCombinedExcerpt(docs, MaxCombinedChars);
        return (true, string.Empty, combined, processedFiles);
    }

    public async Task<(bool Success, string ErrorMessage, List<ExtractedVirtualDocument> Documents)>
        ExtractDocumentsFromUploadsAsync(
            IReadOnlyList<IFormFile> files,
            CancellationToken cancellationToken = default)
    {
        var maxFileSizeMb = Math.Max(
            await _configuratorService.GetInt(DefinedSettings.MaxProfileImportFileSizeMb, DefaultMaxFileSizeMb),
            0);
        var maxUploadBytesPerFile = maxFileSizeMb > 0 ? maxFileSizeMb * 1024L * 1024L : long.MaxValue;
        var maxZipTotalUncompressedBytes = maxFileSizeMb > 0
            ? Math.Max(maxUploadBytesPerFile * 2, 30L * 1024 * 1024)
            : long.MaxValue;

        var documents = new List<ExtractedVirtualDocument>();
        var totalChars = 0;

        foreach (var file in files)
        {
            if (file.Length == 0)
                continue;

            if (maxFileSizeMb > 0 && file.Length > maxUploadBytesPerFile)
                return (false, $"File '{file.FileName}' exceeds the {maxFileSizeMb} MB limit.", documents);

            var ext = Path.GetExtension(file.FileName);
            await using var stream = file.OpenReadStream();

            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var (fullText, pages) = await ExtractPdfPagesAsync(stream, cancellationToken);
                AddDocumentIfNotEmpty(documents, file.FileName, "pdf", pages, fullText, ref totalChars);
            }
            else if (TextExtensions.Contains(ext))
            {
                var text = await ReadTextAsync(stream, ext, cancellationToken);
                AddDocumentIfNotEmpty(documents, file.FileName, ext.TrimStart('.').ToLowerInvariant(), [], text, ref totalChars);
            }
            else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var (zipOk, zipError) = await ExtractZipDocumentsAsync(
                    stream,
                    file.FileName,
                    documents,
                    maxUploadBytesPerFile,
                    maxZipTotalUncompressedBytes,
                    totalChars,
                    cancellationToken);
                if (!zipOk)
                    return (false, zipError, documents);

                totalChars = documents.Sum(d => d.CharCount);
            }
            else
            {
                return (false,
                    $"Unsupported file type '{file.FileName}'. Supported formats: PDF (.pdf), text (.txt, .md, .csv, .json, .html), and ZIP (.zip).",
                    documents);
            }

            if (totalChars >= MaxVirtualDocumentsTotalChars)
                break;
        }

        return (true, string.Empty, documents);
    }

    public static string BuildCombinedExcerpt(IReadOnlyList<ExtractedVirtualDocument> docs, int maxChars = MaxCombinedChars)
    {
        var sb = new StringBuilder();
        foreach (var doc in docs)
        {
            if (string.IsNullOrWhiteSpace(doc.FullText))
                continue;

            sb.AppendLine($"--- FILE: {doc.Name} ---");
            sb.AppendLine(doc.FullText);
            sb.AppendLine();
            if (sb.Length >= maxChars)
                break;
        }

        var combined = sb.ToString().Trim();
        return combined.Length > maxChars ? combined[..maxChars] : combined;
    }

    private async Task<(bool Success, string ErrorMessage)> ExtractZipDocumentsAsync(
        Stream zipStream,
        string archiveName,
        List<ExtractedVirtualDocument> target,
        long maxUploadBytesPerFile,
        long maxZipTotalUncompressedBytes,
        int startingChars,
        CancellationToken cancellationToken)
    {
        try
        {
            using var ms = new MemoryStream();
            await zipStream.CopyToAsync(ms, cancellationToken);
            ms.Position = 0;

            using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
            long totalUncompressed = 0;
            var entriesProcessed = 0;
            var totalChars = startingChars;

            foreach (var entry in archive.Entries)
            {
                if (entriesProcessed >= MaxZipEntries || totalChars >= MaxVirtualDocumentsTotalChars)
                    break;

                // Skip directories, macOS metadata, and hidden files
                if (string.IsNullOrEmpty(entry.Name) ||
                    entry.FullName.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.StartsWith("._", StringComparison.Ordinal))
                    continue;

                var ext = Path.GetExtension(entry.Name);
                var isPdf = ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
                var isText = TextExtensions.Contains(ext);
                if (!isPdf && !isText)
                    continue;

                if (maxUploadBytesPerFile < long.MaxValue &&
                    (entry.Length > maxUploadBytesPerFile ||
                     totalUncompressed + entry.Length > maxZipTotalUncompressedBytes))
                {
                    _logger.LogWarning("Skipping oversized ZIP entry {Entry} in {Archive}", entry.FullName, archiveName);
                    continue;
                }

                totalUncompressed += entry.Length;
                entriesProcessed++;

                await using var entryStream = entry.Open();
                var label = $"{archiveName}/{entry.FullName}";
                if (isPdf)
                {
                    var (fullText, pages) = await ExtractPdfPagesAsync(entryStream, cancellationToken);
                    AddDocumentIfNotEmpty(target, label, "pdf", pages, fullText, ref totalChars);
                }
                else
                {
                    var extracted = await ReadTextAsync(entryStream, ext, cancellationToken);
                    AddDocumentIfNotEmpty(target, label, ext.TrimStart('.').ToLowerInvariant(), [], extracted, ref totalChars);
                }
            }

            return (true, string.Empty);
        }
        catch (InvalidDataException)
        {
            return (false, $"'{archiveName}' is not a valid ZIP archive.");
        }
    }

    private async Task<(string FullText, List<string> Pages)> ExtractPdfPagesAsync(
        Stream inputStream,
        CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        await inputStream.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;

        try
        {
            using var document = PdfDocument.Open(ms);
            var pages = new List<string>();
            var sb = new StringBuilder();

            foreach (var page in document.GetPages())
            {
                var pageText = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(pageText))
                    pageText = page.Text;

                var trimmedPage = (pageText ?? string.Empty).Trim();
                pages.Add(trimmedPage);

                if (!string.IsNullOrWhiteSpace(trimmedPage))
                {
                    sb.AppendLine(trimmedPage);
                    sb.AppendLine();
                }

                if (sb.Length >= MaxVirtualDocumentsTotalChars)
                    break;
            }

            return (sb.ToString().Trim(), pages);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract text from PDF stream.");
            return (string.Empty, []);
        }
    }

    private static async Task<string> ReadTextAsync(
        Stream stream,
        string extension,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var content = await reader.ReadToEndAsync(cancellationToken);

        if (extension.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".htm", StringComparison.OrdinalIgnoreCase))
        {
            content = StripHtmlScriptsRegex().Replace(content, " ");
            content = StripHtmlTagsRegex().Replace(content, " ");
            content = WebUtility.HtmlDecode(content);
            content = CollapseSpacesRegex().Replace(content, " ");
        }

        return content.Trim();
    }

    private static void AddDocumentIfNotEmpty(
        List<ExtractedVirtualDocument> target,
        string name,
        string kind,
        List<string> pages,
        string fullText,
        ref int totalChars)
    {
        if (string.IsNullOrWhiteSpace(fullText))
            return;

        var remainingBudget = MaxVirtualDocumentsTotalChars - totalChars;
        if (remainingBudget <= 0)
            return;

        var bounded = fullText.Length > remainingBudget ? fullText[..remainingBudget] : fullText;
        target.Add(new ExtractedVirtualDocument(name, kind, pages, bounded));
        totalChars += bounded.Length;
    }

    [GeneratedRegex(@"<(script|style|noscript|svg)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StripHtmlScriptsRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex StripHtmlTagsRegex();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.Compiled)]
    private static partial Regex CollapseSpacesRegex();
}
