using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Writes a change of an employee's targets: the month row changes in place and every ancestor below the department
/// (employee quarter and year, team year and team quarter) takes the same difference, so the database's children-sum rule
/// holds and the department total stays the same.
/// </summary>
public sealed partial class EmployeePeriodService
{
    private sealed record Edit(PeriodModel Model, TargetAssignment DeptYear, string Reason, DateTimeOffset Now);

    /// <summary>A number that changed: <c>M1</c>..<c>M12</c>, <c>YEAR</c> for an average or ratio, <c>Qn*</c> for a secondary target.</summary>
    private sealed record NumberChange(KpiDefinition Kpi, Guid Employee, string Period, decimal Old, decimal New);

    /// <summary>Adds <paramref name="delta"/> to an employee's month (0-11) of a KPI that is shared out.</summary>
    private async Task ApplyAsync(Edit e, KpiDefinition kpi, Guid employee, int month, decimal delta, CancellationToken ct)
    {
        var m = e.Model;
        var balance = kpi.AggregationType == KpiAggregationType.Balance;
        var quarter = (balance ? m.OwnRow(kpi.Id, employee, m.Quarters[month / 3]) : m.EmpQuarter(kpi.Id, employee, month / 3))
            ?? throw new ConflictException("Nhân viên chưa có chỉ tiêu quý này.", ErrorCodes.TargetQuartersNotReady);
        if (balance)
        {
            // those of the quarters after it too: they start from this one, which is about to change
            for (var q = month / 3; q < 4 && m.OwnRow(kpi.Id, employee, m.Months[(q * 3) + 2]) is null; q++)
            {
                if (m.OwnRow(kpi.Id, employee, m.Quarters[q]) is { } own)
                {
                    await CreateMonthsAsync(e, own, q * 3, ct);
                }
            }

            ChangeBalance(e, kpi, employee, month, delta);
            return;
        }

        Change(e, m.Child(quarter, m.Months[month]) ?? await CreateMonthsAsync(e, quarter, month, ct), delta, month);
    }

    /// <summary>
    /// A balance is the one at the end of the period: a month takes its quarter along when it is the last one, December also
    /// the year. The teams above the employee take the same difference. The rows are looked up by period, each may hang
    /// from the row of the same period above it.
    /// </summary>
    private static void ChangeBalance(Edit e, KpiDefinition kpi, Guid employee, int month, decimal delta)
    {
        var m = e.Model;
        EvaluationPeriod[] periods = month == 11 ? [m.Months[month], m.Quarters[3], m.YearPeriod]
            : month % 3 == 2 ? [m.Months[month], m.Quarters[month / 3]]
            : [m.Months[month]];
        var rows = m.TeamsAbove(e.DeptYear, employee).Prepend(employee)
            .SelectMany(owner => periods.Select(p => m.OwnRow(kpi.Id, owner, p))).OfType<TargetAssignment>().ToList();
        if (rows.Any(r => r.TargetValue + delta < 0))
        {
            throw NotEnough();
        }

        rows.ForEach(r => Touch(e, r, delta));
    }

    private static BusinessRuleException NotEnough() =>
        new(ErrorCodes.TargetEmployeeQuarterSumMismatch, "Phần còn mở không đủ để giảm số này (sẽ âm).", 422);

    /// <summary>A quarter without month rows gets its 3 months (as they were derived, ACTIVE like the quarter) before one changes.</summary>
    private async Task<TargetAssignment> CreateMonthsAsync(Edit e, TargetAssignment quarter, int monthIndex, CancellationToken ct)
    {
        var m = e.Model;
        var quarterIndex = monthIndex / 3;
        var values = Enumerable.Range(quarterIndex * 3, 3)
            .Select(j => m.Target(e.DeptYear.KpiDefinition, quarter.EmployeeId!.Value, PeriodScope.Month(j), out _) ?? 0m).ToList();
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

    /// <summary>Changes a month row and adds the same difference to its ancestors below the department year.</summary>
    private static void Change(Edit e, TargetAssignment leaf, decimal delta, int month)
    {
        if (delta == 0)
        {
            return;
        }

        var m = e.Model;
        if (leaf.TargetValue + delta < 0)
        {
            throw NotEnough();
        }

        Touch(e, leaf, delta);
        for (var p = m.Parent(leaf); p is not null && p.Id != e.DeptYear.Id; p = m.Parent(p))
        {
            Touch(e, p, delta);
            if (p.EmployeeId is not null || p.EvaluationPeriodId != m.YearPeriod.Id)
            {
                continue;
            }

            // a team between the employee and the department: its quarter and month take the difference too
            if (m.Child(p, m.Quarters[month / 3]) is not { } teamQuarter)
            {
                continue;
            }

            Touch(e, teamQuarter, delta);
            if (m.Child(teamQuarter, m.Months[month]) is { } teamMonth)
            {
                Touch(e, teamMonth, delta);
            }
        }
    }

    private static void Touch(Edit e, TargetAssignment row, decimal delta)
    {
        row.TargetValue += delta;
        row.ChangeReason = e.Reason;
        row.UpdatedAt = e.Now;
    }

    /// <summary>AVG / RATIO: the year and every open quarter and month take the new value.</summary>
    private static void SetAverage(Edit e, KpiDefinition kpi, Guid employee, decimal value)
    {
        foreach (var row in e.Model.OpenRows(kpi.Id, employee).Prepend(e.Model.EmpYear(kpi.Id, employee)!))
        {
            Touch(e, row, value - row.TargetValue);
        }
    }

    /// <summary>
    /// What changed months did to the years people had: their own page shows the last one. A first target has nothing before it.
    /// </summary>
    private static IEnumerable<NumberChange> YearChanges(PeriodModel m, IReadOnlyList<NumberChange> changes)
    {
        foreach (var own in changes.Where(c => c.Period.StartsWith('M')).GroupBy(c => (c.Kpi, c.Employee)))
        {
            var (kpi, employee) = own.Key;
            var by = own.Where(c => kpi.AggregationType != KpiAggregationType.Balance || c.Period == "M12").Sum(c => c.New - c.Old);
            var now = m.EmpYear(kpi.Id, employee)!.TargetValue;
            if (by != 0 && now != by)
            {
                yield return new NumberChange(kpi, employee, "YEAR", now - by, now);
            }
        }
    }

    /// <summary>
    /// Change log and reconfirmation of the numbers that changed; returns whose they are. Someone who gets the first
    /// targets of the year has nothing confirmed yet, <paramref name="leaver"/> has nothing left to confirm.
    /// </summary>
    private async Task<List<Guid>> LogAsync(
        PeriodModel m, IReadOnlyList<NumberChange> changes, string basis, Guid? leaver, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        await changeLog.LogAllAsync(userId, changes.Concat(YearChanges(m, changes)).Select(c => new TargetChangeLog
        {
            Action = TargetChangeLogAction.Adjust,
            Tier = 3,
            KpiDefinitionId = c.Kpi.Id,
            Unit = c.Kpi.Unit,
            Period = c.Period,
            OldValue = c.Old,
            NewValue = c.New,
            Basis = basis,
            EmployeeId = c.Employee,
            DepartmentId = m.Department.Id,
            Year = m.Year,
        }).ToList(), ct);

        var employees = changes.Select(c => c.Employee).Distinct().ToList();
        var acks = await uow.EmployeeTargetAcks.Query(false)
            .Where(a => a.Year == m.Year && employees.Contains(a.EmployeeId))
            .ToListAsync(ct);
        foreach (var ack in acks.Where(a => a.Status is EmployeeTargetAckStatus.Confirmed or EmployeeTargetAckStatus.Pending))
        {
            ack.Status = EmployeeTargetAckStatus.Reconfirm;
            ack.ConfirmedAt = null;
            ack.UpdatedAt = now;
        }

        foreach (var employee in employees.Except(acks.Select(a => a.EmployeeId)).Where(e => e != leaver))
        {
            await uow.EmployeeTargetAcks.AddAsync(new EmployeeTargetAck
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee,
                Year = m.Year,
                Status = EmployeeTargetAckStatus.Pending,
                CreatedAt = now,
                UpdatedAt = now,
            }, ct);
        }

        return employees;
    }
}
