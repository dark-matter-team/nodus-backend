namespace Nodus.Infrastructure.Email;

public interface ISmtpEmailSender
{
    Task SendEmailAsync(
        string toEmail,
        string subject,
        string body,
        bool isHtml = false,
        CancellationToken cancellationToken = default);
}