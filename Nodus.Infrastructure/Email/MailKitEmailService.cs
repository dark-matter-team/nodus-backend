using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;

namespace Nodus.Infrastructure.Email;

public class MailKitEmailService(
    IOptions<SmtpSettings> smtpOptions,
    Func<ISmtpClient> smtpClientFactory) : ISmtpEmailSender
{
    private readonly SmtpSettings _settings = smtpOptions.Value;
    private readonly Func<ISmtpClient> _smtpClientFactory = smtpClientFactory;

    public async Task SendEmailAsync(
        string toEmail,
        string subject,
        string body,
        bool isHtml = false,
        CancellationToken cancellationToken = default)
    {
        var fromAddress = string.IsNullOrWhiteSpace(_settings.FromEmail)
            ? _settings.Username
            : _settings.FromEmail;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Nodus", fromAddress));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.Body = new TextPart(isHtml ? TextFormat.Html : TextFormat.Plain)
        {
            Text = body
        };

        using var client = _smtpClientFactory();

        await client.ConnectAsync(
            _settings.Host,
            _settings.Port,
            SecureSocketOptions.Auto,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(_settings.Username))
        {
            await client.AuthenticateAsync(_settings.Username, _settings.Password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, CancellationToken.None);
    }
}