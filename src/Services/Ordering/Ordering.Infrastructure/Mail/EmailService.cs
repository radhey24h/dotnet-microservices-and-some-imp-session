using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ordering.Application.Contracts.Infrastructure;
using Ordering.Application.Models;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Ordering.Infrastructure.Mail;

public class EmailService(IOptions<EmailSettings> mailSettings, ILogger<EmailService> logger) : IEmailService
{
    private readonly EmailSettings _settings = mailSettings.Value;

    public async Task<bool> SendEmail(Email email)
    {
        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            logger.LogWarning("EmailSettings:ApiKey is not configured; skipping e-mail '{Subject}'", email.Subject);
            return false;
        }

        var client = new SendGridClient(_settings.ApiKey);
        var from = new EmailAddress(_settings.FromAddress, _settings.FromName);
        var message = MailHelper.CreateSingleEmail(from, new EmailAddress(email.To), email.Subject, email.Body, email.Body);

        var response = await client.SendEmailAsync(message);

        if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK)
        {
            logger.LogInformation("E-mail '{Subject}' sent", email.Subject);
            return true;
        }

        logger.LogError("Sending e-mail '{Subject}' failed with status {StatusCode}", email.Subject, (int)response.StatusCode);
        return false;
    }
}
