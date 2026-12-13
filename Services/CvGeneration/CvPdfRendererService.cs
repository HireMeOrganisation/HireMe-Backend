using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using Microsoft.Playwright;

namespace HireMe.Services.CvGeneration;

/// <summary>
/// Renders self-contained HTML+CSS CVs to A4 PDFs using headless Chromium via Microsoft.Playwright.
/// </summary>
[Service]
[Autowire]
public partial class CvPdfRendererService
{
    private readonly ILogger<CvPdfRendererService> _logger;

    public CvPdfRendererService(ILogger<CvPdfRendererService> logger)
    {
        _logger = logger;
    }

    public async Task<(byte[]? PdfBytes, string? Warning)> RenderHtmlToPdfAsync(
        string html,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(html))
            return (null, "No HTML content available to render.");

        try
        {
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                Args = ["--no-sandbox", "--disable-setuid-sandbox"]
            });

            var page = await browser.NewPageAsync();
            await page.SetViewportSizeAsync(794, 1123); // ~A4 at 96 DPI

            try
            {
                await page.SetContentAsync(html, new PageSetContentOptions
                {
                    WaitUntil = WaitUntilState.NetworkIdle,
                    Timeout = 15_000
                });
            }
            catch (TimeoutException)
            {
                // Fall back cleanly if an external font CDN is slow or offline.
                await page.SetContentAsync(html, new PageSetContentOptions
                {
                    WaitUntil = WaitUntilState.Load,
                    Timeout = 10_000
                });
            }

            await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Print });

            var pdfBytes = await page.PdfAsync(new PagePdfOptions
            {
                Format = "A4",
                PrintBackground = true,
                PreferCSSPageSize = true,
                Margin = new Margin
                {
                    Top = "0",
                    Right = "0",
                    Bottom = "0",
                    Left = "0"
                }
            });

            return (pdfBytes, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Playwright PDF rendering failed. Ensure Chromium is installed via 'pwsh bin/Debug/net10.0/playwright.ps1 install chromium'.");
            return (null,
                $"PDF rendering unavailable ({ex.Message}). HTML preview is ready and can be printed to PDF from your browser.");
        }
    }
}
