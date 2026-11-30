using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Nodus.Infrastructure.Email;

public sealed class EmailBackgroundService(
    IEmailQueue emailQueue,
    ISmtpEmailSender emailService,
    IOptions<EmailQueueOptions> options,
    ILogger<EmailBackgroundService> logger) : BackgroundService
{
    private readonly EmailQueueOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in emailQueue.ReadAllAsync(stoppingToken))
        {
            await SendWithRetryAsync(message, stoppingToken);
        }
    }

    private async Task SendWithRetryAsync(EmailMessage message, CancellationToken stoppingToken)
    {
        var maxRetries = Math.Max(1, _options.MaxRetries);
        var initialDelayMs = Math.Max(0, _options.InitialRetryDelayMs);

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                await emailService.SendEmailAsync(
                    message.ToEmail,
                    message.Subject,
                    message.Body,
                    message.IsHtml,
                    stoppingToken);

                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (attempt < maxRetries)
            {
                var delayMs = initialDelayMs * (1 << (attempt - 1));
                logger.LogWarning(
                    ex,
                    "Failed to send email to {ToEmail} (attempt {Attempt}/{MaxRetries}). Retrying in {DelayMs}ms.",
                    message.ToEmail,
                    attempt,
                    maxRetries,
                    delayMs);

                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, stoppingToken);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Failed to send email to {ToEmail} after {MaxRetries} attempts. Dropping message.",
                    message.ToEmail,
                    maxRetries);
            }
        }
    }
}