using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Nodus.Infrastructure.Email;

namespace Nodus.Api.Tests;

public sealed class EmailBackgroundServiceTests
{
    private static readonly EmailMessage SampleMessage = new(
        "user@example.com",
        "Reset Code",
        "Your code is 123456");

    [Fact]
    public async Task ExecuteAsync_SendsQueuedEmail_OnFirstAttempt()
    {
        var options = Options.Create(new EmailQueueOptions { Capacity = 10, MaxRetries = 3, InitialRetryDelayMs = 0 });
        var queue = new ChannelEmailQueue(options);
        var emailServiceMock = new Mock<ISmtpEmailSender>();
        var loggerMock = new Mock<ILogger<EmailBackgroundService>>();
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        emailServiceMock
            .Setup(s => s.SendEmailAsync(
                SampleMessage.ToEmail,
                SampleMessage.Subject,
                SampleMessage.Body,
                SampleMessage.IsHtml,
                It.IsAny<CancellationToken>()))
            .Callback(() => sent.TrySetResult())
            .Returns(Task.CompletedTask);

        using var worker = new EmailBackgroundService(queue, emailServiceMock.Object, options, loggerMock.Object);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(queue.TryEnqueue(SampleMessage));
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await worker.StopAsync(CancellationToken.None);

        emailServiceMock.Verify(
            s => s.SendEmailAsync(
                SampleMessage.ToEmail,
                SampleMessage.Subject,
                SampleMessage.Body,
                SampleMessage.IsHtml,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_RetriesOnTransientFailure_AndSucceeds()
    {
        var options = Options.Create(new EmailQueueOptions { Capacity = 10, MaxRetries = 3, InitialRetryDelayMs = 0 });
        var queue = new ChannelEmailQueue(options);
        var emailServiceMock = new Mock<ISmtpEmailSender>();
        var loggerMock = new Mock<ILogger<EmailBackgroundService>>();
        var attempts = 0;
        var succeeded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        emailServiceMock
            .Setup(s => s.SendEmailAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                attempts++;
                if (attempts < 3)
                    return Task.FromException(new InvalidOperationException("Temporary SMTP error"));

                succeeded.TrySetResult();
                return Task.CompletedTask;
            });

        using var worker = new EmailBackgroundService(queue, emailServiceMock.Object, options, loggerMock.Object);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(queue.TryEnqueue(SampleMessage));
        await succeeded.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(3, attempts);
        loggerMock.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAsync_LogsErrorAndDoesNotCrash_AfterMaxRetriesExhausted()
    {
        var options = Options.Create(new EmailQueueOptions { Capacity = 10, MaxRetries = 3, InitialRetryDelayMs = 0 });
        var queue = new ChannelEmailQueue(options);
        var emailServiceMock = new Mock<ISmtpEmailSender>();
        var loggerMock = new Mock<ILogger<EmailBackgroundService>>();
        var errorLogged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        emailServiceMock
            .Setup(s => s.SendEmailAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Permanent SMTP failure"));

        loggerMock
            .Setup(l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(() => errorLogged.TrySetResult());

        using var worker = new EmailBackgroundService(queue, emailServiceMock.Object, options, loggerMock.Object);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(queue.TryEnqueue(SampleMessage));
        await errorLogged.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await worker.StopAsync(CancellationToken.None);

        emailServiceMock.Verify(
            s => s.SendEmailAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }
}