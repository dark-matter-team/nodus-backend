using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Nodus.Application.Exceptions;
using Nodus.Application.Generations;
using Nodus.Domain.Entities;
using Nodus.Domain.Enums;

namespace Nodus.Api.Tests;

public sealed class GenerationLimiterTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(Now);
    private User _user = null!;
    private User _otherUser = null!;

    public async Task InitializeAsync()
    {
        _user = await _database.AddUserAsync("user");
        _otherUser = await _database.AddUserAsync("other");
    }

    public Task DisposeAsync()
    {
        _database.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task EnsureWithinDailyLimitsAsync_WithinLimit_Succeeds()
    {
        await _database.AddGenerationAsync(_user, GenerationStatus.Completed, Now.UtcDateTime);

        await using var db = _database.CreateContext();
        var limiter = CreateLimiter(db, dailyPerUser: 2, globalDaily: 5);

        await limiter.EnsureWithinDailyLimitsAsync(_user.Id);
    }

    [Fact]
    public async Task EnsureWithinDailyLimitsAsync_WhenUserDailyLimitReached_ThrowsTooManyRequests()
    {
        await _database.AddGenerationAsync(_user, GenerationStatus.Completed, Now.UtcDateTime);
        await _database.AddGenerationAsync(_user, GenerationStatus.Cancelled, Now.UtcDateTime);

        await using var db = _database.CreateContext();
        var limiter = CreateLimiter(db, dailyPerUser: 2, globalDaily: 10);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            limiter.EnsureWithinDailyLimitsAsync(_user.Id));
    }

    [Fact]
    public async Task EnsureWithinDailyLimitsAsync_WhenGlobalDailyLimitReached_ThrowsTooManyRequests()
    {
        await _database.AddGenerationAsync(_user, GenerationStatus.Completed, Now.UtcDateTime);
        await _database.AddGenerationAsync(_user, GenerationStatus.Cancelled, Now.UtcDateTime);

        await using var db = _database.CreateContext();
        var limiter = CreateLimiter(db, dailyPerUser: 5, globalDaily: 2);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            limiter.EnsureWithinDailyLimitsAsync(_otherUser.Id));
    }

    [Fact]
    public async Task EnsureWithinDailyLimitsAsync_ResetsOnNextUtcDay()
    {
        await _database.AddGenerationAsync(_user, GenerationStatus.Completed, Now.UtcDateTime);

        await using var db = _database.CreateContext();
        var limiter = CreateLimiter(db, dailyPerUser: 1, globalDaily: 1);

        await Assert.ThrowsAsync<TooManyRequestsException>(() =>
            limiter.EnsureWithinDailyLimitsAsync(_user.Id));

        // Advance past 00:00 UTC of the next day (Now is 10:00 UTC, +14h = next day 00:00 UTC).
        _time.Advance(TimeSpan.FromHours(14));

        await limiter.EnsureWithinDailyLimitsAsync(_user.Id);
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(-1, 200)]
    [InlineData(10, 0)]
    [InlineData(10, -5)]
    public void GenerationOptions_InvalidDailyLimits_FailValidation(int dailyPerUser, int globalDaily)
    {
        var options = new GenerationOptions
        {
            DailyLimitPerUser = dailyPerUser,
            GlobalDailyLimit = globalDaily
        };

        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        Assert.False(isValid);
    }

    private GenerationLimiter CreateLimiter(
        Nodus.Api.Data.AppDbContext db,
        int dailyPerUser,
        int globalDaily) =>
        new(
            db,
            _time,
            Options.Create(new GenerationOptions
            {
                DailyLimitPerUser = dailyPerUser,
                GlobalDailyLimit = globalDaily
            }));
}