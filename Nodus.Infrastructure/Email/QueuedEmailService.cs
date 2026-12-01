using Nodus.Application.Interfaces;

namespace Nodus.Infrastructure.Email;

public sealed class QueuedEmailService(IEmailQueue emailQueue) : IEmailService
{
    public async Task SendEmailAsync(
        string toEmail,
        string subject,
        string body,
        bool isHtml = false,
        CancellationToken cancellationToken = default)
    {
        var message = new EmailMessage(toEmail, subject, body, isHtml);
        await emailQueue.EnqueueAsync(message, CancellationToken.None);
    }
}