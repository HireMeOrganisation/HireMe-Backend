using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using FluentEmail.Core;
using FluentEmail.Core.Models;
using Hangfire;
using HireMe.Helpers;

namespace HireMe.Services.Email;

/// <summary>
/// Provides email-sending functionality using FluentEmail with optional inline HireMe! logo embedding.
/// </summary>
[Service]
[Autowire]
public partial class EmailService
{
    private readonly IFluentEmail _email;
    private readonly ILogger<EmailService> _logger;
    private readonly IConfiguration _configuration;

    public EmailService(IFluentEmail email, ILogger<EmailService> logger, IConfiguration configuration)
    {
        _email = email;
        _logger = logger;
        _configuration = configuration;
    }

    public bool IsEmailEnabled => _configuration.GetValue<bool>("Email:Enable");

    /// <summary>
    /// Sends an HTML email asynchronously, optionally attaching the HireMe! logo inline as <c>cid:hireme-logo</c>.
    /// </summary>
    public async Task SendEmailAsync(string to, string subject, string body, bool embedLogo = false)
    {
        if (!IsEmailEnabled)
        {
            _logger.LogWarning("Email sending is disabled. Skipping email to {to} with subject {subject}", to, subject);
            return;
        }

        _logger.LogInformation("Sending email to {to} with subject {subject}", to, subject);

        var email = _email
            .To(to)
            .Subject(subject)
            .Body(body, isHtml: true);

        MemoryStream? logoStream = null;
        try
        {
            if (embedLogo)
            {
                var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");
                if (File.Exists(logoPath))
                {
                    logoStream = new MemoryStream(await File.ReadAllBytesAsync(logoPath));
                    email.Attach(new Attachment
                    {
                        Data = logoStream,
                        ContentType = "image/png",
                        Filename = "logo.png",
                        IsInline = true,
                        ContentId = EmailTemplates.LogoContentId
                    });
                }
                else
                {
                    _logger.LogWarning("Inline email logo not found at {LogoPath}", logoPath);
                }
            }

            await email.SendAsync();
        }
        finally
        {
            if (logoStream is not null)
                await logoStream.DisposeAsync();
        }
    }

    /// <summary>
    /// Enqueues an email to be sent asynchronously using Hangfire.
    /// </summary>
    public async Task EnqueueEmailAsync(string to, string subject, string body, bool embedLogo = false)
    {
        var (success, errorMessage) = await Try.Invoke(() =>
        {
            if (!IsEmailEnabled)
            {
                _logger.LogWarning("Email sending is disabled. Skipping email to {to} with subject {subject}", to,
                    subject);
                return Task.CompletedTask;
            }

            _logger.LogInformation("Enqueuing email to {to} with subject {subject}", to, subject);

            BackgroundJob.Enqueue(() => SendEmailAsync(to, subject, body, embedLogo));

            return Task.CompletedTask;
        });

        if (!success)
            _logger.LogError("Failed to enqueue email to {to} with subject {subject}. Error: {errorMessage}", to, subject, errorMessage);
    }
}
