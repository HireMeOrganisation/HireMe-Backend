using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using Microsoft.Playwright;

namespace HireMe.Services.CvGeneration;

public record JobPageScrapeResult(
    bool Success,
    string? ExtractedText,
    string? UsedMethod = null,
    string? Warning = null);

/// <summary>
/// Fetches clean readable text and structured metadata (JSON-LD JobPosting, meta tags, body text)
/// from an employer/job posting URL with a headless Playwright Chromium fallback for JS-rendered pages,
/// while blocking private/loopback addresses to prevent SSRF.
/// </summary>
[Service]
[Autowire]
public partial class JobPageScraperService
{
    private const int MaxResponseChars = 768_000;
    private const int MaxExtractedChars = 16_000;
    private const int MinRichHttpTextChars = 450;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<JobPageScraperService> _logger;

    public JobPageScraperService(IHttpClientFactory httpClientFactory, ILogger<JobPageScraperService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string?> TryFetchJobTextAsync(string? url, CancellationToken cancellationToken = default)
    {
        var result = await FetchJobListingContentAsync(url, cancellationToken);
        return result.Success ? result.ExtractedText : null;
    }

    public async Task<JobPageScrapeResult> FetchJobListingContentAsync(
        string? url,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            return new JobPageScrapeResult(false, null, Warning: "No URL provided.");

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            _logger.LogDebug("Skipping job scrape for invalid URL: {Url}", url);
            return new JobPageScrapeResult(false, null, Warning: "Invalid URL. Must start with http:// or https://.");
        }

        try
        {
            if (await IsPrivateOrLocalHostAsync(uri.Host, cancellationToken))
            {
                _logger.LogWarning("Blocked job URL scrape targeting private/loopback host: {Host}", uri.Host);
                return new JobPageScrapeResult(false, null, Warning: "Target host is blocked for security reasons.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "DNS lookup failed for job URL {Url}", url);
            return new JobPageScrapeResult(false, null, Warning: $"Could not resolve host '{uri.Host}'.");
        }

        var (httpText, hasJobPostingLd, httpWarning) = await TryFetchViaHttpAsync(uri, cancellationToken);

        // If HTTP already returned substantial text or structured JobPosting JSON-LD, use it immediately.
        if (!string.IsNullOrWhiteSpace(httpText) &&
            (hasJobPostingLd || httpText.Length >= MinRichHttpTextChars))
        {
            return new JobPageScrapeResult(true, Truncate(httpText, MaxExtractedChars), UsedMethod: "HTTP");
        }

        // Fall back to headless Chromium for JS-rendered job boards (SPAs, React/Next.js portals, etc.).
        var (browserText, browserWarning) = await TryFetchViaPlaywrightAsync(uri, cancellationToken);
        if (!string.IsNullOrWhiteSpace(browserText) &&
            browserText.Length > (httpText?.Length ?? 0))
        {
            return new JobPageScrapeResult(true, Truncate(browserText, MaxExtractedChars), UsedMethod: "HeadlessBrowser");
        }

        if (!string.IsNullOrWhiteSpace(httpText))
        {
            return new JobPageScrapeResult(
                true,
                Truncate(httpText, MaxExtractedChars),
                UsedMethod: "HTTP",
                Warning: browserWarning);
        }

        var combinedWarning = browserWarning ?? httpWarning ?? "The page did not return readable job listing content.";
        return new JobPageScrapeResult(false, null, Warning: combinedWarning);
    }

    private async Task<(string? Text, bool HasJobPostingLd, string? Warning)> TryFetchViaHttpAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            request.Headers.TryAddWithoutValidation(
                "Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,text/plain;q=0.8");
            request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            // Guard against redirects to internal/private hosts.
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is not null &&
                !finalUri.Host.Equals(uri.Host, StringComparison.OrdinalIgnoreCase) &&
                await IsPrivateOrLocalHostAsync(finalUri.Host, cancellationToken))
            {
                return (null, false, "Redirect target host is blocked for security reasons.");
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Job URL {Url} returned HTTP {StatusCode}.", uri, (int)response.StatusCode);
                return (null, false, $"Site returned HTTP {(int)response.StatusCode}.");
            }

            var rawHtml = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(rawHtml))
                return (null, false, "Site returned an empty response.");

            if (rawHtml.Length > MaxResponseChars)
                rawHtml = rawHtml[..MaxResponseChars];

            return ExtractStructuredContentFromHtml(rawHtml);
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "HTTP job URL fetch failed for {Url}", uri);
            return (null, false, $"HTTP fetch failed: {ex.Message}");
        }
    }

    private async Task<(string? Text, string? Warning)> TryFetchViaPlaywrightAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        try
        {
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                Args = ["--no-sandbox", "--disable-setuid-sandbox"]
            });

            var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                UserAgent =
                    "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 }
            });

            var page = await context.NewPageAsync();

            try
            {
                await page.GotoAsync(uri.ToString(), new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.NetworkIdle,
                    Timeout = 15_000
                });
            }
            catch (TimeoutException)
            {
                // Many job boards keep analytics/chat sockets open; wait briefly and harvest what rendered.
                await page.WaitForTimeoutAsync(1_500);
            }

            // Re-validate final navigated URL host against SSRF.
            if (Uri.TryCreate(page.Url, UriKind.Absolute, out var finalUri) &&
                !finalUri.Host.Equals(uri.Host, StringComparison.OrdinalIgnoreCase) &&
                await IsPrivateOrLocalHostAsync(finalUri.Host, cancellationToken))
            {
                return (null, "Browser redirect target host is blocked.");
            }

            var title = await page.TitleAsync();
            var ldBlocks = await page.EvaluateAsync<string[]>(
                "() => Array.from(document.querySelectorAll('script[type=\"application/ld+json\"]')).map(el => el.textContent || '').filter(t => t.trim().length > 0)");
            var bodyText = await page.EvaluateAsync<string>(
                "() => (document.body && document.body.innerText) ? document.body.innerText : ''");

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(title))
                sb.AppendLine($"Page Title: {title.Trim()}");

            foreach (var ld in ldBlocks.Take(3))
            {
                var trimmedLd = ld.Trim();
                if (trimmedLd.Length > 0 && trimmedLd.Length <= 8000)
                {
                    sb.AppendLine("=== STRUCTURED JSON-LD ===");
                    sb.AppendLine(trimmedLd);
                }
            }

            if (!string.IsNullOrWhiteSpace(bodyText))
            {
                var normalized = MultiBlankLinesRegex().Replace(bodyText.Trim(), "\n\n");
                sb.AppendLine("=== PAGE CONTENT ===");
                sb.AppendLine(normalized);
            }

            var combined = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(combined)
                ? (null, "Headless browser rendered no readable text.")
                : (combined, null);
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "Playwright job URL fetch failed for {Url}", uri);
            return (null, $"Headless browser fallback unavailable ({ex.Message}).");
        }
    }

    private static (string? Text, bool HasJobPostingLd, string? Warning) ExtractStructuredContentFromHtml(string rawHtml)
    {
        var sb = new StringBuilder();
        var hasJobPostingLd = false;

        // 1. Page title
        var titleMatch = TitleTagRegex().Match(rawHtml);
        if (titleMatch.Success)
        {
            var title = CollapseWhitespaceRegex().Replace(WebUtility.HtmlDecode(titleMatch.Groups[1].Value), " ").Trim();
            if (!string.IsNullOrWhiteSpace(title))
                sb.AppendLine($"Page Title: {title}");
        }

        // 2. Useful meta tags (og:title, og:site_name, description, og:description)
        foreach (Match meta in MetaTagRegex().Matches(rawHtml))
        {
            var tag = meta.Value;
            var key = ExtractAttr(tag, "property") ?? ExtractAttr(tag, "name");
            var content = ExtractAttr(tag, "content");
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(content))
                continue;

            if (key.Equals("og:title", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("og:site_name", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("description", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("og:description", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"Meta[{key}]: {WebUtility.HtmlDecode(content).Trim()}");
            }
        }

        // 3. Structured JSON-LD blocks (especially JobPosting schemas)
        var ldCount = 0;
        foreach (Match ldMatch in JsonLdRegex().Matches(rawHtml))
        {
            var json = ldMatch.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(json) || json.Length > 10_000)
                continue;

            if (json.Contains("JobPosting", StringComparison.OrdinalIgnoreCase))
                hasJobPostingLd = true;

            if (ldCount < 3)
            {
                sb.AppendLine("=== STRUCTURED JSON-LD ===");
                sb.AppendLine(json);
                ldCount++;
            }
        }

        // 4. Clean visible body text
        var cleaned = StripScriptsAndStylesRegex().Replace(rawHtml, " ");
        cleaned = BlockTagBreakRegex().Replace(cleaned, "\n");
        cleaned = StripHtmlTagsRegex().Replace(cleaned, " ");
        cleaned = WebUtility.HtmlDecode(cleaned);
        cleaned = HorizontalWhitespaceRegex().Replace(cleaned, " ");
        cleaned = MultiBlankLinesRegex().Replace(cleaned, "\n\n").Trim();

        if (!string.IsNullOrWhiteSpace(cleaned))
        {
            sb.AppendLine("=== PAGE CONTENT ===");
            sb.AppendLine(cleaned);
        }

        var combined = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(combined)
            ? (null, false, "Could not extract text from HTML.")
            : (combined, hasJobPostingLd, null);
    }

    private static string? ExtractAttr(string tag, string attrName)
    {
        var match = Regex.Match(
            tag,
            $@"\b{attrName}\s*=\s*(?:""([^""]*)""|'([^']*)')",
            RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        return !string.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
    }

    private static string Truncate(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..maxChars];

    private static async Task<bool> IsPrivateOrLocalHostAsync(string host, CancellationToken cancellationToken)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            return true;

        var addresses = IPAddress.TryParse(host, out var parsed)
            ? [parsed]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);

        foreach (var addr in addresses)
        {
            if (IPAddress.IsLoopback(addr))
                return true;

            var bytes = addr.GetAddressBytes();
            if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
            {
                if (bytes[0] == 10 ||
                    bytes[0] == 127 ||
                    (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                    (bytes[0] == 192 && bytes[1] == 168) ||
                    (bytes[0] == 169 && bytes[1] == 254))
                    return true;
            }
            else if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                if (addr.IsIPv6LinkLocal || addr.IsIPv6SiteLocal || addr.IsIPv6UniqueLocal)
                    return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"<title\b[^>]*>([\s\S]*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TitleTagRegex();

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MetaTagRegex();

    [GeneratedRegex(@"<script\b[^>]*type\s*=\s*[""']application/ld\+json[""'][^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JsonLdRegex();

    [GeneratedRegex(@"<(script|style|noscript|svg|head)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StripScriptsAndStylesRegex();

    [GeneratedRegex(@"</?(p|div|li|br|h[1-6]|tr|section|article)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BlockTagBreakRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex StripHtmlTagsRegex();

    [GeneratedRegex(@"[ \t]+", RegexOptions.Compiled)]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}", RegexOptions.Compiled)]
    private static partial Regex MultiBlankLinesRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex CollapseWhitespaceRegex();
}
