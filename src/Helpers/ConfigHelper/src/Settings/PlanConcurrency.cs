using System.Globalization;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>
/// The range and default of plan.maxConcurrentUnits: how many plan units may run at the same time. The tray and the server both read it here.
/// </summary>
public static class PlanConcurrency
{
    public const int Min = 1;
    public const int Max = 8;
    public const int Default = 4;

    /// <summary>
    /// Reads a stored value: whole digits only (invariant culture, no signs or decimals), within Min to Max. Anything else gives Default.
    /// </summary>
    public static int Parse(string? value)
    {
        if (int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= Min && number <= Max)
        {
            return number;
        }

        return Default;
    }
}

/// <summary>
/// The range and default of plan.reviewRecheckLimit: how many re-review passes each review stage may run. The tray and the server both read it here.
/// </summary>
public static class PlanRechecks
{
    public const int Min = 1;
    public const int Max = 10;
    public const int Default = 4;

    /// <summary>
    /// Reads one stored value: trimmed, whole digits only (invariant culture, no signs or decimals), within Min to Max. Null when it does not parse.
    /// </summary>
    public static int? TryParse(string? value)
    {
        if (int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= Min && number <= Max)
        {
            return number;
        }

        return null;
    }
}
