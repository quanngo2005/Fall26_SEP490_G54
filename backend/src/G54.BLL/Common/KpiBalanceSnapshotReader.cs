using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

public static class KpiBalanceSnapshotReader
{
    public const string Complete = "COMPLETE";
    public const string Partial = "PARTIAL";
    public const string NoData = "NO_DATA";

    public static DateOnly ClosingDate(DateOnly periodEnd, DateOnly businessToday) =>
        periodEnd < businessToday ? periodEnd : businessToday.AddDays(-1);

    internal static IQueryable<KpiBalanceSnapshot> LatestRevisions(IQueryable<KpiBalanceSnapshot> snapshots) =>
        snapshots.Where(s => !snapshots.Any(other => other.EmployeeId == s.EmployeeId
            && other.KpiDefinitionId == s.KpiDefinitionId && other.BusinessDate == s.BusinessDate
            && other.Revision > s.Revision));

    public static async Task<(decimal? Value, decimal? ReferenceValue, DateOnly? ReferenceDate)> EmployeeBalanceAsync(
        IQueryable<KpiBalanceSnapshot> snapshots, Guid employeeId, Guid kpiId, DateOnly closingDate,
        CancellationToken cancellationToken = default)
    {
        var latest = await snapshots.AsNoTracking()
            .Where(s => s.EmployeeId == employeeId && s.KpiDefinitionId == kpiId && s.BusinessDate <= closingDate)
            .OrderByDescending(s => s.BusinessDate).ThenByDescending(s => s.Revision)
            .Select(s => new { s.BusinessDate, s.BalanceValue })
            .FirstOrDefaultAsync(cancellationToken);
        return latest is null ? (null, null, null)
            : latest.BusinessDate == closingDate ? (latest.BalanceValue, null, null)
            : (null, latest.BalanceValue, latest.BusinessDate);
    }

    /// <summary>The balance of each person and KPI on exactly the closing date; a missing pair has no reading that day.</summary>
    internal static async Task<Dictionary<(Guid EmployeeId, Guid KpiId), decimal>> BalancesOnAsync(
        IQueryable<KpiBalanceSnapshot> snapshots, IReadOnlyCollection<Guid> kpiIds, DateOnly closingDate, CancellationToken ct) =>
        (await LatestRevisions(snapshots.AsNoTracking().Where(s => s.BusinessDate == closingDate && kpiIds.Contains(s.KpiDefinitionId)))
            .Select(s => new { s.EmployeeId, s.KpiDefinitionId, s.BalanceValue }).ToListAsync(ct))
        .ToDictionary(s => (s.EmployeeId, s.KpiDefinitionId), s => s.BalanceValue);

    /// <summary>The balances on the given days, each with the unit the person worked in that day.</summary>
    internal static async Task<List<UnitBalance>> WithUnitsAsync(
        IUnitOfWork uow, IReadOnlyCollection<Guid> kpiIds, IReadOnlyCollection<DateOnly> dates, CancellationToken ct)
    {
        var stays = uow.Repository<EmployeeDepartmentHistory>().Query(false);
        return await LatestRevisions(uow.Repository<KpiBalanceSnapshot>().Query(false).AsNoTracking()
                .Where(s => kpiIds.Contains(s.KpiDefinitionId) && dates.Contains(s.BusinessDate)))
            .Select(s => new UnitBalance(
                s.KpiDefinitionId,
                s.EmployeeId,
                stays.Where(h => h.EmployeeId == s.EmployeeId && h.EffectiveFrom <= s.BusinessDate
                        && (h.EffectiveTo == null || s.BusinessDate < h.EffectiveTo))
                    .Select(h => (Guid?)h.DepartmentId).FirstOrDefault()
                    ?? uow.Employees.Query(false).Where(e => e.Id == s.EmployeeId).Select(e => e.DepartmentId).First(),
                s.BusinessDate,
                s.BalanceValue))
            .ToListAsync(ct);
    }

    internal sealed record UnitBalance(Guid KpiId, Guid EmployeeId, Guid Unit, DateOnly Date, decimal Value);

    public static async Task<(decimal? Value, string Status)> UnitBalanceAsync(
        AppDbContext db, IEnumerable<Guid> employees, IReadOnlyCollection<Guid> departments, Guid kpiId, DateOnly closingDate,
        Func<Guid, DateOnly, Guid?> departmentAt, CancellationToken cancellationToken = default)
    {
        var expected = employees.Distinct()
            .Where(id => departmentAt(id, closingDate) is { } dept && departments.Contains(dept))
            .ToArray();
        if (expected.Length == 0)
        {
            return (null, NoData);
        }

        var values = await LatestRevisions(db.KpiBalanceSnapshots.AsNoTracking()
                .Where(s => s.BusinessDate == closingDate && s.KpiDefinitionId == kpiId && expected.Contains(s.EmployeeId)))
            .Select(s => s.BalanceValue).ToListAsync(cancellationToken);
        return values.Count == 0 ? (null, NoData)
            : (values.Sum(), values.Count == expected.Length ? Complete : Partial);
    }
}
