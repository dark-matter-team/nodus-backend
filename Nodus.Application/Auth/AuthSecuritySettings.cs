namespace Nodus.Application.Auth;

public sealed class AuthSecuritySettings
{
    public const string SectionName = "AuthSecurity";

    public int MaxPasswordResetFailedAttempts { get; set; } = 5;
}