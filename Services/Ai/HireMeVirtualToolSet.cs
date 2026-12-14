using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HireMe.Data.Context;
using HireMe.Services.CvGeneration;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Services.Ai;

/// <summary>
/// Request-scoped virtual toolset exposed to OpenCode Go agentic models during multi-turn sessions.
/// Strictly isolated to a single authorized Space and optional request-attached documents.
/// </summary>
public partial class HireMeVirtualToolSet : IAiToolExecutor
{
    private const int DefaultChunkChars = 6_000;
    private const int MaxChunkChars = 16_000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly Guid _spaceId;
    private readonly IAppDbContext _dbContext;
    private readonly IJobPageScraperService? _jobPageScraperService;
    private readonly IReadOnlyList<ExtractedVirtualDocument> _documents;
    private readonly bool _includeHtmlValidator;
    private readonly List<AiToolDefinition> _tools;

    public IReadOnlyList<AiToolDefinition> Tools => _tools;

    public HireMeVirtualToolSet(
        Guid spaceId,
        IAppDbContext dbContext,
        IJobPageScraperService? jobPageScraperService = null,
        IReadOnlyList<ExtractedVirtualDocument>? documents = null,
        bool includeHtmlValidator = false)
    {
        _spaceId = spaceId;
        _dbContext = dbContext;
        _jobPageScraperService = jobPageScraperService;
        _documents = documents ?? [];
        _includeHtmlValidator = includeHtmlValidator;
        _tools = BuildToolDefinitions();
    }

    private List<AiToolDefinition> BuildToolDefinitions()
    {
        var tools = new List<AiToolDefinition>();

        if (_documents.Count > 0)
        {
            tools.Add(new AiToolDefinition(
                Name: "list_attached_documents",
                Description: "List all uploaded/attached documents (PDF, TXT, ZIP entries, raw text) available for this request, including their index, name, kind, page count, and character length.",
                ParametersSchema: new
                {
                    type = "object",
                    properties = new { },
                    required = Array.Empty<string>()
                }));

            tools.Add(new AiToolDefinition(
                Name: "read_attached_document",
                Description: "Extract and read text from a specific attached document by name or 0-based index. Supports PDF page ranges (pageStart/pageEnd, 1-based) or character offset pagination (startChar/maxChars) for large files.",
                ParametersSchema: new
                {
                    type = "object",
                    properties = new
                    {
                        documentName = new { type = "string", description = "Exact or partial file name from list_attached_documents." },
                        index = new { type = "integer", description = "0-based document index from list_attached_documents." },
                        pageStart = new { type = "integer", description = "Optional 1-based starting PDF page number." },
                        pageEnd = new { type = "integer", description = "Optional 1-based ending PDF page number (inclusive)." },
                        startChar = new { type = "integer", description = "Optional 0-based character offset when paginating text." },
                        maxChars = new { type = "integer", description = "Optional max characters to return (default 6000, max 16000)." }
                    },
                    required = Array.Empty<string>()
                }));

            tools.Add(new AiToolDefinition(
                Name: "search_attached_documents",
                Description: "Search across all attached documents for a keyword or phrase (case-insensitive) and return matching excerpts with document name and character offset.",
                ParametersSchema: new
                {
                    type = "object",
                    properties = new
                    {
                        query = new { type = "string", description = "Keyword or phrase to search for." },
                        maxMatches = new { type = "integer", description = "Maximum matches to return (default 10, max 25)." }
                    },
                    required = new[] { "query" }
                }));
        }

        if (_jobPageScraperService is not null)
        {
            tools.Add(new AiToolDefinition(
                Name: "fetch_job_url",
                Description: "Fetch and extract readable job posting text and structured JSON-LD metadata from a public http(s) URL (with headless browser fallback for JS-rendered pages).",
                ParametersSchema: new
                {
                    type = "object",
                    properties = new
                    {
                        url = new { type = "string", description = "Full http:// or https:// job posting or company URL." }
                    },
                    required = new[] { "url" }
                }));
        }

        tools.Add(new AiToolDefinition(
            Name: "get_space_profile",
            Description: "Read the current Space's saved master candidate profile (full name, contact email, headline, phones, experience, education, skills, projects, languages, certifications, and AI style guidance).",
            ParametersSchema: new
            {
                type = "object",
                properties = new { },
                required = Array.Empty<string>()
            }));

        tools.Add(new AiToolDefinition(
            Name: "list_space_applications",
            Description: "List tracked CV applications in the current Space (employer, job title, status, location, salary range, URL, and applicationId).",
            ParametersSchema: new
            {
                type = "object",
                properties = new
                {
                    limit = new { type = "integer", description = "Max applications to return (default 20, max 50)." }
                },
                required = Array.Empty<string>()
            }));

        tools.Add(new AiToolDefinition(
            Name: "get_application_details",
            Description: "Read full details (job description, employer notes, contact info, salary, location) for a specific CV application in the current Space by applicationId.",
            ParametersSchema: new
            {
                type = "object",
                properties = new
                {
                    applicationId = new { type = "string", description = "GUID of the CV application." }
                },
                required = new[] { "applicationId" }
            }));

        tools.Add(new AiToolDefinition(
            Name: "list_space_emails",
            Description: "List recent employer/recruiter emails received in this Space's Mailbox (subject, sender, date, and body preview) for extra context.",
            ParametersSchema: new
            {
                type = "object",
                properties = new
                {
                    limit = new { type = "integer", description = "Max emails to return (default 10, max 25)." }
                },
                required = Array.Empty<string>()
            }));

        tools.Add(new AiToolDefinition(
            Name: "validate_json_output",
            Description: "Validate a candidate JSON string before emitting your final answer. Reports whether it is valid JSON and exact error details if invalid.",
            ParametersSchema: new
            {
                type = "object",
                properties = new
                {
                    json = new { type = "string", description = "The JSON string to validate." }
                },
                required = new[] { "json" }
            }));

        if (_includeHtmlValidator)
        {
            tools.Add(new AiToolDefinition(
                Name: "validate_cv_html",
                Description: "Inspect a draft A4 HTML+CSS CV document for print layout quality, @page rules, self-contained CSS, and structural issues before returning the final HTML.",
                ParametersSchema: new
                {
                    type = "object",
                    properties = new
                    {
                        html = new { type = "string", description = "Complete HTML document starting with <!DOCTYPE html>." }
                    },
                    required = new[] { "html" }
                }));
        }

        return tools;
    }

    public async Task<string> ExecuteAsync(
        string toolName,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        return toolName switch
        {
            "list_attached_documents" => ExecuteListDocuments(),
            "read_attached_document" => ExecuteReadDocument(arguments),
            "search_attached_documents" => ExecuteSearchDocuments(arguments),
            "fetch_job_url" => await ExecuteFetchJobUrlAsync(arguments, cancellationToken),
            "get_space_profile" => await ExecuteGetSpaceProfileAsync(cancellationToken),
            "list_space_applications" => await ExecuteListApplicationsAsync(arguments, cancellationToken),
            "get_application_details" => await ExecuteGetApplicationDetailsAsync(arguments, cancellationToken),
            "list_space_emails" => await ExecuteListSpaceEmailsAsync(arguments, cancellationToken),
            "validate_json_output" => ExecuteValidateJson(arguments),
            "validate_cv_html" => ExecuteValidateCvHtml(arguments),
            _ => JsonSerializer.Serialize(new { error = $"Unknown tool '{toolName}'." }, JsonOptions)
        };
    }

    private string ExecuteListDocuments()
    {
        var items = _documents.Select((d, idx) => new
        {
            index = idx,
            name = d.Name,
            kind = d.Kind,
            pageCount = d.PageCount,
            charCount = d.CharCount
        });

        return JsonSerializer.Serialize(new { count = _documents.Count, documents = items }, JsonOptions);
    }

    private string ExecuteReadDocument(JsonElement args)
    {
        if (_documents.Count == 0)
            return JsonSerializer.Serialize(new { error = "No documents are attached to this request." }, JsonOptions);

        ExtractedVirtualDocument? doc = null;

        if (args.TryGetProperty("index", out var idxProp) && idxProp.TryGetInt32(out var idx))
        {
            if (idx >= 0 && idx < _documents.Count)
                doc = _documents[idx];
        }

        if (doc is null && args.TryGetProperty("documentName", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
        {
            var queryName = nameProp.GetString()?.Trim();
            if (!string.IsNullOrEmpty(queryName))
            {
                doc = _documents.FirstOrDefault(d => d.Name.Equals(queryName, StringComparison.OrdinalIgnoreCase))
                      ?? _documents.FirstOrDefault(d => d.Name.Contains(queryName, StringComparison.OrdinalIgnoreCase));
            }
        }

        doc ??= _documents[0];

        var maxChars = args.TryGetProperty("maxChars", out var maxProp) && maxProp.TryGetInt32(out var parsedMax)
            ? Math.Clamp(parsedMax, 500, MaxChunkChars)
            : DefaultChunkChars;

        // If PDF page range requested and pages exist
        if (doc.Pages.Count > 0 &&
            (args.TryGetProperty("pageStart", out _) || args.TryGetProperty("pageEnd", out _)))
        {
            var pageStart = args.TryGetProperty("pageStart", out var psProp) && psProp.TryGetInt32(out var ps)
                ? Math.Clamp(ps, 1, doc.Pages.Count)
                : 1;
            var pageEnd = args.TryGetProperty("pageEnd", out var peProp) && peProp.TryGetInt32(out var pe)
                ? Math.Clamp(pe, pageStart, doc.Pages.Count)
                : doc.Pages.Count;

            var sb = new StringBuilder();
            for (var p = pageStart; p <= pageEnd; p++)
            {
                sb.AppendLine($"[Page {p}/{doc.Pages.Count}]");
                sb.AppendLine(doc.Pages[p - 1]);
                sb.AppendLine();
                if (sb.Length >= maxChars)
                    break;
            }

            var pageText = sb.ToString();
            var truncated = pageText.Length > maxChars;
            if (truncated)
                pageText = pageText[..maxChars];

            return JsonSerializer.Serialize(new
            {
                documentName = doc.Name,
                kind = doc.Kind,
                pageCount = doc.PageCount,
                pageStart,
                pageEnd,
                truncated,
                content = pageText
            }, JsonOptions);
        }

        var startChar = args.TryGetProperty("startChar", out var startProp) && startProp.TryGetInt32(out var sc)
            ? Math.Clamp(sc, 0, Math.Max(0, doc.FullText.Length))
            : 0;

        var remaining = doc.FullText.Length - startChar;
        var length = Math.Min(remaining, maxChars);
        var slice = length > 0 ? doc.FullText.Substring(startChar, length) : string.Empty;

        return JsonSerializer.Serialize(new
        {
            documentName = doc.Name,
            kind = doc.Kind,
            pageCount = doc.PageCount,
            totalChars = doc.CharCount,
            startChar,
            returnedChars = slice.Length,
            hasMore = startChar + slice.Length < doc.FullText.Length,
            nextStartChar = startChar + slice.Length < doc.FullText.Length ? startChar + slice.Length : (int?)null,
            content = slice
        }, JsonOptions);
    }

    private string ExecuteSearchDocuments(JsonElement args)
    {
        var query = args.TryGetProperty("query", out var qProp) && qProp.ValueKind == JsonValueKind.String
            ? qProp.GetString()?.Trim()
            : null;

        if (string.IsNullOrWhiteSpace(query))
            return JsonSerializer.Serialize(new { error = "Query cannot be empty." }, JsonOptions);

        var maxMatches = args.TryGetProperty("maxMatches", out var mProp) && mProp.TryGetInt32(out var parsedMax)
            ? Math.Clamp(parsedMax, 1, 25)
            : 10;

        var matches = new List<object>();

        for (var docIdx = 0; docIdx < _documents.Count && matches.Count < maxMatches; docIdx++)
        {
            var doc = _documents[docIdx];
            var searchFrom = 0;

            while (matches.Count < maxMatches && searchFrom < doc.FullText.Length)
            {
                var foundAt = doc.FullText.IndexOf(query, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (foundAt < 0)
                    break;

                var snippetStart = Math.Max(0, foundAt - 140);
                var snippetEnd = Math.Min(doc.FullText.Length, foundAt + query.Length + 220);
                var snippet = doc.FullText[snippetStart..snippetEnd].Replace('\r', ' ');

                matches.Add(new
                {
                    documentIndex = docIdx,
                    documentName = doc.Name,
                    offset = foundAt,
                    snippet
                });

                searchFrom = foundAt + query.Length;
            }
        }

        return JsonSerializer.Serialize(new { query, matchCount = matches.Count, matches }, JsonOptions);
    }

    private async Task<string> ExecuteFetchJobUrlAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (_jobPageScraperService is null)
            return JsonSerializer.Serialize(new { error = "URL fetching is not enabled in this context." }, JsonOptions);

        var url = args.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String
            ? urlProp.GetString()?.Trim()
            : null;

        if (string.IsNullOrWhiteSpace(url))
            return JsonSerializer.Serialize(new { error = "A valid http(s) URL is required." }, JsonOptions);

        var result = await _jobPageScraperService.FetchJobListingContentAsync(url, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            success = result.Success,
            method = result.UsedMethod,
            warning = result.Warning,
            content = result.ExtractedText
        }, JsonOptions);
    }

    private async Task<string> ExecuteGetSpaceProfileAsync(CancellationToken cancellationToken)
    {
        var space = await _dbContext.Spaces
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == _spaceId, cancellationToken);

        if (space is null)
            return JsonSerializer.Serialize(new { error = "Space not found." }, JsonOptions);

        return JsonSerializer.Serialize(new
        {
            name = space.Name,
            fullName = space.FullName,
            description = space.Description,
            contactEmail = space.ContactEmail,
            aiStyleGuidance = space.AiStyleGuidance,
            profileDataJson = space.ProfileDataJson
        }, JsonOptions);
    }

    private async Task<string> ExecuteListApplicationsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var limit = args.TryGetProperty("limit", out var lProp) && lProp.TryGetInt32(out var parsedLimit)
            ? Math.Clamp(parsedLimit, 1, 50)
            : 20;

        var apps = await _dbContext.CvApplications
            .AsNoTracking()
            .Where(a => a.SpaceId == _spaceId)
            .OrderByDescending(a => a.UpdatedAt)
            .Take(limit)
            .Select(a => new
            {
                applicationId = a.Id,
                employerName = a.EmployerName,
                jobTitle = a.JobTitle,
                status = a.Status.ToString(),
                location = a.Location,
                salaryRange = a.SalaryRange,
                jobUrl = a.JobUrl,
                appliedAt = a.AppliedAt
            })
            .ToListAsync(cancellationToken);

        return JsonSerializer.Serialize(new { count = apps.Count, applications = apps }, JsonOptions);
    }

    private async Task<string> ExecuteGetApplicationDetailsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var rawId = args.TryGetProperty("applicationId", out var idProp) && idProp.ValueKind == JsonValueKind.String
            ? idProp.GetString()?.Trim()
            : null;

        if (!Guid.TryParse(rawId, out var appId))
            return JsonSerializer.Serialize(new { error = "Invalid applicationId GUID." }, JsonOptions);

        var app = await _dbContext.CvApplications
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appId && a.SpaceId == _spaceId, cancellationToken);

        if (app is null)
            return JsonSerializer.Serialize(new { error = "Application not found in this space." }, JsonOptions);

        return JsonSerializer.Serialize(new
        {
            applicationId = app.Id,
            employerName = app.EmployerName,
            jobTitle = app.JobTitle,
            status = app.Status.ToString(),
            jobUrl = app.JobUrl,
            location = app.Location,
            salaryRange = app.SalaryRange,
            contactPerson = app.ContactPerson,
            contactEmail = app.ContactEmail,
            jobDescription = app.JobDescription,
            employerNotes = app.EmployerNotes,
            appliedAt = app.AppliedAt
        }, JsonOptions);
    }

    private async Task<string> ExecuteListSpaceEmailsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var limit = args.TryGetProperty("limit", out var lProp) && lProp.TryGetInt32(out var parsedLimit)
            ? Math.Clamp(parsedLimit, 1, 25)
            : 10;

        var emails = await _dbContext.SpaceEmails
            .AsNoTracking()
            .Where(e => e.SpaceId == _spaceId)
            .OrderByDescending(e => e.ReceivedAt)
            .Take(limit)
            .Select(e => new
            {
                emailId = e.Id,
                subject = e.Subject,
                fromAddress = e.FromAddress,
                fromName = e.FromName,
                receivedAt = e.ReceivedAt,
                preview = e.BodyText.Length > 400 ? e.BodyText.Substring(0, 400) + "..." : e.BodyText
            })
            .ToListAsync(cancellationToken);

        return JsonSerializer.Serialize(new { count = emails.Count, emails }, JsonOptions);
    }

    private static string ExecuteValidateJson(JsonElement args)
    {
        var rawJson = args.TryGetProperty("json", out var jsonProp) && jsonProp.ValueKind == JsonValueKind.String
            ? jsonProp.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(rawJson))
            return JsonSerializer.Serialize(new { valid = false, error = "Empty JSON string." }, JsonOptions);

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return JsonSerializer.Serialize(new
            {
                valid = true,
                rootKind = doc.RootElement.ValueKind.ToString()
            }, JsonOptions);
        }
        catch (JsonException ex)
        {
            return JsonSerializer.Serialize(new
            {
                valid = false,
                error = ex.Message,
                lineNumber = ex.LineNumber,
                bytePositionInLine = ex.BytePositionInLine
            }, JsonOptions);
        }
    }

    private static string ExecuteValidateCvHtml(JsonElement args)
    {
        var html = args.TryGetProperty("html", out var htmlProp) && htmlProp.ValueKind == JsonValueKind.String
            ? htmlProp.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(html))
            return JsonSerializer.Serialize(new { valid = false, issues = new[] { "HTML content is empty." } }, JsonOptions);

        var issues = new List<string>();
        var warnings = new List<string>();

        if (!html.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase))
            issues.Add("Missing <!DOCTYPE html> declaration.");

        if (!html.Contains("<style", StringComparison.OrdinalIgnoreCase))
            issues.Add("Missing embedded <style> block — CV CSS must be self-contained.");

        if (!html.Contains("@page", StringComparison.OrdinalIgnoreCase))
            warnings.Add("No @page rule found — consider adding '@page { size: A4; margin: 12mm; }' for clean PDF pagination.");

        if (html.Contains("<script", StringComparison.OrdinalIgnoreCase))
            issues.Add("Remove <script> tags — CVs must be static HTML+CSS.");

        if (ExternalLinkRegex().IsMatch(html))
            warnings.Add("Detected external stylesheet/font URL — make sure fallback system fonts look clean if offline.");

        var textOnly = StripTagsRegex().Replace(html, " ").Trim();
        var wordCount = textOnly.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordCount < 40)
            issues.Add($"Rendered text looks too sparse ({wordCount} words).");

        return JsonSerializer.Serialize(new
        {
            valid = issues.Count == 0,
            wordCount,
            issues,
            warnings
        }, JsonOptions);
    }

    [GeneratedRegex(@"https?://", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ExternalLinkRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex StripTagsRegex();
}
