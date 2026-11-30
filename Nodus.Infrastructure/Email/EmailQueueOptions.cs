using System.ComponentModel.DataAnnotations;

namespace Nodus.Infrastructure.Email;

public class EmailQueueOptions
{
    public const string SectionName = "EmailQueue";

    [Range(1, 10_000)]
    public int Capacity { get; set; } = 100;

    [Range(1, 10)]
    public int MaxRetries { get; set; } = 3;

    [Range(0, 60_000)]
    public int InitialRetryDelayMs { get; set; } = 1_000;
}