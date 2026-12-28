using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Mid-year reallocation: numbers move between employees of an open period. A year change is spread over the open
/// quarters, a quarter change over its open months; the leaf rows change in place and every ancestor below the
/// department (employee quarter and year, team year and team quarter) takes the same difference, so the database's
/// children-sum rule holds and the department total stays the same.
/// </summary>
public sealed partial class EmployeePeriodService
{
    public async Task<EmployeePeriodDto> SaveAsync(SaveEmployeePeriodRequest request, Guid userId, CancellationToken cancellationToken)
    {
        var scope = PeriodScope.Parse(request.Period);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            throw new ValidationException("Lý do điều chỉnh là bắt buộc.");
        }

        if (reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do tối đa {MaxReasonLength} ký tự.");
        }

        if (request.Cells.Any(c => c.Value < 0))
        {
            throw new ValidationException("Số chỉ tiêu phải >= 0.");
        }

        var m = await LoadAsync(request.DepartmentId, request.Year, userId, true, cancellationToken);
        var (start, end, name) = m.Range(scope);
        if (StateOf(start, end, m.Today) == "ENDED" || m.PeriodOf(scope).Status != PeriodStatus.Open)
        {
            throw new ConflictException($"{name} đã kết thúc hoặc đã khoá, không điều chỉnh được.", ErrorCodes.PeriodLocked);
        }

        if (!m.Sent)
        {
            throw new ConflictException("Năm chưa gửi nhân viên: sửa ở trang giao chỉ tiêu.", ErrorCodes.TargetInvalidState);
        }

        var changes = new List<(KpiDefinition Kpi, Guid Employee, decimal Old, decimal New)>();
        foreach (var group in request.Cells.GroupBy(c => c.KpiId))
        {
            var deptYear = m.DeptYears.FirstOrDefault(r => r.KpiDefinitionId == group.Key)
                ?? throw new NotFoundException($"KPI {group.Key} không có chỉ tiêu phòng năm {request.Year}.");
            var kpi = deptYear.KpiDefinition;
            var additive = kpi.AggregationType == KpiAggregationType.Sum;
            if (!additive && scope.Kind != PeriodKind.Year)
            {
                throw new ValidationException($"KPI {kpi.Code} không cộng dồn: chỉ điều chỉnh ở cấp năm.");
            }

            var allowed = m.EmployeesOf(kpi.Id).ToHashSet();
            foreach (var cell in group)
            {
                if (!allowed.Contains(cell.EmployeeId))
                {
                    throw new BusinessRuleException(ErrorCodes.TargetEmployeeNotEligible, $"Nhân viên {cell.EmployeeId} không phụ trách KPI {kpi.Code}.", 422);
                }

                if (m.EmpYear(kpi.Id, cell.EmployeeId) is not { Status: TargetAssignmentStatus.Active })
                {
                    throw new ConflictException($"Nhân viên chưa được gửi chỉ tiêu KPI {kpi.Code}.", ErrorCodes.TargetInvalidState);
                }

                var current = m.Target(kpi, cell.EmployeeId, scope, out _) ?? 0m;
                if (current != cell.Value)
                {
                    changes.Add((kpi, cell.EmployeeId, current, cell.Value));
                }
            }

            var kpiChanges = changes.Where(c => c.Kpi.Id == kpi.Id).ToList();
            var net = kpiChanges.Sum(c => c.New - c.Old);
            if (additive && net != 0)
            {
                throw new BusinessRuleException(
                    ErrorCodes.TargetEmployeeAllocationSumMismatch, null, 422,
                    [$"{kpi.Code}: tổng nhân viên {name} phải giữ nguyên (đang {(net > 0 ? "vượt" : "thiếu")} {Math.Abs(net)})."]);
            }
        }

        if (changes.Count == 0)
        {
            return Build(m, scope, await LoadProgressAsync(m, scope, cancellationToken));
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var change in changes)
            {
                var deptYear = m.DeptYears.First(r => r.KpiDefinitionId == change.Kpi.Id);
                var edit = new Edit(m, deptYear, reason, now);
                if (change.Kpi.AggregationType == KpiAggregationType.Sum)
                {
                    await ApplyAsync(edit, change.Kpi, change.Employee, scope, change.New - change.Old, ct);
                }
                else
                {
                    SetAverage(edit, change.Kpi, change.Employee, change.New);
                }
            }

            await uow.SaveChangesAsync(ct);
            await RecordAsync(m, scope, name, reason, changes, userId, now, ct);
        }, cancellationToken);

        var fresh = await LoadAsync(request.DepartmentId, request.Year, userId, false, cancellationToken);
        return Build(fresh, scope, await LoadProgressAsync(fresh, scope, cancellationToken));
    }

    private sealed record Edit(PeriodModel Model, TargetAssignment DeptYear, string Reason, DateTimeOffset Now);

    /// <summary>Turns an employee's change of a period into changes of leaf rows (open months, else quarters).</summary>
    private async Task ApplyAsync(Edit e, KpiDefinition kpi, Guid employee, PeriodScope scope, decimal delta, CancellationToken ct)
    {
        var m = e.Model;
        switch (scope.Kind)
        {
            case PeriodKind.Year:
                {
                    var open = Enumerable.Range(0, 4).Where(i => m.IsOpen(m.Quarters[i]) && m.EmpQuarter(kpi.Id, employee, i) is not null).ToList();
                    if (open.Count == 0)
                    {
                        throw new BusinessRuleException(ErrorCodes.TargetEmployeeQuarterSumMismatch, "Không còn quý mở để điều chỉnh.", 422);
                    }

                    var parts = Split(delta, open.Select(i => m.EmpQuarter(kpi.Id, employee, i)!.TargetValue).ToList());
                    for (var k = 0; k < open.Count; k++)
                    {
                        await ApplyAsync(e, kpi, employee, PeriodScope.Quarter(open[k]), parts[k], ct);
                    }

                    return;
                }

            case PeriodKind.Quarter:
                {
                    var quarter = m.EmpQuarter(kpi.Id, employee, scope.Index)
                        ?? throw new ConflictException("Nhân viên chưa có chỉ tiêu quý này.", ErrorCodes.TargetQuartersNotReady);
                    var months = Enumerable.Range(scope.Index * 3, 3).Select(j => (Index: j, Row: m.Child(quarter, m.Months[j]))).ToList();
                    if (months.All(x => x.Row is null))
                    {
                        Change(e, quarter, delta, scope);
                        return;
                    }

                    var open = months.Where(x => x.Row is not null && m.IsOpen(m.Months[x.Index])).ToList();
                    if (open.Count == 0)
                    {
                        throw new BusinessRuleException(ErrorCodes.TargetEmployeeQuarterSumMismatch, "Không còn tháng mở trong quý để điều chỉnh.", 422);
                    }

                    var parts = Split(delta, open.Select(x => x.Row!.TargetValue).ToList());
                    for (var k = 0; k < open.Count; k++)
                    {
                        Change(e, open[k].Row!, parts[k], PeriodScope.Month(open[k].Index));
                    }

                    return;
                }

            default:
                {
                    var quarter = m.EmpQuarter(kpi.Id, employee, scope.Index / 3)
                        ?? throw new ConflictException("Nhân viên chưa có chỉ tiêu quý này.", ErrorCodes.TargetQuartersNotReady);
                    var month = m.Child(quarter, m.Months[scope.Index]) ?? await CreateMonthsAsync(e, quarter, scope.Index, ct);
                    Change(e, month, delta, scope);
                    return;
                }
        }
    }

    /// <summary>A quarter without month rows gets its 3 months (split evenly, ACTIVE like the quarter) before one changes.</summary>
    private async Task<TargetAssignment> CreateMonthsAsync(Edit e, TargetAssignment quarter, int monthIndex, CancellationToken ct)
    {
        var m = e.Model;
        var quarterIndex = monthIndex / 3;
        var values = Split(quarter.TargetValue, [1m, 1m, 1m]);
        for (var k = 0; k < 3; k++)
        {
            var period = m.Months[quarterIndex * 3 + k];
            var row = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                ParentAssignmentId = quarter.Id,
                EmployeeId = quarter.EmployeeId,
                DepartmentId = quarter.DepartmentId,
                KpiDefinitionId = quarter.KpiDefinitionId,
                EvaluationPeriodId = period.Id,
                SplitDimension = TargetSplitDimension.Period,
                TargetValue = values[k],
                Status = quarter.Status,
                Version = 1,
                CreatedAt = e.Now,
                UpdatedAt = e.Now,
                AssignedAt = e.Now,
                ApprovedAt = quarter.Status == TargetAssignmentStatus.Draft ? null : e.Now,
                EffectiveFrom = period.StartDate,
            };
            await uow.TargetAssignments.AddAsync(row, ct);
            m.Remember(row);
        }

        return m.Child(quarter, m.Months[monthIndex])!;
    }

    /// <summary>Changes a leaf row and adds the same difference to its ancestors below the department year.</summary>
    private static void Change(Edit e, TargetAssignment leaf, decimal delta, PeriodScope leafScope)
    {
        if (delta == 0)
        {
            return;
        }

        var m = e.Model;
        if (leaf.TargetValue + delta < 0)
        {
            throw new BusinessRuleException(ErrorCodes.TargetEmployeeQuarterSumMismatch, "Phần còn mở không đủ để giảm số này (sẽ âm).", 422);
        }

        Touch(e, leaf, delta);
        var quarterIndex = leafScope.Kind == PeriodKind.Month ? leafScope.Index / 3 : leafScope.Index;
        for (var p = m.Parent(leaf); p is not null && p.Id != e.DeptYear.Id; p = m.Parent(p))
        {
            Touch(e, p, delta);
            if (p.EmployeeId is not null || p.EvaluationPeriodId != m.YearPeriod.Id)
            {
                continue;
            }

            // a team between the employee and the department: its quarter (and month) of the leaf take the difference too
            if (m.Child(p, m.Quarters[quarterIndex]) is not { } teamQuarter)
            {
                continue;
            }

            Touch(e, teamQuarter, delta);
            var teamMonths = Enumerable.Range(quarterIndex * 3, 3).Select(j => m.Child(teamQuarter, m.Months[j])).Where(r => r is not null).ToList();
            if (teamMonths.Count == 0)
            {
                continue;
            }

            if (leafScope.Kind != PeriodKind.Month || m.Child(teamQuarter, m.Months[leafScope.Index]) is not { } teamMonth)
            {
                throw new BusinessRuleException(ErrorCodes.TargetEmployeeQuarterSumMismatch, "Team đã chia theo tháng: hãy điều chỉnh ở cấp tháng.", 422);
            }

            Touch(e, teamMonth, delta);
        }
    }

    private static void Touch(Edit e, TargetAssignment row, decimal delta)
    {
        row.TargetValue += delta;
        row.ChangeReason = e.Reason;
        row.UpdatedAt = e.Now;
    }

    /// <summary>AVG / RATIO at year level: the year and every open quarter and month take the new value.</summary>
    private static void SetAverage(Edit e, KpiDefinition kpi, Guid employee, decimal value)
    {
        var m = e.Model;
        var year = m.EmpYear(kpi.Id, employee)!;
        Touch(e, year, value - year.TargetValue);
        for (var i = 0; i < 4; i++)
        {
            if (m.EmpQuarter(kpi.Id, employee, i) is not { } quarter || !m.IsOpen(m.Quarters[i]))
            {
                continue;
            }

            Touch(e, quarter, value - quarter.TargetValue);
            foreach (var month in Enumerable.Range(i * 3, 3).Where(j => m.IsOpen(m.Months[j])).Select(j => m.Child(quarter, m.Months[j])).OfType<TargetAssignment>())
            {
                Touch(e, month, value - month.TargetValue);
            }
        }
    }

    /// <summary>Change log, reconfirmation, notification and audit of a saved reallocation.</summary>
    private async Task RecordAsync(
        PeriodModel m, PeriodScope scope, string name, string reason,
        List<(KpiDefinition Kpi, Guid Employee, decimal Old, decimal New)> changes, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var c in changes)
        {
            await changeLog.LogAsync(
                userId, TargetChangeLogAction.Adjust, tier: 3, kpiId: c.Kpi.Id, unit: c.Kpi.Unit, period: scope.Code,
                oldValue: c.Old, newValue: c.New, basis: "REALLOCATE", employeeId: c.Employee,
                departmentId: m.Department.Id, year: m.Year, cancellationToken: ct);
        }

        var employees = changes.Select(c => c.Employee).Distinct().ToList();
        var acks = await uow.EmployeeTargetAcks.Query(false)
            .Where(a => a.Year == m.Year && employees.Contains(a.EmployeeId)
                && (a.Status == EmployeeTargetAckStatus.Confirmed || a.Status == EmployeeTargetAckStatus.Pending))
            .ToListAsync(ct);
        foreach (var ack in acks)
        {
            ack.Status = EmployeeTargetAckStatus.Reconfirm;
            ack.ConfirmedAt = null;
            ack.UpdatedAt = now;
        }

        await uow.AuditLogs.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = "EmployeePlanPeriod",
            EntityId = $"{m.Department.Id}:{m.Year}:{scope.Code}",
            Action = "Adjust",
            NewValues = AuditJson(new { reason, cells = changes.Select(c => new { kpi = c.Kpi.Code, employee = c.Employee, from = c.Old, to = c.New }) }),
            ActorId = userId,
            OccurredAt = now,
        }, ct);
        await uow.SaveChangesAsync(ct);

        await notifier.TryPublishAsync(
            employees.Select(e => new NotificationDraft(
                e, NotificationType.TargetRevised, "Chỉ tiêu đã được điều chỉnh",
                $"Chỉ tiêu {name} của bạn đã được điều chỉnh ({reason}). Vui lòng xác nhận lại.",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)).ToList(),
            ct);
    }
}
