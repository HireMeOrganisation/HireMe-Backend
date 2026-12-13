using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Services.Configurator;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace HireMe.Services.CvGeneration;

/// <summary>
/// Safely extracts readable CV/profile text from uploaded PDF, plain-text/Markdown, and ZIP files.
/// </summary>
[Service]
[Autowire]
public partial class ProfileFileExtractorService
{
    private const int DefaultMaxFileSizeMb = 25;
    private const int MaxZipEntries = 50;
    private const int MaxCombinedChars = 45_000;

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
        var maxFileSizeMb = Math.Max(
            await _configuratorService.GetInt(DefinedSettings.MaxProfileImportFileSizeMb, DefaultMaxFileSizeMb),
            0);
        var maxUploadBytesPerFile = maxFileSizeMb > 0 ? maxFileSizeMb * 1024L * 1024L : long.MaxValue;
        var maxZipTotalUncompressedBytes = maxFileSizeMb > 0
            ? Math.Max(maxUploadBytesPerFile * 2, 30L * 1024 * 1024)
            : long.MaxValue;

        var sb = new StringBuilder();
        var processedFiles = new List<string>();

        foreach (var file in files)
        {
            if (file.Length == 0)
                continue;

            if (maxFileSizeMb > 0 && file.Length > maxUploadBytesPerFile)
                return (false, $"File '{file.FileName}' exceeds the {maxFileSizeMb} MB limit.", string.Empty, processedFiles);

            var ext = Path.GetExtension(file.FileName);
            await using var stream = file.OpenReadStream();

            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var pdfText = await ExtractPdfAsync(stream, cancellationToken);
                AppendExtracted(sb, file.FileName, pdfText, processedFiles);
            }
            else if (TextExtensions.Contains(ext))
            {
                var text = await ReadTextAsync(stream, ext, cancellationToken);
                AppendExtracted(sb, file.FileName, text, processedFiles);
            }
            else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var (zipOk, zipError) = await ExtractZipAsync(
                    stream,
                    file.FileName,
                    sb,
                    processedFiles,
                    maxUploadBytesPerFile,
                    maxZipTotalUncompressedBytes,
                    cancellationToken);
                if (!zipOk)
                    return (false, zipError, string.Empty, processedFiles);
            }
            else
            {
                return (false,
                    $"Unsupported file type '{file.FileName}'. Supported formats: PDF (.pdf), text (.txt, .md, .csv, .json, .html), and ZIP (.zip).",
                    string.Empty,
                    processedFiles);
            }

            if (sb.Length >= MaxCombinedChars)
                break;
        }

        var combined = sb.ToString().Trim();
        if (combined.Length > MaxCombinedChars)
            combined = combined[..MaxCombinedChars];

        return (true, string.Empty, combined, processedFiles);
    }

    private async Task<(bool Success, string ErrorMessage)> ExtractZipAsync(
        Stream zipStream,
        string archiveName,
        StringBuilder target,
        List<string> processedFiles,
        long maxUploadBytesPerFile,
        long maxZipTotalUncompressedBytes,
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

            foreach (var entry in archive.Entries)
            {
                if (entriesProcessed >= MaxZipEntries || target.Length >= MaxCombinedChars)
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
                var extracted = isPdf
                    ? await ExtractPdfAsync(entryStream, cancellationToken)
                    : await ReadTextAsync(entryStream, ext, cancellationToken);

                AppendExtracted(target, $"{archiveName}/{entry.FullName}", extracted, processedFiles);
            }

            return (true, string.Empty);
        }
        catch (InvalidDataException)
        {
            return (false, $"'{archiveName}' is not a valid ZIP archive.");
        }
    }

    private async Task<string> ExtractPdfAsync(Stream inputStream, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        await inputStream.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;

        try
        {
            using var document = PdfDocument.Open(ms);
            var sb = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                var pageText = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(pageText))
                    pageText = page.Text;

                if (!string.IsNullOrWhiteSpace(pageText))
                {
                    sb.AppendLine(pageText.Trim());
                    sb.AppendLine();
                }

                if (sb.Length >= MaxCombinedChars)
                    break;
            }
            return sb.ToString().Trim();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract text from PDF stream.");
            return string.Empty;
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

    private static void AppendExtracted(
        StringBuilder target,
        string label,
        string extractedText,
        List<string> processedFiles)
    {
        if (string.IsNullOrWhiteSpace(extractedText))
            return;

        processedFiles.Add(label);
        target.AppendLine($"--- FILE: {label} ---");
        target.AppendLine(extractedText);
        target.AppendLine();
    }

    [GeneratedRegex(@"<(script|style|noscript|svg)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StripHtmlScriptsRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex StripHtmlTagsRegex();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.Compiled)]
    private static partial Regex CollapseSpacesRegex();
}
