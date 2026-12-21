using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// Which department gets which KPI of a DRAFT year plan. A department-year row with source EMPTY is a KPI given to the
/// department with no number yet; no row means the department does not have the KPI.
/// </summary>
public sealed partial class TargetSetupService
{
    public async Task<YearPlanDto> UpdateYearPlanDepartmentsAsync(
        UpdateYearPlanDepartmentsRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var add = (request.Add ?? []).Distinct().ToList();
        var remove = (request.Remove ?? []).Distinct().ToList();
        var kpiIds = add.Concat(remove).Select(p => p.KpiId).ToHashSet();
        var rowByKpi = (await LoadBranchYearRowsAsync(request.BranchId, yearPeriod.Id, true, cancellationToken))
            .Where(r => kpiIds.Contains(r.KpiDefinitionId))
            .ToDictionary(r => r.KpiDefinitionId);
        var departmentIds = (await LoadPlanDepartmentsAsync(request.BranchId, cancellationToken)).Select(d => d.Id).ToList();
        var headcount = await CountEligibleHeadcountBatchAsync([.. kpiIds], departmentIds, yearPeriod.StartDate, cancellationToken);
        var tree = await LoadPlanTreeAsync(rowByKpi.Values, true, cancellationToken);

        foreach (var pair in add.Concat(remove))
        {
            if (!rowByKpi.TryGetValue(pair.KpiId, out var row))
            {
                throw new NotFoundException($"KPI {pair.KpiId} chưa có trong bộ chỉ tiêu năm {request.Year}.");
            }

            if (row.Status != TargetAssignmentStatus.Draft)
            {
                throw new ConflictException($"KPI {row.KpiDefinition.Code} đã phát hành.", ErrorCodes.TargetInvalidState);
            }

            if (!departmentIds.Contains(pair.DepartmentId))
            {
                throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotInBranch, "Phòng không thuộc chi nhánh.", 422);
            }
        }

        foreach (var pair in add)
        {
            var kpi = rowByKpi[pair.KpiId].KpiDefinition;
            if (!HasDepartmentNumbers(kpi.AggregationType))
            {
                throw new ValidationException($"KPI {kpi.Code} áp dụng chung cho chi nhánh, không giao theo phòng.");
            }

            if (headcount.GetValueOrDefault((pair.KpiId, pair.DepartmentId)) == 0)
            {
                throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotEligible, $"Phòng không có nhân sự phụ trách KPI {kpi.Code}.", 422);
            }
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var pair in add.Where(p => tree.DeptYearOf(rowByKpi[p.KpiId].Id, p.DepartmentId) is null))
            {
                await uow.TargetAssignments.AddAsync(NewEmptyDepartmentYear(rowByKpi[pair.KpiId], pair.DepartmentId, yearPeriod), ct);
            }

            var removed = remove
                .Select(p => tree.DeptYearOf(rowByKpi[p.KpiId].Id, p.DepartmentId))
                .Where(r => r is not null)
                .SelectMany(r => tree.WithDescendants([r!]))
                .ToList();

            // children first: the parent FK is RESTRICT
            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension == TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension != TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    private static TargetAssignment NewEmptyDepartmentYear(TargetAssignment branchYear, Guid departmentId, EvaluationPeriod yearPeriod)
    {
        var row = NewEmptyBranchYear(departmentId, branchYear.KpiDefinitionId, yearPeriod);
        row.ParentAssignmentId = branchYear.Id;
        row.SplitDimension = TargetSplitDimension.Org;
        return row;
    }
}
