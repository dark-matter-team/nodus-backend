using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
            .Setup(q => q.TryEnqueue(It.IsAny<EmailMessage>()))
            .Callback<EmailMessage>(msg => capturedMessage = msg)
            .Returns(true);

        var service = new QueuedEmailService(queueMock.Object, NullLogger<QueuedEmailService>.Instance);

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

        queueMock.Verify(q => q.TryEnqueue(It.IsAny<EmailMessage>()), Times.Once);
    }

    [Fact]
    public async Task SendEmailAsync_WhenQueueIsFull_LogsWarningAndReturnsWithoutThrowing()
    {
        var queueMock = new Mock<IEmailQueue>();
        queueMock.Setup(q => q.TryEnqueue(It.IsAny<EmailMessage>())).Returns(false);

        var loggerMock = new Mock<ILogger<QueuedEmailService>>();
        var service = new QueuedEmailService(queueMock.Object, loggerMock.Object);

        await service.SendEmailAsync("user@example.com", "Reset Code", "123456");

        loggerMock.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v != null && (v.ToString() ?? string.Empty).Contains("Email queue is full")),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public void ChannelEmailQueue_TryEnqueue_ReturnsFalseImmediatelyWhenFull()
    {
        var options = Options.Create(new EmailQueueOptions { Capacity = 1 });
        var queue = new ChannelEmailQueue(options);

        var first = queue.TryEnqueue(new EmailMessage("a@example.com", "S1", "B1", false));
        var second = queue.TryEnqueue(new EmailMessage("b@example.com", "S2", "B2", false));

        Assert.True(first);
        Assert.False(second);
    }
}