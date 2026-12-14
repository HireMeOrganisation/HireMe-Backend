using System.Net;

namespace HireMe.Services.Email;

/// <summary>
/// Produces responsive, email-client-compatible branded HTML templates matching HireMe!'s
/// navy (#1E275C) and gold (#9B842E) visual identity.
/// </summary>
public static class EmailTemplates
{
    public const string LogoContentId = "hireme-logo";

    public static string BuildPasswordResetEmail(string username, string resetToken, int expiryMinutes)
    {
        var safeUsername = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(username) ? "there" : username);
        var safeToken = WebUtility.HtmlEncode(resetToken);
        var expiryLabel = expiryMinutes == 1 ? "1 minute" : $"{expiryMinutes} minutes";
        var year = DateTime.UtcNow.Year;

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <meta name="color-scheme" content="light" />
              <title>HireMe! Password Recovery</title>
            </head>
            <body style="margin:0;padding:0;background-color:#EDEEF2;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#0B0C13;-webkit-font-smoothing:antialiased;">
              <!-- Hidden inbox preheader -->
              <div style="display:none;max-height:0;overflow:hidden;opacity:0;mso-hide:all;">
                Your HireMe! password recovery code is {safeToken} (valid for {expiryLabel}).
              </div>

              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="background-color:#EDEEF2;padding:36px 16px;">
                <tr>
                  <td align="center">
                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="max-width:560px;background-color:#FFFFFF;border-radius:12px;overflow:hidden;border:1px solid #D5D8E5;box-shadow:0 6px 24px rgba(19,25,58,0.10);">

                      <!-- Branded Header -->
                      <tr>
                        <td align="center" style="background-color:#1E275C;padding:28px 32px 24px 32px;border-bottom:4px solid #9B842E;">
                          <img src="cid:{LogoContentId}" alt="HireMe!" width="84" height="84" style="display:block;border:0;border-radius:10px;margin:0 auto 12px auto;" />
                          <div style="font-size:22px;font-weight:700;letter-spacing:0.6px;color:#FAFAFA;line-height:1.2;">
                            HireMe!
                          </div>
                          <div style="font-size:12px;font-weight:600;letter-spacing:1.6px;text-transform:uppercase;color:#C0B17B;margin-top:6px;">
                            Account Security
                          </div>
                        </td>
                      </tr>

                      <!-- Main Content -->
                      <tr>
                        <td style="padding:32px 36px 28px 36px;">
                          <h1 style="margin:0 0 12px 0;font-size:22px;font-weight:700;color:#13193A;line-height:1.3;">
                            Password Recovery Request
                          </h1>
                          <p style="margin:0 0 18px 0;font-size:15px;line-height:1.6;color:#3C3E4C;">
                            Hi <strong style="color:#0B0C13;">{safeUsername}</strong>,
                          </p>
                          <p style="margin:0 0 24px 0;font-size:15px;line-height:1.6;color:#3C3E4C;">
                            We received a request to reset the password for your <strong>HireMe!</strong> account.
                            Enter the recovery code below on the password reset page to set a new password:
                          </p>

                          <!-- Recovery Code Box -->
                          <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="margin:0 0 24px 0;">
                            <tr>
                              <td align="center" style="background-color:#F5F6FA;border:2px solid #9B842E;border-radius:10px;padding:22px 16px;">
                                <div style="font-size:11px;font-weight:700;letter-spacing:1.5px;text-transform:uppercase;color:#676876;margin-bottom:8px;">
                                  Your Recovery Code
                                </div>
                                <div style="font-family:'SFMono-Regular',Consolas,'Liberation Mono',Menlo,monospace;font-size:32px;font-weight:700;letter-spacing:8px;color:#1E275C;line-height:1.2;padding-left:8px;">
                                  {safeToken}
                                </div>
                                <div style="font-size:12px;color:#676876;margin-top:10px;">
                                  Expires in <strong style="color:#13193A;">{expiryLabel}</strong>
                                </div>
                              </td>
                            </tr>
                          </table>

                          <!-- Security Callout -->
                          <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="margin:0 0 8px 0;">
                            <tr>
                              <td style="background-color:#FAF8F0;border-left:4px solid #9B842E;border-radius:0 6px 6px 0;padding:12px 16px;">
                                <p style="margin:0;font-size:13px;line-height:1.55;color:#524A2A;">
                                  <strong>Didn&rsquo;t request this?</strong> You can safely ignore this email. Your password will not change unless this code is entered, and you should never share this code with anyone.
                                </p>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>

                      <!-- Footer -->
                      <tr>
                        <td align="center" style="background-color:#F7F8FB;border-top:1px solid #E2E4EE;padding:18px 28px;">
                          <p style="margin:0 0 4px 0;font-size:12px;color:#676876;">
                            Sent automatically by <strong style="color:#1E275C;">HireMe!</strong>
                          </p>
                          <p style="margin:0;font-size:11px;color:#8E91A4;">
                            &copy; {year} HireMe! &middot; Please do not reply to this automated security email.
                          </p>
                        </td>
                      </tr>

                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }
}
