import { computed, Injectable, signal } from '@angular/core';
import {
  EmployeeRevision,
  EmployeeRevisionEmployee,
  EmployeeRevisionKpi,
  EmployeeRevisionRowInput,
} from '../../../core/employee-plan.models';
import { TargetAdjustment } from '../../../core/target-change.models';
import { isEasier, total } from '../../target-setup/adjust/outlook';
import { leftOf, settled } from '../../target-setup/adjust/rounding';
import { distribute, isBalance, isMoneyUnit, isSplit } from '../../target-setup/plan/plan-engine';

/** Suggested money is given in whole triệu. */
const MONEY_STEP = 1e6;

/** The new number of an employee in a quarter; null once cleared. */
interface Given {
  readonly value: number | null;
  readonly typed: boolean;
}
type Values = Readonly<Record<string, Given>>;

export interface RevisionLine {
  readonly employee: EmployeeRevisionEmployee;
  readonly from: number;
  readonly to: number | null;
  /** Typed or confirmed by the manager, not suggested. */
  readonly typed: boolean;
}

const suggested = (value: number): Given => ({ value, typed: false });

/** The numbers the manager gives out for a version of the branch manager. A quarter is 1-4. */
@Injectable()
export class EmployeeRevisionStore {
  readonly revision = signal<EmployeeRevision | null>(null);
  /** Targets and results of the year behind the changed numbers; null when no employee has any. */
  readonly numbers = signal<TargetAdjustment | null>(null);
  private readonly values = signal<Values>({});
  private readonly past = signal<readonly Values[]>([]);

  readonly canUndo = computed(() => this.past().length > 0);
  readonly ready = computed(() =>
    (this.revision()?.kpis ?? []).every((k) => k.quarters.every((q) => this.isDone(k, q.index))),
  );

  /** Begins with the numbers confirmed before, else with the suggestion. */
  open(revision: EmployeeRevision | null, numbers: TargetAdjustment | null): void {
    this.revision.set(revision);
    this.numbers.set(numbers);
    this.past.set([]);
    this.values.set(
      Object.fromEntries(
        (revision?.kpis ?? []).flatMap((k) =>
          k.employees.flatMap((e) =>
            k.quarters.map((q, i): [string, Given] => [
              this.key(k, e, q.index),
              { value: (e.confirmed ?? e.suggested)[i], typed: e.confirmed !== null },
            ]),
          ),
        ),
      ),
    );
  }

  lines(kpi: EmployeeRevisionKpi, quarter: number): RevisionLine[] {
    const i = kpi.quarters.findIndex((q) => q.index === quarter);
    return kpi.employees.map((employee) => {
      const { value, typed } = this.values()[this.key(kpi, employee, quarter)];
      return { employee, from: employee.current[i], to: value, typed };
    });
  }

  /** What the department has to give in the quarter. */
  target(kpi: EmployeeRevisionKpi, quarter: number): number {
    return kpi.quarters.find((q) => q.index === quarter)!.newValue;
  }

  /** What of a split KPI still has to be given in the quarter; below 0 when it is too much. */
  left(kpi: EmployeeRevisionKpi, quarter: number): number {
    const given = this.lines(kpi, quarter).map((l) => l.to ?? 0);
    return leftOf([this.target(kpi, quarter)], given, kpi.unit);
  }

  /** The employees make the number of the department: they add up to it, or nobody has it easier. */
  isDone(kpi: EmployeeRevisionKpi, quarter: number): boolean {
    const lines = this.lines(kpi, quarter);
    return (
      lines.every((l) => l.to !== null) &&
      (isSplit(kpi)
        ? this.left(kpi, quarter) === 0
        : !lines.some((l) => this.isEasy(kpi, quarter, l)))
    );
  }

  /** Asks less than an average or ratio of the department, unless the employee was let off with it before. */
  isEasy(kpi: EmployeeRevisionKpi, quarter: number, line: RevisionLine): boolean {
    const { oldValue, newValue } = kpi.quarters.find((q) => q.index === quarter)!;
    const { from, to } = line;
    const kept = to === from && isEasier(kpi.direction, from, oldValue);
    return !isSplit(kpi) && to !== null && !kept && isEasier(kpi.direction, to, newValue);
  }

  /** The year of an employee with the numbers given so far. */
  yearOf(kpi: EmployeeRevisionKpi, employee: EmployeeRevisionEmployee): number {
    if (!isSplit(kpi)) {
      return employee.newYear;
    }
    const given = (quarter: number) => this.values()[this.key(kpi, employee, quarter)]?.value;
    return isBalance(kpi)
      ? (given(4) ?? employee.year)
      : employee.year +
          total(
            kpi.quarters.map(
              (q, i) => (given(q.index) ?? employee.current[i]) - employee.current[i],
            ),
          );
  }

  // ---------------------------------------------------------------- giving out

  set(kpi: EmployeeRevisionKpi, quarter: number, employeeId: string, value: number | null): void {
    this.apply([kpi], quarter, (_, lines) =>
      lines.map((l) =>
        l.employee.employeeId === employeeId ? { value, typed: value !== null } : null,
      ),
    );
  }

  /** The typed numbers stay, the others share what is left like the suggestion; an average or ratio is suggested anew. */
  suggest(kpis: readonly EmployeeRevisionKpi[], quarter: number): void {
    this.apply(kpis, quarter, (kpi, lines) => {
      const i = kpi.quarters.findIndex((q) => q.index === quarter);
      const kept = lines.filter((l) => l.typed);
      const free = lines.filter((l) => !l.typed);
      const left = this.target(kpi, quarter) - total(kept.map((l) => l.to));
      if (!isSplit(kpi) || !kept.length || !free.length || left < 0) {
        return lines.map((l) => suggested(l.employee.suggested[i]));
      }
      const parts = this.share(
        kpi,
        left,
        free.map((l) => l.employee.suggested[i]),
      );
      return lines.map((l) => (l.typed ? null : suggested(parts[free.indexOf(l)])));
    });
  }

  even(kpi: EmployeeRevisionKpi, quarter: number): void {
    this.apply([kpi], quarter, (_, lines) =>
      this.share(
        kpi,
        this.target(kpi, quarter),
        lines.map(() => 1),
      ).map(suggested),
    );
  }

  clear(kpi: EmployeeRevisionKpi, quarter: number): void {
    this.apply([kpi], quarter, (_, lines) => lines.map(() => ({ value: null, typed: false })));
  }

  undo(): void {
    const last = this.past().at(-1);
    if (last) {
      this.past.update((list) => list.slice(0, -1));
      this.values.set(last);
    }
  }

  rows(): EmployeeRevisionRowInput[] {
    return (this.revision()?.kpis ?? []).flatMap((k) => {
      const quarters = k.quarters.map((q) => {
        const given = this.lines(k, q.index).map((l) => l.to ?? 0);
        return isSplit(k) ? settled(q.newValue, given) : given;
      });
      return k.employees.map((e, i) => ({
        kpiId: k.kpiId,
        employeeId: e.employeeId,
        values: quarters.map((q) => q[i]),
      }));
    });
  }

  private share(kpi: EmployeeRevisionKpi, amount: number, weights: number[]): number[] {
    return distribute(
      amount,
      weights.some((w) => w > 0) ? weights : weights.map(() => 1),
      isMoneyUnit(kpi.unit) ? MONEY_STEP : 1,
    );
  }

  /** `next` gives the new number of each line, or null to leave it. */
  private apply(
    kpis: readonly EmployeeRevisionKpi[],
    quarter: number,
    next: (kpi: EmployeeRevisionKpi, lines: RevisionLine[]) => (Given | null)[],
  ): void {
    const before = this.values();
    const changed = Object.fromEntries(
      kpis.flatMap((kpi) => {
        const lines = this.lines(kpi, quarter);
        return next(kpi, lines).flatMap((given, i): [string, Given][] =>
          given ? [[this.key(kpi, lines[i].employee, quarter), given]] : [],
        );
      }),
    );
    this.past.update((list) => [...list, before]);
    this.values.set({ ...before, ...changed });
  }

  private key(
    kpi: EmployeeRevisionKpi,
    employee: EmployeeRevisionEmployee,
    quarter: number,
  ): string {
    return `${kpi.kpiId}|${employee.employeeId}|${quarter}`;
  }
}
