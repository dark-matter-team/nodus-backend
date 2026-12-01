using Moq;
using Nodus.Infrastructure.Email;

namespace Nodus.Api.Tests;

public sealed class QueuedEmailServiceTests
{
    [Fact]
    public async Task SendEmailAsync_EnqueuesMessageWithExpectedFields()
    {
        var queueMock = new Mock<IEmailQueue>();
        EmailMessage? capturedMessage = null;

        queueMock
            .Setup(q => q.EnqueueAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .Returns(ValueTask.CompletedTask);

        var service = new QueuedEmailService(queueMock.Object);

        await service.SendEmailAsync(
            "user@example.com",
            "Welcome",
            "<h1>Hello</h1>",
            isHtml: true);

        Assert.NotNull(capturedMessage);
        Assert.Equal("user@example.com", capturedMessage.ToEmail);
        Assert.Equal("Welcome", capturedMessage.Subject);
        Assert.Equal("<h1>Hello</h1>", capturedMessage.Body);
        Assert.True(capturedMessage.IsHtml);

        queueMock.Verify(
            q => q.EnqueueAsync(It.IsAny<EmailMessage>(), CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_IgnoresCallerCancellationToken_AndPassesNone()
    {
        var queueMock = new Mock<IEmailQueue>();
        queueMock
            .Setup(q => q.EnqueueAsync(It.IsAny<EmailMessage>(), CancellationToken.None))
            .Returns(ValueTask.CompletedTask);

        var service = new QueuedEmailService(queueMock.Object);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await service.SendEmailAsync(
            "user@example.com",
            "Reset Code",
            "123456",
            cancellationToken: cts.Token);

        queueMock.Verify(
            q => q.EnqueueAsync(It.IsAny<EmailMessage>(), CancellationToken.None),
            Times.Once);
    }
}