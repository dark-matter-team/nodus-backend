using System.ComponentModel.DataAnnotations;

namespace Nodus.Infrastructure.Email;

public class SmtpSettings
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;

    [Range(1_000, 120_000)]
    public int TimeoutMs { get; set; } = 15_000;
}