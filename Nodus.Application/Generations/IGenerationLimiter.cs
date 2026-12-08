namespace Nodus.Application.Generations;

public interface IGenerationLimiter
{
    Task EnsureWithinDailyLimitsAsync(Guid userId, CancellationToken cancellationToken = default);
}