using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nodus.Application.Interfaces;

namespace Nodus.Infrastructure.Email;

public static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddEmailServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<SmtpSettings>()
            .Bind(configuration.GetSection(SmtpSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<EmailQueueOptions>()
            .Bind(configuration.GetSection(EmailQueueOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<Func<ISmtpClient>>(sp =>
        {
            var timeoutMs = sp.GetRequiredService<IOptions<SmtpSettings>>().Value.TimeoutMs;
            return () => new SmtpClient { Timeout = timeoutMs };
        });

        services.AddSingleton<IEmailQueue, ChannelEmailQueue>();
        services.AddSingleton<ISmtpEmailSender, MailKitEmailService>();
        services.AddSingleton<IEmailService, QueuedEmailService>();
        services.AddHostedService<EmailBackgroundService>();

        return services;
    }
}