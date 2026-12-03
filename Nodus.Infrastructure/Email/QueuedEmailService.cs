using Microsoft.Extensions.Logging;
using Nodus.Application.Interfaces;

namespace Nodus.Infrastructure.Email;

public sealed class QueuedEmailService(
    IEmailQueue emailQueue,
    ILogger<QueuedEmailService> logger) : IEmailService
{
    public Task SendEmailAsync(
        string toEmail,
        string subject,
        string body,
        bool isHtml = false,
        CancellationToken cancellationToken = default)
    {
        var message = new EmailMessage(toEmail, subject, body, isHtml);

        if (!emailQueue.TryEnqueue(message))
        {
            logger.LogWarning(
                "Email queue is full. Dropping email with subject '{Subject}' to {Recipient}.",
                subject,
                toEmail);
        }

        return Task.CompletedTask;
    }
}