using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;
using Nodus.Infrastructure.Email;

namespace Nodus.Api.Tests;

public sealed class MailKitEmailServiceTests
{
    [Fact]
    public async Task SendEmailAsync_ConnectsAuthenticatesSendsAndDisconnects()
    {
        var smtpMock = new Mock<ISmtpClient>();
        MimeMessage? sentMessage = null;

        smtpMock
            .Setup(c => c.SendAsync(It.IsAny<ISendRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ISendRequest, CancellationToken>((req, _) => sentMessage = req.Message);

        var settings = Options.Create(new SmtpSettings
        {
            Host = "smtp.test.local",
            Port = 587,
            Username = "sender@test.local",
            Password = "secret",
            FromEmail = "noreply@test.local"
        });

        var service = new MailKitEmailService(settings, () => smtpMock.Object);

        await service.SendEmailAsync("user@example.com", "Reset Code", "123456", isHtml: false);

        smtpMock.Verify(c => c.ConnectAsync("smtp.test.local", 587, SecureSocketOptions.Auto, It.IsAny<CancellationToken>()), Times.Once);
        smtpMock.Verify(c => c.AuthenticateAsync("sender@test.local", "secret", It.IsAny<CancellationToken>()), Times.Once);
        smtpMock.Verify(c => c.SendAsync(It.IsAny<ISendRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        smtpMock.Verify(c => c.DisconnectAsync(true, CancellationToken.None), Times.Once);
        smtpMock.Verify(c => c.Dispose(), Times.Once);

        Assert.NotNull(sentMessage);
        Assert.Equal("Reset Code", sentMessage!.Subject);
        Assert.Equal("user@example.com", sentMessage.To.Mailboxes.Single().Address);
        Assert.Equal("noreply@test.local", sentMessage.From.Mailboxes.Single().Address);
        Assert.Equal("123456", sentMessage.TextBody);
    }

    [Fact]
    public async Task SendEmailAsync_SkipsAuthenticate_WhenUsernameIsEmpty()
    {
        var smtpMock = new Mock<ISmtpClient>();
        var settings = Options.Create(new SmtpSettings
        {
            Host = "smtp.test.local",
            Port = 25,
            Username = "",
            FromEmail = "noreply@test.local"
        });

        var service = new MailKitEmailService(settings, () => smtpMock.Object);

        await service.SendEmailAsync("user@example.com", "Hello", "<b>Hi</b>", isHtml: true);

        smtpMock.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        smtpMock.Verify(c => c.SendAsync(It.IsAny<ISendRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        smtpMock.Verify(c => c.Dispose(), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_PropagatesExceptionAndDisposesClient_WhenSendFails()
    {
        var smtpMock = new Mock<ISmtpClient>();
        smtpMock
            .Setup(c => c.SendAsync(It.IsAny<ISendRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP error"));

        var settings = Options.Create(new SmtpSettings
        {
            Host = "smtp.test.local",
            Port = 587,
            Username = "sender@test.local",
            Password = "secret",
            FromEmail = "noreply@test.local"
        });

        var service = new MailKitEmailService(settings, () => smtpMock.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendEmailAsync("user@example.com", "Reset Code", "123456"));

        smtpMock.Verify(c => c.Dispose(), Times.Once);
    }
}