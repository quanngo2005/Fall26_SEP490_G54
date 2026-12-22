using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;
using G54.DAL.Uow;

namespace G54.BLL.Services.Import.BranchYearTarget;

/// <summary>
/// Writes a validated Branch-Year Target batch: insert a DRAFT row for every new KPI, update the number in place for an
/// existing DRAFT row (ACTIVE rows are blocked upstream, G6/D5). Every number of the file becomes IMPORTED, an equal one too:
/// it is now an assigned number. Proposed numbers give way: the branch number of a KPI the file does not give, and the
/// department numbers under any branch number that changed. Typed numbers stay; those left under a changed number are marked
/// <c>NEEDS_REVIEW: re-imported</c>.
/// </summary>
public sealed class BranchYearTargetCommitter(IUnitOfWork uow)
{
    private const string NeedsReviewReason = "NEEDS_REVIEW: re-imported";

    /// <summary>
    /// Writes <paramref name="rows"/> (valid rows only) in the caller's transaction. The KPIs of the plan the file does not
    /// give (<paramref name="kpisNotInFile"/>) leave the plan when <paramref name="removeKpisNotInFile"/> is set.
    /// </summary>
    public async Task<BranchYearTargetCommitResult> WriteAsync(
        IReadOnlyList<BranchYearTargetRow> rows,
        IReadOnlyList<KpiDefinition> kpisNotInFile,
        bool removeKpisNotInFile,
        BranchYearTargetContext context,
        CancellationToken ct)
    {
        var yearPeriod = context.YearPeriod ?? throw new NotFoundException("Chưa có kỳ năm của kế hoạch này.");
        var tree = await PlanTree.LoadAsync(uow, context.CurrentByKpiId.Values, true, ct);
        var removed = new List<TargetAssignment>();
        var created = 0;
        var updated = 0;
        var unchanged = 0;
        var needsReview = false;

        foreach (var row in rows)
        {
            var kpi = context.KpiByCode[row.KpiCode!];
            var targetValue = row.YearValue!.Value;

            if (!context.CurrentByKpiId.TryGetValue(kpi.Id, out var existing))
            {
                // created_at must not be left to the DB default now(): Postgres fixes it at BEGIN, which Npgsql sends
                // lazily with the first INSERT, so it would land after AssignedAt and break ck_target_assignment_assigned_time.
                var now = DateTimeOffset.UtcNow;
                await uow.TargetAssignments.AddAsync(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    DepartmentId = context.Branch.Id,
                    KpiDefinitionId = kpi.Id,
                    EvaluationPeriodId = yearPeriod.Id,
                    ParentAssignmentId = null,
                    SplitDimension = null,
                    TargetValue = targetValue,
                    ValueSource = TargetValueSources.Imported,
                    Version = 1,
                    Status = TargetAssignmentStatus.Draft,
                    CreatedAt = now,
                    AssignedAt = now,
                    EffectiveFrom = yearPeriod.StartDate,
                }, ct);
                created++;
                continue;
            }

            // a KPI picked in the year plan with no number yet (stored as 0) gets its first number from the file
            var changed = existing.TargetValue != targetValue || existing.ValueSource == TargetValueSources.Empty;
            tree.SetBranchYear(existing, kpi.AggregationType, targetValue, TargetValueSources.Imported);
            if (!changed)
            {
                unchanged++;
                continue;
            }

            updated++;
            removed.AddRange(ClearProposedDepartments(tree, existing));
            foreach (var child in tree.QuartersOf(existing.Id).Concat(tree.DeptYearsOf(existing.Id))
                .Where(c => c.Status == TargetAssignmentStatus.Draft && c.ValueSource != TargetValueSources.Empty))
            {
                child.ChangeReason = NeedsReviewReason;
                needsReview = true;
            }
        }

        foreach (var kpi in kpisNotInFile)
        {
            var existing = context.CurrentByKpiId[kpi.Id];
            if (removeKpisNotInFile)
            {
                removed.AddRange(tree.DraftSubtreeOf(existing, kpi.Code));
            }
            else if (existing.ValueSource == TargetValueSources.Suggested)
            {
                tree.SetBranchYear(existing, kpi.AggregationType, null, TargetValueSources.Empty);
                removed.AddRange(ClearProposedDepartments(tree, existing));
            }
        }

        await PlanTree.DeleteAsync(uow, removed, ct);
        return new BranchYearTargetCommitResult(created, updated, unchanged, needsReview);
    }

    /// <summary>Department numbers proposed from the old branch number no longer hold; returns the rows to delete.</summary>
    private static List<TargetAssignment> ClearProposedDepartments(PlanTree tree, TargetAssignment branchYear) =>
        tree.DeptYearsOf(branchYear.Id)
            .Where(d => d.ValueSource == TargetValueSources.Suggested)
            .SelectMany(tree.ClearDepartmentYear)
            .ToList();
}

public sealed record BranchYearTargetCommitResult(int Created, int Updated, int Unchanged, bool NeedsReview);
