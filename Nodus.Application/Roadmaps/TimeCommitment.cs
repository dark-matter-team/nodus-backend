using System.Text.RegularExpressions;
using Nodus.Domain;

namespace Nodus.Application.Roadmaps;

/// <summary>
/// Reads hours per week from the free-text timeCommitment of the synchronous generate request.
/// Removed together with the old POST /api/roadmaps/generate once the app uses POST /api/v1/generations (KNU-40).
/// </summary>
public static partial class TimeCommitment
{
    private const int DefaultHoursPerWeek = 5;

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstNumber();

    /// <summary>
    /// "5 hrs/week" -> 5, capped at <see cref="FieldLimits.MaxHoursPerWeek"/>.
    /// Anything without a number falls back to a sensible default.
    /// </summary>
    public static int ParseHoursPerWeek(string? timeCommitment)
    {
        var match = FirstNumber().Match(timeCommitment ?? string.Empty);
        return match.Success && int.TryParse(match.Value, out var hours) && hours >= FieldLimits.MinHoursPerWeek
            ? Math.Min(hours, FieldLimits.MaxHoursPerWeek)
            : DefaultHoursPerWeek;
    }
}
