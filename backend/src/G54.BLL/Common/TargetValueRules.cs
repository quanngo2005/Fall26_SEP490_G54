using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>What a target may be, whether it is typed in a plan or read from the Excel file.</summary>
public static class TargetValueRules
{
    private const decimal MaxPercent = 100m;

    public static bool IsPercent(string unit) => string.Equals(unit.Trim(), "%", StringComparison.Ordinal);

    public static bool IsOverPercent(string unit, decimal value) => IsPercent(unit) && value > MaxPercent;

    /// <summary>Refuses a negative target, and one above 100 for a KPI measured in percent. Null clears a target.</summary>
    public static void EnsureValid(KpiDefinition kpi, decimal? value)
    {
        if (value is < 0)
        {
            throw new ValidationException("Số chỉ tiêu phải >= 0.");
        }

        if (value is { } number && IsOverPercent(kpi.Unit, number))
        {
            throw new ValidationException($"KPI {kpi.Code} tính theo %: chỉ tiêu tối đa 100.");
        }
    }

    /// <summary>
    /// Whether <paramref name="value"/> asks less of an employee than <paramref name="than"/>: lower where more is better,
    /// higher where less is better. A KPI to be kept on target has no easier side.
    /// </summary>
    public static bool IsEasier(KpiDirection direction, decimal value, decimal than) => direction switch
    {
        KpiDirection.HigherBetter => value < than,
        KpiDirection.LowerBetter => value > than,
        _ => false,
    };
}
