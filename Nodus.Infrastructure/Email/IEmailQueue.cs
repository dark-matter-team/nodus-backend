namespace Nodus.Infrastructure.Email;

public interface IEmailQueue
{
    bool TryEnqueue(EmailMessage message);
    IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken cancellationToken);
}