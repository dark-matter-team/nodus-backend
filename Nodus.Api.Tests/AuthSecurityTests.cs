using System.Reflection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Nodus.Api.Controllers;
using Nodus.Api.Data;
using Nodus.Application.Exceptions;
using Nodus.Api.Middleware;
using Nodus.Application.Interfaces;
using Nodus.Domain.Entities;
using Nodus.Application.Auth;
using Nodus.Infrastructure.Auth;

namespace Nodus.Api.Tests;

public class AuthSecurityTests
{
    private const string ValidCode = "123456";
    private const string WrongCode = "000000";

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static AuthService CreateAuthService(AppDbContext dbContext, int maxFailedAttempts = 3)
    {
        var jwtOptions = Options.Create(new JwtSettings
        {
            Secret = "test-secret-key-with-at-least-32-characters",
            Issuer = "NodusApi",
            Audience = "NodusClient",
            ExpiresMinutes = 60
        });
        var googleOptions = Options.Create(new GoogleSettings());
        var emailService = new Mock<IEmailService>();
        var securityOptions = Options.Create(new AuthSecuritySettings
        {
            MaxPasswordResetFailedAttempts = maxFailedAttempts
        });

        return new AuthService(
            dbContext,
            new JwtTokenGenerator(jwtOptions),
            new GoogleTokenValidator(googleOptions),
            new BcryptPasswordHasher(),
            emailService.Object,
            securityOptions);
    }

    private static async Task<User> SeedUserWithResetCodeAsync(AppDbContext dbContext, string email = "user@example.com")
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            Nickname = "testuser",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPassword123"),
            CreatedAt = DateTime.UtcNow,
            PasswordResetCodeHash = BCrypt.Net.BCrypt.HashPassword(ValidCode),
            PasswordResetCodeExpiresAt = DateTime.UtcNow.AddMinutes(15),
            PasswordResetFailedAttempts = 0,
            TokenVersion = 1
        };

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task VerifyResetCode_IncrementsFailedAttempts_AndInvalidatesCodeAtLimit()
    {
        await using var db = CreateDbContext();
        await SeedUserWithResetCodeAsync(db);
        var service = CreateAuthService(db, maxFailedAttempts: 3);

        await Assert.ThrowsAsync<ValidationException>(() => service.VerifyResetCodeAsync("user@example.com", WrongCode));
        var user = await db.Users.SingleAsync();
        Assert.Equal(1, user.PasswordResetFailedAttempts);
        Assert.NotNull(user.PasswordResetCodeHash);

        await Assert.ThrowsAsync<ValidationException>(() => service.VerifyResetCodeAsync("user@example.com", WrongCode));
        user = await db.Users.SingleAsync();
        Assert.Equal(2, user.PasswordResetFailedAttempts);
        Assert.NotNull(user.PasswordResetCodeHash);

        await Assert.ThrowsAsync<ValidationException>(() => service.VerifyResetCodeAsync("user@example.com", WrongCode));
        user = await db.Users.SingleAsync();
        Assert.Equal(3, user.PasswordResetFailedAttempts);
        Assert.Null(user.PasswordResetCodeHash);
        Assert.Null(user.PasswordResetCodeExpiresAt);

        await Assert.ThrowsAsync<ValidationException>(() => service.VerifyResetCodeAsync("user@example.com", ValidCode));
        await Assert.ThrowsAsync<ValidationException>(() => service.ResetPasswordAsync("user@example.com", ValidCode, "NewPassword123"));
    }

    [Fact]
    public async Task ResetPassword_WrongCode_IncrementsFailedAttempts_AndBlocksAfterLimit()
    {
        await using var db = CreateDbContext();
        await SeedUserWithResetCodeAsync(db);
        var service = CreateAuthService(db, maxFailedAttempts: 2);

        await Assert.ThrowsAsync<ValidationException>(() => service.ResetPasswordAsync("user@example.com", WrongCode, "NewPassword123"));
        await Assert.ThrowsAsync<ValidationException>(() => service.ResetPasswordAsync("user@example.com", WrongCode, "NewPassword123"));

        var user = await db.Users.SingleAsync();
        Assert.Equal(2, user.PasswordResetFailedAttempts);
        Assert.Null(user.PasswordResetCodeHash);

        await Assert.ThrowsAsync<ValidationException>(() => service.ResetPasswordAsync("user@example.com", ValidCode, "NewPassword123"));
    }

    [Fact]
    public async Task ResetPassword_ValidCodeBeforeLimit_SucceedsAndResetsAttempts()
    {
        await using var db = CreateDbContext();
        await SeedUserWithResetCodeAsync(db);
        var service = CreateAuthService(db, maxFailedAttempts: 3);

        await Assert.ThrowsAsync<ValidationException>(() => service.VerifyResetCodeAsync("user@example.com", WrongCode));

        await service.ResetPasswordAsync("user@example.com", ValidCode, "NewPassword123");

        var user = await db.Users.SingleAsync();
        Assert.Equal(0, user.PasswordResetFailedAttempts);
        Assert.Null(user.PasswordResetCodeHash);
        Assert.Null(user.PasswordResetCodeExpiresAt);
        Assert.Equal(2, user.TokenVersion);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewPassword123", user.PasswordHash));
    }

    [Fact]
    public void AddAppRateLimiters_BindsSettingsFromConfiguration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimits:Login:PermitLimit"] = "7",
                ["RateLimits:Login:WindowMinutes"] = "4",
                ["RateLimits:ForgotPassword:PermitLimit"] = "2",
                ["RateLimits:ForgotPassword:WindowMinutes"] = "20",
                ["RateLimits:VerifyResetCode:PermitLimit"] = "6",
                ["RateLimits:ResetPassword:PermitLimit"] = "8"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAppRateLimiters(config);

        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<IOptions<RateLimitSettings>>().Value;

        Assert.Equal(7, settings.Login.PermitLimit);
        Assert.Equal(4, settings.Login.WindowMinutes);
        Assert.Equal(2, settings.ForgotPassword.PermitLimit);
        Assert.Equal(20, settings.ForgotPassword.WindowMinutes);
        Assert.Equal(6, settings.VerifyResetCode.PermitLimit);
        Assert.Equal(8, settings.ResetPassword.PermitLimit);
    }

    [Theory]
    [InlineData(nameof(AuthController.Login), RateLimitPolicies.Login)]
    [InlineData(nameof(AuthController.ForgotPassword), RateLimitPolicies.ForgotPassword)]
    [InlineData(nameof(AuthController.VerifyResetCode), RateLimitPolicies.VerifyResetCode)]
    [InlineData(nameof(AuthController.ResetPassword), RateLimitPolicies.ResetPassword)]
    public void AuthController_Endpoints_HaveExpectedRateLimitPolicies(string methodName, string expectedPolicy)
    {
        var method = typeof(AuthController).GetMethod(methodName);
        Assert.NotNull(method);

        var attribute = method!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(expectedPolicy, attribute!.PolicyName);
    }
}   
