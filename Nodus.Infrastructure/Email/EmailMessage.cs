namespace Nodus.Infrastructure.Email;

public sealed record EmailMessage(
    string ToEmail,
    string Subject,
    string Body,
    bool IsHtml = false);