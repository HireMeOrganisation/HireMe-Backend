using System.Net;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;

namespace HireMe.Services.CvGeneration;

/// <summary>
/// Best-effort fetcher that extracts clean readable text from an employer/job posting URL
/// while blocking private/loopback addresses to prevent SSRF.
/// </summary>
[Service]
[Autowire]
public partial class JobPageScraperService
{
    private const int MaxResponseChars = 512_000;
    private const int MaxExtractedChars = 8_000;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<JobPageScraperService> _logger;

    public JobPageScraperService(IHttpClientFactory httpClientFactory, ILogger<JobPageScraperService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string?> TryFetchJobTextAsync(string? url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            _logger.LogDebug("Skipping job scrape for invalid URL: {Url}", url);
            return null;
        }

        try
        {
            if (await IsPrivateOrLocalHostAsync(uri.Host, cancellationToken))
            {
                _logger.LogWarning("Blocked job URL scrape targeting private/loopback host: {Host}", uri.Host);
                return null;
            }

            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (compatible; HireMe-JobFetcher/1.0)");
            request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,text/plain;q=0.9");

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Job URL {Url} returned HTTP {StatusCode}; skipping scrape.", url, (int)response.StatusCode);
                return null;
            }

            var rawHtml = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(rawHtml))
                return null;

            if (rawHtml.Length > MaxResponseChars)
                rawHtml = rawHtml[..MaxResponseChars];

            var cleaned = StripScriptsAndStylesRegex().Replace(rawHtml, " ");
            cleaned = StripHtmlTagsRegex().Replace(cleaned, " ");
            cleaned = WebUtility.HtmlDecode(cleaned);
            cleaned = CollapseWhitespaceRegex().Replace(cleaned, " ").Trim();

            if (string.IsNullOrWhiteSpace(cleaned))
                return null;

            return cleaned.Length > MaxExtractedChars ? cleaned[..MaxExtractedChars] : cleaned;
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "Best-effort job URL fetch failed for {Url}; continuing with manual job description.", url);
            return null;
        }
    }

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

    [GeneratedRegex(@"<(script|style|noscript|svg|head)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StripScriptsAndStylesRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex StripHtmlTagsRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex CollapseWhitespaceRegex();
}
