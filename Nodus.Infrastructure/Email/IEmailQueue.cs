namespace Nodus.Infrastructure.Email;

public interface IEmailQueue
{
    ValueTask EnqueueAsync(EmailMessage message, CancellationToken cancellationToken = default);
    IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken cancellationToken);
}