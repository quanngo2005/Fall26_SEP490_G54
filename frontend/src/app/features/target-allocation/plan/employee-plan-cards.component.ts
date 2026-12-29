import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { ActionIconComponent } from '../../../shared/ui';
import {
  EmployeePlanCellInput,
  EmployeePlanKpi,
  EmployeePlanQuarterInput,
} from '../../../core/employee-plan.models';
import { AdjustSheetComponent } from '../../target-setup/adjust/adjust-sheet.component';
import { PlanPeriodChartComponent } from '../../target-setup/plan/plan-charts.component';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridParse,
  GridRow,
  PlanGridComponent,
} from '../../target-setup/plan/plan-grid.component';
import { isBalance, isSplit, wholeOf } from '../../target-setup/plan/plan-engine';
import { pctOf } from '../../target-setup/plan/plan-number';
import {
  PlanRowPickerComponent,
  RowPickerOption,
} from '../../target-setup/plan/plan-row-picker.component';
import {
  PlanRows,
  signedPercent,
  scopeRow,
  slotRow,
  sourceTone,
} from '../../target-setup/plan/plan-rows';
import { BalanceMethod, CellMatch, EmployeePlanStore } from './employee-plan.store';

export type EmployeePlanStep = 'year' | 'quarter';
export type EmployeePlanView = 'kpi' | 'emp';
export type EmployeePlanFilter = 'all' | 'open' | 'done';

/** What a "clear" button empties, with its label. */
interface RowsClear {
  match: CellMatch;
  count: number;
  label: string;
}

const QUARTERS = [0, 1, 2, 3];
const childId = (kpi: EmployeePlanKpi, employeeId: string) => `${kpi.kpiId}|${employeeId}`;
/** Row under the employees of a KPI: what each quarter of the department still has to give. */
const gapRow = (kpi: EmployeePlanKpi): GridRow => ({
  id: `${kpi.kpiId}||gap`,
  kind: 'note',
  level: 2,
});

/**
 * Steps 1 and 2 of the DM allocation, laid out like the plan of the branch: the KPIs of the department with their
 * employees inside, or the employees with their KPIs inside. The numbers of a KPI row are the department's (given by
 * the branch, read only); the employees may be short or over until the plan is sent.
 */
@Component({
  selector: 'app-employee-plan-cards',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AdjustSheetComponent,
    PlanGridComponent,
    PlanPeriodChartComponent,
    PlanRowPickerComponent,
    ActionIconComponent,
  ],
  templateUrl: './employee-plan-cards.component.html',
  styleUrls: [
    '../../target-setup/plan/plan-cards.scss',
    './employee-plan-cards.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeePlanCardsComponent extends PlanRows {
  protected override readonly store = inject(EmployeePlanStore);

  readonly step = input<EmployeePlanStep>('year');
  readonly view = input<EmployeePlanView>('kpi');
  readonly query = input('');
  readonly filter = input<EmployeePlanFilter>('all');
  /** Picked KPI group and employee; empty for all. */
  readonly group = input('');
  readonly unit = input('');
  /** A sent year: the employee whose targets the manager moves to colleagues. */
  readonly transfer = output<string>();

  protected readonly balanceOptions: readonly Exclude<BalanceMethod, 'EVEN'>[] = [
    'KEEP_OWN',
    'PROPORTIONAL',
    'PREV_ACTUAL',
  ];
  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;
  protected readonly signedPercent = signedPercent;

  protected readonly isSplit = isSplit;

  /** The quarter step has the split KPIs only. */
  private stepKpis(): EmployeePlanKpi[] {
    return this.store.kpis().filter((k) => this.step() === 'year' || isSplit(k));
  }

  protected kpisOf(employeeId: string): EmployeePlanKpi[] {
    return this.store.kpisOf(employeeId).filter((k) => this.step() === 'year' || isSplit(k));
  }

  private passes(done: boolean): boolean {
    return this.filter() === 'all' || (this.filter() === 'done') === done;
  }

  private kpiDone(kpi: EmployeePlanKpi): boolean {
    return this.step() === 'year' ? this.store.yearDone(kpi) : this.store.quarterDone(kpi);
  }

  private isAssigned(kpi: EmployeePlanKpi, employeeId: string): boolean {
    return this.store.assigned(kpi).some((e) => e.employeeId === employeeId);
  }

  protected assignedKpis(employeeId: string): number {
    return this.kpisOf(employeeId).filter((k) => this.isAssigned(k, employeeId)).length;
  }

  /** Quarter step: KPIs of the employee whose quarters do not match the year (an empty year is not given). */
  protected employeeOpen(employeeId: string): number {
    return this.step() === 'year'
      ? 0
      : this.kpisOf(employeeId).filter(
          (k) => this.isAssigned(k, employeeId) && !this.store.quarterRowDone(k, employeeId),
        ).length;
  }

  // ---------------------------------------------------------------- rows

  /** KPIs left by the search, the group and the employee. */
  private readonly candidateKpis = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    const ofUnit = this.unit() ? new Set(this.kpisOf(this.unit())) : null;
    return this.stepKpis().filter(
      (k) =>
        (!q ||
          `${k.code} ${k.name}`.toLowerCase().includes(q) ||
          k.employees.some((e) =>
            this.store.employeeName(e.employeeId).toLowerCase().includes(q),
          )) &&
        this.inGroup(k) &&
        (!ofUnit || ofUnit.has(k)),
    );
  });

  private readonly candidateEmployees = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    return this.store
      .employees()
      .filter(
        (e) =>
          this.listed(e.id) &&
          (!this.group() || this.kpisOf(e.id).some((k) => this.inGroup(k))) &&
          (!q ||
            `${e.name} ${e.code} ${e.jobPositionName ?? ''}`.toLowerCase().includes(q) ||
            this.kpisOf(e.id).some((k) => `${k.code} ${k.name}`.toLowerCase().includes(q))),
      );
  });

  private readonly shownKpis = computed(() =>
    this.candidateKpis().filter((k) => this.passes(this.kpiDone(k))),
  );

  private readonly shownEmployees = computed(() =>
    this.candidateEmployees().filter((e) =>
      this.passes(this.store.employeeDone(e.id, this.step())),
    ),
  );

  /** How many KPIs, or employees, each status leaves. */
  readonly facets = computed(() => {
    const byKpi = this.view() === 'kpi';
    const done = byKpi
      ? this.candidateKpis().map((k) => this.kpiDone(k))
      : this.candidateEmployees().map((e) => this.store.employeeDone(e.id, this.step()));
    const finished = done.filter(Boolean).length;
    return {
      total: byKpi ? this.stepKpis().length : this.store.employees().length,
      all: done.length,
      open: done.length - finished,
      done: finished,
      shown: byKpi ? this.shownKpis().length : this.shownEmployees().length,
    };
  });

  protected readonly summary = computed(() => {
    this.store.version();
    const kpis = this.stepKpis();
    return this.splitSummary(kpis.filter((k) => this.kpiDone(k)).length, kpis.length);
  });
  /** The table has a balance: its link icon needs a word. */
  protected readonly hasLinks = computed(
    () => this.step() === 'quarter' && this.stepKpis().some(isBalance),
  );
  protected readonly legend = computed(() =>
    this.step() === 'year' ? this.changeLegend(this.year()) : [],
  );

  private inGroup(kpi: EmployeePlanKpi): boolean {
    return !this.group() || kpi.groupName === this.group();
  }

  /** The employee the buttons of a KPI act on: the picked row, else the only one the filter lists. */
  private targetUnit(kpiId: string): string | null {
    return this.pickedUnit(kpiId) ?? (this.unit() || null);
  }

  /** The rows of an employee are listed: nobody is picked, or this one is. */
  private listed(employeeId: string): boolean {
    return !this.unit() || employeeId === this.unit();
  }

  protected readonly rows = computed<GridRow[]>(() => {
    this.store.version();
    const rows =
      this.view() === 'kpi'
        ? this.banded(this.shownKpis(), (k) => this.kpiRows(k))
        : this.shownEmployees().flatMap((e) => this.employeeRows(e.id));
    return rows.length ? rows : [slotRow('empty')];
  });

  private kpiRows(kpi: EmployeePlanKpi): GridRow[] {
    const open = this.open().has(kpi.kpiId);
    const row: GridRow = { id: kpi.kpiId, level: 1, open };
    if (!open) {
      return [row];
    }
    const quarter = this.step() === 'quarter';
    return [
      row,
      ...kpi.employees
        .filter((e) => this.listed(e.employeeId))
        .map((e) => ({ id: childId(kpi, e.employeeId), level: 2 as const })),
      ...(quarter && this.store.quarterColumnGaps(kpi).some((g) => !!g) ? [gapRow(kpi)] : []),
      ...(quarter && !isBalance(kpi)
        ? [slotRow('chart', kpi.kpiId)]
        : this.store.editable()
          ? [slotRow('actions', kpi.kpiId)]
          : []),
    ];
  }

  private employeeRows(employeeId: string): GridRow[] {
    const quarter = this.step() === 'quarter';
    return [
      scopeRow('employee', employeeId),
      ...(this.open().has(employeeId)
        ? this.kpisOf(employeeId)
            .filter((k) => this.inGroup(k))
            .flatMap((k): GridRow[] => {
              const id = childId(k, employeeId);
              const open = this.open().has(id);
              return quarter && !isBalance(k)
                ? [{ id, level: 2, open }, ...(open ? [slotRow('chart', id)] : [])]
                : [{ id, level: 2 }];
            })
        : []),
    ];
  }

  expandAll(): void {
    this.open.set(
      new Set(
        this.view() === 'kpi'
          ? this.shownKpis().map((k) => k.kpiId)
          : this.shownEmployees().map((e) => e.id),
      ),
    );
  }

  openFirstPending(): void {
    this.openOnly(
      this.view() === 'kpi'
        ? this.stepKpis().find((k) => !this.kpiDone(k))?.kpiId
        : this.store.employees().find((e) => !this.store.employeeDone(e.id, this.step()))?.id,
    );
  }

  protected kpiById(id: string): EmployeePlanKpi {
    return this.store.kpis().find((k) => k.kpiId === id)!;
  }

  private kpiOf(row: GridRow): EmployeePlanKpi {
    return this.kpiById(row.id.split('|')[0]);
  }

  // ---------------------------------------------------------------- actions

  protected fillKpi(kpi: EmployeePlanKpi): void {
    this.notifyFilled(
      this.step() === 'year'
        ? this.store.fillEmptyYear(kpi)
        : this.store.fillEmptyQuarters((k) => k.kpiId === kpi.kpiId),
    );
  }

  protected fillEmployee(employeeId: string): void {
    if (this.step() === 'quarter') {
      this.notifyFilled(this.store.fillEmptyQuarters((_, e) => e === employeeId));
      return;
    }
    const cells = this.kpisOf(employeeId).flatMap((k) =>
      this.store.splitChanges(k).filter((c) => c.employeeId === employeeId),
    );
    this.store.saveCells(cells, this.localization.targetPlan.fillEmpty);
    this.notifyFilled(cells.length);
  }

  /** The "clear" button of a KPI: the picked employee only, else every employee. */
  protected kpiClear(kpi: EmployeePlanKpi): RowsClear {
    const t = this.localization;
    const employee = this.targetUnit(kpi.kpiId);
    return this.clearOf(
      (k, e) => k.kpiId === kpi.kpiId && (employee === null || e === employee),
      employee === null
        ? this.step() === 'year'
          ? t.employeePlan.clearEmployees
          : t.employeePlan.clearQuarters
        : t.targetPlan.clearYearScope.replace('{name}', this.store.employeeName(employee)),
    );
  }

  /** The "clear" button of an employee: the picked KPI only, else every KPI. */
  protected employeeClear(employeeId: string): RowsClear {
    const t = this.localization.targetPlan;
    const kpi = this.store.kpis().find((k) => k.kpiId === this.pickedKpiId(employeeId));
    return this.clearOf(
      (k, e) => e === employeeId && (kpi ? k.kpiId === kpi.kpiId : this.inGroup(k)),
      kpi ? t.clearYearScope.replace('{name}', kpi.code) : t.clearNumbers,
    );
  }

  private clearOf(match: CellMatch, label: string): RowsClear {
    const count = this.stepKpis()
      .flatMap((k) =>
        k.employees.filter((e) => e.responsible && match(k, e.employeeId)).map((e) => ({ k, e })),
      )
      .filter(({ k, e }) =>
        this.step() === 'year' ? e.year.value !== null : !!this.store.clearedQuarters(k, e, true),
      ).length;
    return { match, count, label };
  }

  protected clear(target: RowsClear): void {
    if (this.step() === 'quarter') {
      this.store.clearQuarters(target.match, true, target.label);
      return;
    }
    const cells: EmployeePlanCellInput[] = this.store
      .kpis()
      .flatMap((k) =>
        k.employees
          .filter((e) => e.year.value !== null && target.match(k, e.employeeId))
          .map((e) => ({ kpiId: k.kpiId, employeeId: e.employeeId, value: null, source: null })),
      );
    this.store.saveCells(cells, target.label);
  }

  protected balance(kpi: EmployeePlanKpi, method: string): void {
    if (this.store.balance(kpi, method as BalanceMethod) === null) {
      this.notify.emit({ kind: 'error', text: this.localization.employeePlan.balance.cannot });
    }
  }

  protected addableEmployees(kpi: EmployeePlanKpi): RowPickerOption[] {
    const shown = new Set(kpi.employees.map((e) => e.employeeId));
    return this.store
      .employees()
      .filter((e) => !shown.has(e.id))
      .map((e) => ({
        id: e.id,
        label: e.name,
        sub: e.code,
        category: e.jobPositionName ?? undefined,
      }));
  }

  protected addableKpis(employeeId: string): RowPickerOption[] {
    const shown = new Set(this.kpisOf(employeeId).map((k) => k.kpiId));
    return this.store
      .kpis()
      .filter((k) => !shown.has(k.kpiId))
      .map((k) => ({
        id: k.kpiId,
        label: `${k.code} · ${k.name}`,
        sub: this.store.unitLabel(k.unit),
        category: k.groupName,
      }));
  }

  protected addEmployees(kpi: EmployeePlanKpi, ids: string[]): void {
    ids.forEach((id) => this.store.addEmployeeToKpi(kpi.kpiId, id));
  }

  protected addKpis(employeeId: string, ids: string[]): void {
    ids.forEach((id) => this.store.addEmployeeToKpi(id, employeeId));
  }

  protected remove(row: GridRow): void {
    const kpi = this.kpiOf(row);
    const employee = this.unitOf(row);
    if (employee) {
      this.store.removeEmployeeFromKpi(kpi.kpiId, employee);
    } else {
      this.store.removeAllEmployeesFromKpi(kpi.kpiId);
    }
  }

  /** Median change of an employee's numbers against last year's actual (a fall counts as growth when less is better). */
  protected employeeGrowth(employeeId: string): number | null {
    const values = this.kpisOf(employeeId)
      .map((k) => {
        const p = pctOf(
          this.store.yearOf(k, employeeId),
          this.lastYear(k, employeeId)?.actual ?? null,
        );
        return p !== null && k.direction === 'LOWER_BETTER' ? -p : p;
      })
      .filter((v): v is number => v !== null)
      .sort((a, b) => a - b);
    return values.length ? values[Math.floor(values.length / 2)] : null;
  }

  // ---------------------------------------------------------------- numbers

  private lastYear(kpi: EmployeePlanKpi, employeeId: string | null) {
    return this.store.historyOf(kpi, employeeId).find((h) => h.year === this.prevYear());
  }

  /** What the department still has to give of a split KPI. */
  private leftOf(kpi: EmployeePlanKpi): number | null {
    return isSplit(kpi) ? kpi.department.year - (this.store.total(kpi) ?? 0) : null;
  }

  private quartersOf(kpi: EmployeePlanKpi, employeeId: string | undefined): (number | null)[] {
    return employeeId
      ? QUARTERS.map((i) => this.store.cell(kpi, employeeId)?.quarters[i]?.value ?? null)
      : QUARTERS.map((i) => kpi.department.quarters[i] ?? null);
  }

  /** The chart of a KPI follows the picked employee, else the department. */
  protected chartOf(ref: string) {
    const row = { id: ref };
    const kpi = this.kpiOf(row);
    const child = this.unitOf(row);
    const employee = child ?? this.targetUnit(kpi.kpiId);
    const history = this.store.historyOf(kpi, employee);
    const past = (key: 'targetQuarters' | 'actualQuarters') =>
      [this.prevYear() - 1, this.prevYear()].flatMap((y) => {
        const values = history.find((h) => h.year === y)?.[key];
        return QUARTERS.map((i) => values?.[i] ?? null);
      });
    return {
      kpi,
      employee: child ?? null,
      heading: this.chartHeading(
        this.localization.targetPlan.chart.byQuarter,
        kpi,
        employee ? this.store.employeeName(employee) : null,
        history,
      ),
      target: past('targetQuarters'),
      actual: past('actualQuarters'),
      plan: this.quartersOf(kpi, employee ?? undefined),
      tick: (v: number) => this.store.format(v, kpi.unit),
      format: (v: number) => this.store.withUnit(v, kpi.unit),
      clear: this.kpiClear(kpi),
    };
  }

  // ---------------------------------------------------------------- table

  protected readonly columns = computed<GridColumn[]>(() => {
    const t = this.localization.targetPlan;
    const e = this.localization.employeePlan;
    const inYear = (label: string, year: number) => label.replace('{year}', `${year}`);
    const actual = inYear(t.col.actualFull, this.prevYear());
    const plan = inYear(t.col.planFull, this.year());
    const quarter = (i: number) => t.col.quarterN.replace('{n}', `${i + 1}`);
    const first: GridColumn[] = [
      {
        key: 'name',
        label: this.view() === 'kpi' ? e.col.kpiEmployee : e.col.employeeKpi,
        width: this.step() === 'year' ? 206 : 190,
        frozen: true,
      },
      { key: 'unit', label: t.col.unit, width: this.step() === 'year' ? 110 : 88 },
    ];
    const last: GridColumn[] = [this.givenColumn(), { key: 'remove', label: '', width: 28 }];
    if (this.step() === 'quarter') {
      return [
        ...first,
        ...QUARTERS.map((i) => ({
          key: `actual-${i}`,
          label: quarter(i),
          group: actual,
          width: this.numberWidth(66),
          numeric: true,
        })),
        {
          key: 'year',
          label: t.col.fullYear,
          group: plan,
          width: this.numberWidth(78),
          numeric: true,
          editable: true,
        },
        ...QUARTERS.map((i) => ({
          key: `plan-${i}`,
          label: quarter(i),
          group: plan,
          // room for the link icon of a balance
          width: this.numberWidth(i === 3 && this.hasLinks() ? 128 : 108),
          numeric: true,
          editable: true,
          deltas: true,
          hint: `${e.quarterFormulaHint}\n${e.quarterFormulaHelp}`,
        })),
        ...last,
      ];
    }
    return [
      ...first,
      ...this.pastColumns(this.prevYear()),
      this.reachedColumn(this.prevYear()),
      {
        key: 'plan',
        label: t.progress.target,
        group: this.yearGroup(this.year()),
        width: this.numberWidth(106),
        numeric: true,
        editable: true,
        hint: `${e.formulaHint}\n${e.formulaHelp}`,
      },
      this.changeColumn(this.year()),
      ...last,
    ];
  });

  protected readonly cell = (row: GridRow, col: GridColumn): GridCell => {
    const kpi = this.kpiOf(row);
    if (row.kind === 'note') {
      return this.gapCell(kpi, col);
    }
    const employee = this.unitOf(row);
    const byKpi = this.view() === 'kpi';
    const year = employee ? this.store.yearOf(kpi, employee) : kpi.department.year;
    const last = this.lastYear(kpi, employee ?? null);
    const [kind, index] = col.key.split('-');
    switch (kind) {
      case 'name': {
        const person = byKpi && this.store.employees().find((e) => e.id === employee);
        return person
          ? { text: person.name, sub: person.code, title: person.jobPositionName ?? undefined }
          : { text: kpi.code, sub: kpi.name };
      }
      case 'unit':
        return { text: byKpi && employee ? '' : this.store.unitLabel(kpi.unit) };
      case 'target':
        return this.numberCell(last?.target, kpi);
      case 'actual':
        return this.numberCell(
          index === undefined ? last?.actual : last?.actualQuarters[Number(index)],
          kpi,
        );
      case 'reached':
        return this.rateCell(kpi, last);
      case 'change':
        return this.changeCell(kpi, year, last);
      case 'year':
        return { ...this.numberCell(year, kpi), strong: !employee };
      case 'given':
        return this.step() === 'quarter' && employee
          ? this.givenQuarters(kpi, employee, year)
          : employee && byKpi
            ? { text: '' }
            : this.givenCell(kpi);
      case 'plan':
        return index === undefined
          ? this.yearCell(kpi, employee, year)
          : this.quarterCell(kpi, employee, Number(index), last?.actualQuarters[Number(index)]);
      default:
        return this.removeCell(kpi, employee);
    }
  };

  /** What the employees of a KPI have been given: their total, else how many have their number. */
  private givenCell(kpi: EmployeePlanKpi): GridCell {
    const assigned = this.store.assigned(kpi);
    const year = this.step() === 'year';
    const done = this.kpiDone(kpi);
    // a target of 0 is complete with nobody on it
    if (isSplit(kpi) && (year || (done && !assigned.length))) {
      return {
        ...this.numberCell(this.store.total(kpi) ?? 0, kpi),
        split: this.splitState(kpi, this.leftOf(kpi), done),
      };
    }
    if (!year && !assigned.length) {
      const { notGiven } = this.localization.targetPlan.branchPanel;
      return { text: '', split: { done: false, note: notGiven } };
    }
    const total = year ? kpi.employees.length : assigned.length;
    const missing = year
      ? total - assigned.length
      : assigned.filter((e) => !this.store.quarterRowDone(kpi, e.employeeId)).length;
    const { people, easier } = this.localization.targetPlan.split;
    const split = this.splitState(kpi, null, done, missing);
    return {
      text: this.countText(people, total - missing, total),
      // everyone has a number, one of them asks for less than the department has to reach
      split:
        !done && !missing && this.store.easier(kpi).length ? { ...split, note: easier } : split,
    };
  }

  /** What the quarters of an employee add up to; for a balance, how many there are. */
  private givenQuarters(kpi: EmployeePlanKpi, employee: string, year: number | null): GridCell {
    if (year === null) {
      return { text: '' };
    }
    const quarters = this.quartersOf(kpi, employee);
    const done = this.store.quarterRowDone(kpi, employee);
    if (isBalance(kpi)) {
      return this.partsCell(kpi, this.localization.targetPlan.split.quarters, quarters, year, done);
    }
    const sum = wholeOf(kpi, quarters)!;
    return { ...this.numberCell(sum, kpi), split: this.splitState(kpi, year - sum, done) };
  }

  /** False for the row of someone who left or no longer works on the KPI. */
  private changeable(kpi: EmployeePlanKpi, employee: string | undefined): boolean {
    return !employee || this.store.cell(kpi, employee)?.responsible !== false;
  }

  /** The lock on the numbers of a row that is not changeable. */
  private keptMark(kpi: EmployeePlanKpi, employee: string): Partial<GridCell> {
    return this.changeable(kpi, employee)
      ? {}
      : { locked: true, title: this.localization.employeePlan.keepsNumbers };
  }

  private yearCell(
    kpi: EmployeePlanKpi,
    employee: string | undefined,
    year: number | null,
  ): GridCell {
    if (!employee) {
      return { ...this.numberCell(year, kpi), strong: true, tone: 'imp' };
    }
    const edit = this.store.editable() && this.changeable(kpi, employee);
    return year === null
      ? { text: '', value: null, edit, tone: edit ? 'empty' : 'na' }
      : {
          ...this.numberCell(year, kpi),
          ...this.keptMark(kpi, employee),
          edit,
          tone: edit ? sourceTone(this.store.cell(kpi, employee)?.year.source) : 'ro',
        };
  }

  private quarterCell(
    kpi: EmployeePlanKpi,
    employee: string | undefined,
    i: number,
    base: number | null | undefined,
  ): GridCell {
    const value = this.quartersOf(kpi, employee)[i];
    if (!employee) {
      return { ...this.periodCell(kpi, value, base ?? null, false), strong: true, tone: 'imp' };
    }
    const edit =
      this.store.editable() &&
      this.changeable(kpi, employee) &&
      this.store.yearOf(kpi, employee) !== null;
    const cell: GridCell = {
      ...this.periodCell(kpi, value, base ?? null, edit),
      ...this.keptMark(kpi, employee),
      ...(edit && value !== null
        ? { tone: sourceTone(this.store.cell(kpi, employee)?.quarters[i]?.source) }
        : {}),
    };
    return isBalance(kpi) && i === 3
      ? this.linkedCell(
          cell,
          this.store.yearOf(kpi, employee),
          this.localization.targetPlan.balance.quarterFollows,
        )
      : cell;
  }

  private gapCell(kpi: EmployeePlanKpi, col: GridColumn): GridCell {
    if (col.key === 'name') {
      return { text: this.localization.targetPlan.branchPanel.left };
    }
    const gap = col.key.startsWith('plan-')
      ? this.store.quarterColumnGaps(kpi)[Number(col.key.slice(5))]
      : null;
    return gap === null ? { text: '' } : this.leftCell(kpi, -gap);
  }

  private removeCell(kpi: EmployeePlanKpi, employee: string | undefined): GridCell {
    const t = this.localization;
    return {
      text: '',
      remove:
        !this.store.editable() || !this.changeable(kpi, employee)
          ? null
          : employee
            ? t.targetPlan.removeDepartmentKpi
                .replace('{kpi}', kpi.code)
                .replace('{name}', this.store.employeeName(employee))
            : t.employeePlan.removeAllEmployees.replace('{kpi}', kpi.code),
    };
  }

  protected readonly parse = (row: GridRow, col: GridColumn, text: string): GridParse => {
    const kpi = this.kpiOf(row);
    const employee = this.unitOf(row)!;
    if (col.key === 'plan') {
      return this.store.read(text, kpi, employee);
    }
    const [q1, q2, q3, q4] = this.quartersOf(kpi, employee);
    return this.store.read(text, kpi, employee, {
      NAM: this.store.yearOf(kpi, employee),
      PBQ: kpi.department.quarters[Number(col.key.slice(5))] ?? null,
      Q1: q1,
      Q2: q2,
      Q3: q3,
      Q4: q4,
    });
  };

  protected commit(changes: GridChange[]): void {
    const cells: EmployeePlanCellInput[] = [];
    const rows = new Map<string, EmployeePlanQuarterInput>();
    // an undo can name a KPI that was taken out of the plan since
    for (const c of changes.filter((x) => this.kpiOf({ id: x.rowId }))) {
      const row = { id: c.rowId };
      const kpi = this.kpiOf(row);
      const employeeId = this.unitOf(row)!;
      if (c.colKey === 'plan') {
        cells.push({ kpiId: kpi.kpiId, employeeId, value: c.value, source: 'USER' });
        continue;
      }
      const current = this.store.cell(kpi, employeeId)?.quarters ?? [];
      const next = rows.get(c.rowId) ?? {
        kpiId: kpi.kpiId,
        employeeId,
        quarters: this.quartersOf(kpi, employeeId),
        sources: QUARTERS.map((i) =>
          current[i]?.value == null
            ? null
            : current[i].source === 'SUGGESTED'
              ? 'SUGGESTED'
              : 'USER',
        ),
      };
      const i = Number(c.colKey.slice(5));
      next.quarters[i] = c.value;
      next.sources![i] = c.value === null ? null : 'USER';
      rows.set(c.rowId, next);
    }
    this.store.saveCells(cells);
    this.store.saveQuarters([...rows.values()]);
  }
}
