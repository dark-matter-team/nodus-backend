using System.ComponentModel.DataAnnotations;

namespace Nodus.Application.Generations;

/// <summary>The background generation queue (section "Generation").</summary>
public sealed class GenerationOptions
{
    public const string SectionName = "Generation";

    /// <summary>How many generations run at the same time.</summary>
    [Range(1, 10)]
    public int WorkerCount { get; set; } = 2;

    /// <summary>A worker also checks the queue this often, in case it missed a signal (or after a restart).</summary>
    [Range(1, 3600)]
    public int PollIntervalSeconds { get; set; } = 30;

    /// <summary>A generation that runs longer fails. Above the AI service's own 180 s deadline, so normally the AI answers or fails first.</summary>
    [Range(10, 3600)]
    public int TimeoutSeconds { get; set; } = 210;

    /// <summary>While the AI call runs, the worker reads the generation's status this often, so a cancel made on any server instance stops the call.</summary>
    [Range(1, 60)]
    public int CancelCheckSeconds { get; set; } = 3;

    /// <summary>Local testing only: the worker waits this long before calling the AI, so the statuses and cancel can be seen.</summary>
    [Range(0, 600)]
    public int DebugDelaySeconds { get; set; }

    /// <summary>Maximum number of new generations a single user can start per UTC day.</summary>
    [Range(1, 1000)]
    public int DailyLimitPerUser { get; set; } = 10;

    /// <summary>Maximum number of new generations across all users per UTC day.</summary>
    [Range(1, 100000)]
    public int GlobalDailyLimit { get; set; } = 200;
}
