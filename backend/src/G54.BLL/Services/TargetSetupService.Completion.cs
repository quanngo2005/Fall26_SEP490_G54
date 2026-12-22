using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class TargetSetupService
{
    public async Task<PlanCompletionDto> GetPlanCompletionAsync(
        Guid departmentId, int year, int? quarter, Guid userId, CancellationToken cancellationToken)
    {
        if (quarter is < 1 or > 4)
        {
            throw new ValidationException("Quý phải từ 1 đến 4.");
        }

        var unit = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(
                d => d.Id == departmentId
                    && (d.LevelType == DepartmentLevelType.Branch || d.LevelType == DepartmentLevelType.Department),
                cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy phòng hoặc chi nhánh.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);

        var isBranch = unit.LevelType == DepartmentLevelType.Branch;
        var rows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
            .Where(t => t.DepartmentId == departmentId
                && t.EmployeeId == null
                && t.EvaluationPeriod.PeriodType == PeriodType.Year
                && t.EvaluationPeriod.StartDate.Year == year
                && (t.Status == TargetAssignmentStatus.Active || t.Status == TargetAssignmentStatus.Closed)
                && (isBranch
                    ? t.ParentAssignmentId == null && t.SplitDimension == null
                    : t.ParentAssignmentId != null && t.SplitDimension == TargetSplitDimension.Org))
            .ToListAsync(cancellationToken);
        var today = TimeProvider.System.GetBusinessToday();
        var startedMonths = year < today.Year ? 12 : year > today.Year ? 0 : today.Month;
        var kpis = rows.Select(r => r.KpiDefinition).DistinctBy(k => k.Id).ToList();
        if (kpis.Count == 0)
        {
            return PlanCompletionCalculator.Calculate(year, quarter, [], startedMonths);
        }

        var branchId = isBranch ? unit.Id : unit.ParentDepartmentId ?? throw new NotFoundException("Không tìm thấy chi nhánh.");
        List<Department> departments = isBranch ? await LoadPlanDepartmentsAsync(branchId, cancellationToken) : [unit];
        var history = await LoadPlanHistoryAsync(branchId, departments, kpis, [year], cancellationToken);
        Guid? owner = isBranch ? null : departmentId;
        return PlanCompletionCalculator.Calculate(year, quarter, kpis.Select(k => (k, history.For(k, owner, [year])[0])).ToList(), startedMonths);
    }
}
