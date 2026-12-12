using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using FluentEmail.Core;
using Hangfire;
using HireMe.Helpers;

namespace HireMe.Services.Email;

/// <summary>
/// Provides email-sending functionality using FluentEmail.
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
    /// Sends an HTML email asynchronously.
    /// </summary>
    /// <param name="to">Recipient email address.</param>
    /// <param name="subject">Email subject line.</param>
    /// <param name="body">Email body content (sent as HTML).</param>
    /// <returns>A task that completes when the send operation finishes.</returns>
    public async Task SendEmailAsync(string to, string subject, string body)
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

        await email.SendAsync();
    }

    /// <summary>
    /// Enqueues an email to be sent asynchronously using Hangfire.
    /// </summary>
    /// <param name="to">Recipient email address.</param>
    /// <param name="subject">Email subject line.</param>
    /// <param name="body">Email body content (sent as HTML).</param>
    public async Task EnqueueEmailAsync(string to, string subject, string body)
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

            // Enqueue the email sending operation using Hangfire
            BackgroundJob.Enqueue(() => SendEmailAsync(to, subject, body));

            return Task.CompletedTask;
        });

        if (!success)
            _logger.LogError("Failed to enqueue email to {to} with subject {subject}. Error: {errorMessage}", to, subject, errorMessage);
    }
}