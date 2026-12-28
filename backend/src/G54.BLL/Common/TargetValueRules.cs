using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>What a target may be, whether it is typed in a plan or read from the Excel file.</summary>
public static class TargetValueRules
{
    public static bool IsPercent(string unit) => string.Equals(unit.Trim(), "%", StringComparison.Ordinal);

    /// <summary>The highest value the unit allows: 100 percent, 5 of 5 points; null when it has no end.</summary>
    public static decimal? MaxOf(string unit) => unit.Trim() switch
    {
        "%" => 100m,
        "điểm/5" => 5m,
        _ => null,
    };

    /// <summary>Refuses a negative target, and one above what the unit allows. Null clears a target.</summary>
    public static void EnsureValid(KpiDefinition kpi, decimal? value)
    {
        if (value is < 0)
        {
            throw new ValidationException("Số chỉ tiêu phải >= 0.");
        }

        if (MaxOf(kpi.Unit) is { } max && value > max)
        {
            throw new ValidationException($"KPI {kpi.Code} tính theo {kpi.Unit}: chỉ tiêu tối đa {max:0}.");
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
