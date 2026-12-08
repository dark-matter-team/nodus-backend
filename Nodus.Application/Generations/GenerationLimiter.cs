using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nodus.Application.Exceptions;
using Nodus.Application.Interfaces;

namespace Nodus.Application.Generations;

public sealed class GenerationLimiter(
    IAppDbContext db,
    TimeProvider time,
    IOptions<GenerationOptions> options) : IGenerationLimiter
{
    private readonly GenerationOptions _options = options.Value;

    public async Task EnsureWithinDailyLimitsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // Enforce per-user and global UTC daily quotas before queuing a new generation.
        var utcDayStart = time.GetUtcNow().UtcDateTime.Date;
        var utcDayEnd = utcDayStart.AddDays(1);

        var userDailyCount = await db.Generations.CountAsync(
            g => g.UserId == userId && g.CreatedAt >= utcDayStart && g.CreatedAt < utcDayEnd,
            cancellationToken);
        if (userDailyCount >= _options.DailyLimitPerUser)
            throw new TooManyRequestsException(
                $"Daily generation limit reached ({_options.DailyLimitPerUser} per day). Try again tomorrow.");

        var globalDailyCount = await db.Generations.CountAsync(
            g => g.CreatedAt >= utcDayStart && g.CreatedAt < utcDayEnd,
            cancellationToken);
        if (globalDailyCount >= _options.GlobalDailyLimit)
            throw new TooManyRequestsException(
                "Global daily generation limit reached. Try again tomorrow.");
    }
}