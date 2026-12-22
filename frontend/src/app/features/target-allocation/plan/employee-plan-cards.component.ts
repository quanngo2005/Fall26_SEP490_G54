import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { EmployeePlanCellInput, EmployeePlanKpi } from '../../../core/employee-plan.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanHistory } from '../../../core/target-plan.models';
import {
  BarGroup,
  PlanBarsComponent,
  PlanQuarterChartComponent,
} from '../../target-setup/plan/plan-charts.component';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridNotice,
  GridParse,
  GridRow,
  PlanGridComponent,
} from '../../target-setup/plan/plan-grid.component';
import { pctOf } from '../../target-setup/plan/plan-number';
import { PlanQuarterSummaryComponent } from '../../target-setup/plan/plan-quarter-summary.component';
import {
  PlanRowPickerComponent,
  RowPickerOption,
} from '../../target-setup/plan/plan-row-picker.component';
import { BalanceMethod, CellMatch, EmployeePlanStore } from './employee-plan.store';

export type EmployeePlanStep = 'year' | 'quarter';
export type EmployeePlanView = 'kpi' | 'emp';
export type EmployeePlanFilter = 'all' | 'open' | 'done';

/** One grid of a card, built once per card and reading the store on every call. */
interface GridConfig {
  columns: GridColumn[];
  rows: () => GridRow[];
  cell: (row: GridRow, col: GridColumn) => GridCell;
  parse: (row: GridRow, col: GridColumn, text: string) => GridParse;
  address: (row: GridRow, col: GridColumn) => string;
  commit: (changes: GridChange[]) => void;
}

/** What the clear button of a card empties (the picked row, else the whole card), with its label. */
interface CardClear {
  match: CellMatch;
  count: number;
  label: string;
}

const SUM_ROW = '_sum';
const DEPT_ROW = '_dept';
const GAP_ROW = '_gap';
const QUARTERS = [0, 1, 2, 3];

/**
 * Steps 1 and 2 of the DM allocation: one card per KPI (employees as rows) or one card per employee (KPIs as rows),
 * each with an Excel-like grid and a chart. Clicking a row picks it (again unpicks): the chart highlights it and the
 * card's clear button only clears that row. Totals may be short or over the department number: an orange warning only.
 */
@Component({
  selector: 'app-employee-plan-cards',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlanGridComponent,
    PlanBarsComponent,
    PlanQuarterChartComponent,
    PlanQuarterSummaryComponent,
    PlanRowPickerComponent,
  ],
  templateUrl: './employee-plan-cards.component.html',
  styleUrls: ['../../target-setup/plan/plan-cards.scss', './employee-plan-cards.component.scss'],
})
export class EmployeePlanCardsComponent extends LocalizedComponent {
  protected readonly store = inject(EmployeePlanStore);

  readonly step = input<EmployeePlanStep>('year');
  readonly view = input<EmployeePlanView>('kpi');
  readonly query = input('');
  readonly filter = input<EmployeePlanFilter>('all');
  readonly notify = output<GridNotice>();
  /** A sent year: the employee whose targets the manager moves to colleagues. */
  readonly transfer = output<string>();

  private readonly open = signal<ReadonlySet<string>>(new Set());
  private readonly picked = signal<Record<string, string>>({});
  /** "Match the BM number" method chosen per KPI (KEEP_OWN by default). */
  private readonly balanceMethods = signal<Record<string, BalanceMethod>>({});
  protected readonly balanceOptions: readonly BalanceMethod[] = [
    'KEEP_OWN',
    'PROPORTIONAL',
    'PREV_ACTUAL',
  ];
  private readonly grids = new Map<string, GridConfig>();

  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;

  /** KPIs of the step (the quarter step splits SUM KPIs only), grouped, after search and filter. */
  protected readonly kpiGroups = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    const groups: { name: string; kpis: EmployeePlanKpi[] }[] = [];
    for (const k of this.stepKpis()) {
      const hit =
        `${k.code} ${k.name}`.toLowerCase().includes(q) ||
        k.employees.some((e) => this.store.employeeName(e.employeeId).toLowerCase().includes(q));
      if ((q && !hit) || !this.passes(this.kpiDone(k))) {
        continue;
      }
      const group = groups.at(-1);
      if (group?.name === k.groupName) {
        group.kpis.push(k);
      } else {
        groups.push({ name: k.groupName, kpis: [k] });
      }
    }
    return groups;
  });

  protected readonly employeeCards = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    return this.store
      .employees()
      .filter((e) => this.kpisOf(e.id).length > 0)
      .filter(
        (e) =>
          !q ||
          `${e.name} ${e.code} ${e.jobPositionName ?? ''}`.toLowerCase().includes(q) ||
          this.kpisOf(e.id).some((k) => `${k.code} ${k.name}`.toLowerCase().includes(q)),
      )
      .filter((e) => this.passes(this.employeeOpen(e.id) === 0));
  });

  /** AVG / RATIO KPIs keep their year number in every quarter: the quarter step lists them as a note. */
  protected readonly fixedCount = computed(
    () => this.store.kpis().filter((k) => !this.store.isSum(k)).length,
  );

  private stepKpis(): EmployeePlanKpi[] {
    return this.step() === 'quarter'
      ? this.store.kpis().filter((k) => this.store.isSum(k))
      : this.store.kpis();
  }

  protected kpisOf(employeeId: string): EmployeePlanKpi[] {
    return this.store
      .kpisOf(employeeId)
      .filter((k) => this.step() === 'year' || this.store.isSum(k));
  }

  private passes(done: boolean): boolean {
    return this.filter() === 'all' || (this.filter() === 'done') === done;
  }

  protected kpiDone(kpi: EmployeePlanKpi): boolean {
    return this.step() === 'year' ? this.store.yearDone(kpi) : this.store.quarterDone(kpi);
  }

  /** Cells of an employee still to fill in this step (an empty year, or quarters not matching the year). */
  /** KPIs the employee is assigned (a number, not 0 on a SUM KPI), out of the KPIs they are eligible for. */
  protected assignedKpis(employeeId: string): number {
    return this.kpisOf(employeeId).filter((k) =>
      this.store.assigned(k).some((e) => e.employeeId === employeeId),
    ).length;
  }

  /** Quarter step: KPIs assigned to the employee whose quarters do not match the year (empty year = not assigned). */
  protected employeeOpen(employeeId: string): number {
    if (this.step() === 'year') {
      return 0;
    }
    return this.kpisOf(employeeId).filter(
      (k) =>
        this.store.assigned(k).some((e) => e.employeeId === employeeId) &&
        !this.store.quarterRowDone(k, employeeId),
    ).length;
  }

  // ---------------------------------------------------------------- open / pick

  protected isOpen(key: string): boolean {
    return this.open().has(key);
  }

  protected toggle(key: string): void {
    this.open.update((set) => {
      const next = new Set(set);
      if (!next.delete(key)) {
        next.add(key);
      }
      return next;
    });
  }

  expandAll(): void {
    const keys =
      this.view() === 'kpi'
        ? this.stepKpis().map((k) => k.kpiId)
        : this.store.employees().map((e) => e.id);
    this.open.set(new Set(keys));
  }

  collapseAll(): void {
    this.open.set(new Set());
  }

  /** Opens the first card with something left to fill. */
  openFirstPending(): void {
    const first =
      this.view() === 'kpi'
        ? this.stepKpis().find((k) => !this.kpiDone(k))?.kpiId
        : this.store.employees().find((e) => this.employeeOpen(e.id) > 0)?.id;
    if (first) {
      this.open.set(new Set([first]));
    }
  }

  protected pick(cardKey: string, row: GridRow): void {
    this.picked.update((m) => ({ ...m, [cardKey]: row.id }));
  }

  /** Click: picks the row, or unpicks it when it is already picked. */
  protected togglePick(cardKey: string, row: GridRow): void {
    this.picked.update((m) => {
      const { [cardKey]: current, ...rest } = m;
      return current === row.id ? rest : { ...rest, [cardKey]: row.id };
    });
  }

  protected pickedId(cardKey: string): string | null {
    return this.picked()[cardKey] ?? null;
  }

  /** The picked data row (an employee or a KPI), or null for none, a total row or a group band. */
  private pickedRow(cardKey: string): string | null {
    const id = this.picked()[cardKey];
    return id === undefined || id.startsWith('_') || id.startsWith('band:') ? null : id;
  }

  // ---------------------------------------------------------------- card actions

  protected fillKpi(kpi: EmployeePlanKpi): void {
    const n =
      this.step() === 'year'
        ? this.store.fillEmptyYear(kpi)
        : this.store.fillEmptyQuarters((k) => k.kpiId === kpi.kpiId);
    this.filled(n);
  }

  protected fillEmployee(employeeId: string): void {
    const n =
      this.step() === 'year'
        ? this.fillEmployeeYears(employeeId)
        : this.store.fillEmptyQuarters((_, e) => e === employeeId);
    this.filled(n);
  }

  private fillEmployeeYears(employeeId: string): number {
    const cells = this.kpisOf(employeeId).flatMap((k) =>
      this.store.splitChanges(k).filter((c) => c.employeeId === employeeId),
    );
    this.store.saveCells(cells, this.localization.targetPlan.fillEmpty);
    return cells.length;
  }

  private filled(n: number): void {
    const t = this.localization.targetPlan;
    this.notify.emit({ kind: 'ok', text: n ? t.filled.replace('{n}', `${n}`) : t.nothingToFill });
  }

  protected kpiClear(kpi: EmployeePlanKpi): CardClear {
    const employee = this.pickedRow(kpi.kpiId);
    const t = this.localization.employeePlan;
    return this.clearOf(
      (k, e) => k.kpiId === kpi.kpiId && (employee === null || e === employee),
      employee === null
        ? this.step() === 'year'
          ? t.clearEmployees
          : t.clearQuarters
        : t.clearRow.replace('{name}', this.store.employeeName(employee)),
    );
  }

  protected employeeClear(employeeId: string): CardClear {
    const kpiId = this.pickedRow(employeeId);
    const kpi = this.store.kpis().find((k) => k.kpiId === kpiId);
    const name = this.store.employeeName(employeeId);
    return this.clearOf(
      (k, e) => e === employeeId && (!kpi || k.kpiId === kpi.kpiId),
      this.localization.employeePlan.clearRow.replace(
        '{name}',
        kpi ? `${kpi.code} · ${name}` : name,
      ),
    );
  }

  private clearOf(match: CellMatch, label: string): CardClear {
    let count = 0;
    for (const k of this.stepKpis()) {
      for (const e of k.employees.filter((x) => match(k, x.employeeId))) {
        count +=
          this.step() === 'year'
            ? e.year.value === null
              ? 0
              : 1
            : e.quarters.some((q) => q.value !== null)
              ? 1
              : 0;
      }
    }
    return { match, count, label };
  }

  protected clear(target: CardClear): void {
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

  // ---------------------------------------------------------------- card line helpers

  protected prev(history: PlanHistory[]): PlanHistory | undefined {
    return history.find((h) => h.year === this.prevYear());
  }

  protected change(
    now: number | null,
    base: number | null | undefined,
    kpi: EmployeePlanKpi,
  ): { text: string; good: boolean } | null {
    const p = pctOf(now, base ?? null);
    if (p === null) {
      return null;
    }
    const good = kpi.direction === 'LOWER_BETTER' ? p <= 0 : p >= 0;
    return { text: `${p >= 0 ? '▲ +' : '▼ '}${p.toFixed(1).replace('.', ',')}%`, good };
  }

  protected percent(a: number | null | undefined, b: number | null | undefined): string {
    return a == null || !b ? '—' : `${((a / b) * 100).toFixed(1).replace('.', ',')}%`;
  }

  protected signed(value: number, kpi: EmployeePlanKpi): string {
    return value === 0
      ? '0'
      : `${value > 0 ? '+' : '−'}${this.store.format(Math.abs(value), kpi.unit)}`;
  }

  protected balanceMethod(kpi: EmployeePlanKpi): BalanceMethod {
    return this.balanceMethods()[kpi.kpiId] ?? 'KEEP_OWN';
  }

  protected setBalanceMethod(kpi: EmployeePlanKpi, method: BalanceMethod): void {
    this.balanceMethods.update((m) => ({ ...m, [kpi.kpiId]: method }));
  }

  /** Preview of "match the BM number": changed cells, or null when the kept numbers alone exceed the department. */
  protected balancePreview(kpi: EmployeePlanKpi): number | null {
    return this.store.balanceChanges(kpi, this.balanceMethod(kpi))?.length ?? null;
  }

  protected applyBalance(kpi: EmployeePlanKpi): void {
    const n = this.store.balance(kpi, this.balanceMethod(kpi));
    if (n === null) {
      this.notify.emit({ kind: 'error', text: this.localization.employeePlan.balance.cannot });
    }
  }

  /** The rule line of a KPI card: how its numbers add up, and how far the draft is from the department number. */
  protected ruleText(kpi: EmployeePlanKpi): string {
    const t = this.localization.employeePlan;
    if (!this.store.isSum(kpi)) {
      return t.ruleAverage;
    }
    const gap = this.store.gap(kpi) ?? 0;
    const department = this.store.format(kpi.department.year, kpi.unit);
    if (gap === 0) {
      return t.ruleSum.replace('{dept}', department);
    }
    return (gap < 0 ? t.ruleShort : t.ruleOver)
      .replace('{n}', this.store.format(Math.abs(gap), kpi.unit))
      .replace('{dept}', department);
  }

  protected kpiStatus(kpi: EmployeePlanKpi): { text: string; tone: string } {
    const t = this.localization.employeePlan.status;
    if (this.step() === 'quarter') {
      const open = this.store
        .assigned(kpi)
        .filter((e) => !this.store.quarterRowDone(kpi, e.employeeId)).length;
      return open
        ? { text: t.rowsOpen.replace('{n}', `${open}`), tone: 'warn' }
        : { text: t.match, tone: 'ok' };
    }
    const gap = this.store.gap(kpi) ?? 0;
    if (!this.store.assigned(kpi).length && kpi.department.year !== 0) {
      return { text: t.noneAssigned, tone: 'err' };
    }
    if (gap < 0) {
      return { text: t.short, tone: 'warn' };
    }
    if (gap > 0) {
      return { text: t.over, tone: 'warn' };
    }
    return { text: this.store.isSum(kpi) ? t.match : t.filled, tone: 'ok' };
  }

  protected employeeStatus(employeeId: string): { text: string; tone: string } {
    const t = this.localization.employeePlan.status;
    const open = this.employeeOpen(employeeId);
    if (open) {
      return { text: t.kpisLeft.replace('{n}', `${open}`), tone: 'err' };
    }
    const off = this.kpisOf(employeeId).filter((k) => (this.store.gap(k) ?? 0) !== 0).length;
    return off
      ? { text: t.kpisOff.replace('{n}', `${off}`), tone: 'warn' }
      : { text: t.complete, tone: 'ok' };
  }

  /** Median change of an employee's numbers against last year's actual (lower-better KPIs count a fall as growth). */
  protected employeeGrowth(employeeId: string): number | null {
    const values = this.kpisOf(employeeId)
      .map((k) => {
        const p = pctOf(
          this.store.yearOf(k, employeeId),
          this.prev(this.store.historyOf(k, employeeId))?.actual ?? null,
        );
        return p === null ? null : k.direction === 'LOWER_BETTER' ? -p : p;
      })
      .filter((v): v is number => v !== null)
      .sort((a, b) => a - b);
    return values.length ? values[Math.floor(values.length / 2)] : null;
  }

  protected formatter(kpi: EmployeePlanKpi): (v: number) => string {
    return (v) => `${this.store.format(v, kpi.unit)} ${this.store.unitLabel(kpi.unit)}`;
  }

  protected ticker(kpi: EmployeePlanKpi): (v: number) => string {
    return (v) => this.store.format(v, kpi.unit);
  }

  // ---------------------------------------------------------------- charts

  /** Employees of a KPI card (last-year target, actual, plan); the picked one is highlighted. */
  protected kpiBars(kpi: EmployeePlanKpi): BarGroup[] {
    const picked = this.pickedRow(kpi.kpiId);
    return kpi.employees.map((e) => {
      const prev = this.prev(e.history);
      return {
        label: this.store.employeeName(e.employeeId).split(' ').slice(-2).join(' '),
        values: [prev?.target ?? null, prev?.actual ?? null, e.year.value],
        picked: e.employeeId === picked,
        format: this.formatter(kpi),
      };
    });
  }

  /** KPIs of an employee card, each on its own scale; the note is the plan against last year's actual. */
  protected employeeBars(employeeId: string): BarGroup[] {
    const picked = this.pickedRow(employeeId);
    const t = this.localization.targetPlan;
    return this.kpisOf(employeeId).map((k) => {
      const value = this.store.yearOf(k, employeeId);
      const prev = this.prev(this.store.historyOf(k, employeeId));
      const c = this.change(value, prev?.actual, k);
      return {
        label: k.code,
        values: [prev?.target ?? null, prev?.actual ?? null, value],
        note: value === null ? t.notEntered : (c?.text.replace(/[▲▼] /, '') ?? '—'),
        noteTone: value === null || !c ? 'muted' : c.good ? 'up' : 'down',
        picked: k.kpiId === picked,
        format: this.formatter(k),
      };
    });
  }

  /** The quarter chart of a KPI card follows the picked employee, else the department total. */
  protected kpiScope(kpi: EmployeePlanKpi): string | null {
    return this.pickedRow(kpi.kpiId);
  }

  /** The quarter chart of an employee card follows the picked KPI, else the employee's first KPI. */
  protected employeeScopeKpi(employeeId: string): EmployeePlanKpi | undefined {
    const kpis = this.kpisOf(employeeId);
    return kpis.find((k) => k.kpiId === this.pickedRow(employeeId)) ?? kpis[0];
  }

  protected planSeries(kpi: EmployeePlanKpi, employeeId: string | null): (number | null)[] {
    if (employeeId !== null) {
      return (
        this.store.cell(kpi, employeeId)?.quarters.map((q) => q.value) ?? [null, null, null, null]
      );
    }
    return QUARTERS.map((i) => {
      const values = kpi.employees
        .map((e) => e.quarters[i]?.value ?? null)
        .filter((v) => v !== null);
      return values.length ? values.reduce<number>((s, v) => s + (v ?? 0), 0) : null;
    });
  }

  protected pastSeries(
    kpi: EmployeePlanKpi,
    employeeId: string | null,
    key: 'targetQuarters' | 'actualQuarters',
  ): (number | null)[] {
    const history = this.store.historyOf(kpi, employeeId);
    return [this.prevYear() - 1, this.prevYear()].flatMap(
      (y) => history.find((h) => h.year === y)?.[key] ?? [null, null, null, null],
    );
  }

  protected chartHeading(kpi: EmployeePlanKpi, employeeId: string | null): string {
    const scope =
      employeeId === null
        ? this.localization.employeePlan.departmentTotal
        : this.store.employeeName(employeeId);
    return `${kpi.code} · ${scope}`;
  }

  // ---------------------------------------------------------------- grids

  protected addableEmployeeOptions(kpi: EmployeePlanKpi): RowPickerOption[] {
    const shownIds = new Set(kpi.employees.map((e) => e.employeeId));
    return this.store
      .employees()
      .filter((e) => !shownIds.has(e.id))
      .map((e) => ({
        id: e.id,
        label: e.name,
        sub: e.code,
        category: e.jobPositionName ?? undefined,
      }));
  }

  protected addEmployee(kpi: EmployeePlanKpi, employeeId: string): void {
    this.store.addEmployeeToKpi(kpi.kpiId, employeeId);
  }

  protected pickedEmployeeInKpi(kpi: EmployeePlanKpi): string | null {
    const id = this.pickedId(kpi.kpiId);
    if (!id || id === SUM_ROW || id === DEPT_ROW || id === GAP_ROW) {
      return null;
    }
    return id;
  }

  protected removePickedEmployee(kpi: EmployeePlanKpi): void {
    const empId = this.pickedEmployeeInKpi(kpi);
    if (!empId) {
      return;
    }
    this.store.removeEmployeeFromKpi(kpi.kpiId, empId);
  }

  protected addableKpiOptionsForEmployee(employeeId: string): RowPickerOption[] {
    const shownIds = new Set(this.kpisOf(employeeId).map((k) => k.kpiId));
    return this.store
      .kpis()
      .filter((k) => !shownIds.has(k.kpiId))
      .map((k) => ({
        id: k.kpiId,
        label: `${k.code} · ${k.name}`,
        sub: this.store.unitLabel(k.unit),
        category: k.groupName,
      }));
  }

  protected addKpiToEmployee(employeeId: string, kpiId: string): void {
    this.store.addEmployeeToKpi(kpiId, employeeId);
  }

  protected pickedKpiInEmployee(employeeId: string): string | null {
    const id = this.pickedId(employeeId);
    return id && !id.startsWith('band:') ? id : null;
  }

  protected removePickedKpiFromEmployee(employeeId: string): void {
    const kpiId = this.pickedKpiInEmployee(employeeId);
    if (!kpiId) {
      return;
    }
    this.store.removeEmployeeFromKpi(kpiId, employeeId);
  }

  protected kpiGrid(kpiId: string): GridConfig {
    const key = `k:${kpiId}:${this.step()}:${this.i18n.currentLanguage()}`;
    const cached = this.grids.get(key);
    if (cached) {
      return cached;
    }
    const kpi = () => this.store.kpis().find((k) => k.kpiId === kpiId)!;
    const config: GridConfig = {
      columns: [this.nameColumn(), ...this.valueColumns(false)],
      rows: () => [...kpi().employees.map((e) => ({ id: e.employeeId })), ...this.totalRows(kpi())],
      cell: (row, col) => this.cellOf(kpi(), row.id, col),
      parse: (row, col, text) => this.parseOf(kpi(), row.id, col, text),
      address: (row, col) => `${kpi().code} › ${this.rowName(kpi(), row.id)} › ${col.label}`,
      commit: (changes) =>
        this.commitChanges(changes.map((c) => ({ ...c, kpiId, employeeId: c.rowId }))),
    };
    this.grids.set(key, config);
    return config;
  }

  protected employeeGrid(employeeId: string): GridConfig {
    const key = `e:${employeeId}:${this.step()}:${this.i18n.currentLanguage()}`;
    const cached = this.grids.get(key);
    if (cached) {
      return cached;
    }
    const kpi = (row: GridRow) => this.store.kpis().find((k) => k.kpiId === row.id)!;
    const t = this.localization.targetPlan.col;
    const config: GridConfig = {
      columns: [
        { key: 'kpi', label: t.kpi, width: 240, frozen: true },
        ...(this.step() === 'year' ? [{ key: 'unit', label: t.unit, width: 72 }] : []),
        ...this.valueColumns(true),
      ],
      rows: () => {
        const rows: GridRow[] = [];
        let group = '';
        for (const k of this.kpisOf(employeeId)) {
          if (k.groupName !== group) {
            group = k.groupName;
            rows.push({ id: `band:${group}`, band: group });
          }
          rows.push({ id: k.kpiId });
        }
        return rows;
      },
      cell: (row, col) => this.cellOf(kpi(row), employeeId, col),
      parse: (row, col, text) => this.parseOf(kpi(row), employeeId, col, text),
      address: (row, col) =>
        `${this.store.employeeName(employeeId)} › ${kpi(row).code} › ${col.label}`,
      commit: (changes) =>
        this.commitChanges(changes.map((c) => ({ ...c, kpiId: c.rowId, employeeId }))),
    };
    this.grids.set(key, config);
    return config;
  }

  private nameColumn(): GridColumn {
    return {
      key: 'name',
      label: this.localization.employeePlan.col.employee,
      width: 210,
      frozen: true,
    };
  }

  /** Year step: last year, the plan and its comparisons; quarter step: the year and 4 editable quarters. */
  private valueColumns(employeeCard: boolean): GridColumn[] {
    const t = this.localization.targetPlan.col;
    const e = this.localization.employeePlan.col;
    const prev = this.prevYear();
    if (this.step() === 'quarter') {
      return [
        {
          key: 'yearValue',
          label: e.year.replace('{year}', `${this.year()}`),
          width: 116,
          numeric: true,
        },
        ...QUARTERS.map((i) => ({
          key: `q${i}`,
          label: `Q${i + 1}`,
          width: 104,
          numeric: true,
          editable: true,
        })),
        { key: 'total', label: t.quarterTotal, width: 100, numeric: true },
        { key: 'diff', label: t.gap, width: 92, numeric: true },
      ];
    }
    return [
      { key: 'mt', label: t.target.replace('{year}', `${prev}`), width: 104, numeric: true },
      { key: 'tt', label: t.actual.replace('{year}', `${prev}`), width: 108, numeric: true },
      { key: 'ht', label: t.achieved, width: 64, numeric: true },
      {
        key: 'plan',
        label: t.plan.replace('{year}', `${this.year()}`),
        width: 124,
        numeric: true,
        editable: true,
      },
      { key: 'vsActual', label: t.vsActual.replace('{year}', `${prev}`), width: 92, numeric: true },
      ...(employeeCard
        ? [
            {
              key: 'dept',
              label: e.department.replace('{year}', `${this.year()}`),
              width: 112,
              numeric: true,
            },
          ]
        : []),
      { key: 'share', label: e.share, width: 140, numeric: true },
    ];
  }

  private rowName(kpi: EmployeePlanKpi, rowId: string): string {
    const e = this.localization.employeePlan;
    return rowId === SUM_ROW
      ? e.sumRow
      : rowId === DEPT_ROW
        ? e.deptRow
        : rowId === GAP_ROW
          ? e.gapRow
          : this.store.employeeName(rowId);
  }

  /** One cell of either card: `employeeId` is the row's employee (KPI card) or the card's (employee card). */
  private cellOf(kpi: EmployeePlanKpi, employeeId: string, col: GridColumn): GridCell {
    if (employeeId === GAP_ROW) {
      return this.gapCell(kpi, col);
    }
    if (employeeId === SUM_ROW || employeeId === DEPT_ROW) {
      return this.totalCell(kpi, employeeId, col);
    }
    const e = this.localization.employeePlan;
    const cell = this.store.cell(kpi, employeeId);
    const value = cell?.year.value ?? null;
    const prev = this.prev(cell?.history ?? []);
    const editable = this.store.editable();
    switch (col.key) {
      case 'name': {
        const person = this.store.employees().find((x) => x.id === employeeId);
        return {
          text: person?.name ?? employeeId,
          sub: [person?.code, person?.jobPositionName].filter(Boolean).join(' · '),
          missing: false,
        };
      }
      case 'kpi':
        return { text: kpi.code, sub: kpi.name };
      case 'unit':
        return { text: this.store.unitLabel(kpi.unit), tone: 'ro' };
      case 'mt':
      case 'tt': {
        const v = col.key === 'mt' ? (prev?.target ?? null) : (prev?.actual ?? null);
        return {
          text: v === null ? '—' : this.store.format(v, kpi.unit),
          value: v,
          unit: kpi.unit,
          tone: 'ro',
        };
      }
      case 'ht':
        return { text: this.percent(prev?.actual, prev?.target), tone: 'ro' };
      case 'plan':
        return {
          text: this.store.format(value, kpi.unit),
          edit: editable,
          value,
          unit: kpi.unit,
          tone: value === null ? 'empty' : cell?.year.source === 'SUGGESTED' ? 'sug' : 'user',
        };
      case 'vsActual':
        return {
          text: '',
          delta: this.change(value, prev?.actual, kpi) ?? { text: '—', good: true },
        };
      case 'dept':
        return {
          text: this.store.format(kpi.department.year, kpi.unit),
          value: kpi.department.year,
          unit: kpi.unit,
          tone: 'ro',
        };
      case 'share': {
        if (!this.store.isSum(kpi)) {
          return {
            text: '',
            delta: this.change(value, kpi.department.year, kpi),
            sub: e.ownNumber,
          };
        }
        const prevTotal = this.prev(kpi.history)?.actual;
        return {
          text: `${this.percent(prev?.actual, prevTotal)} → ${this.percent(value, kpi.department.year)}`,
        };
      }
      case 'yearValue':
        return {
          text: value === null ? '—' : this.store.format(value, kpi.unit),
          value,
          unit: kpi.unit,
          tone: 'ro',
          missing: false,
        };
      case 'total':
        return this.rowQuarterTotal(kpi, employeeId);
      case 'diff':
        return this.rowQuarterDiff(kpi, employeeId);
      default: {
        const i = Number(col.key.slice(1));
        const q = cell?.quarters[i];
        return {
          text: this.store.format(q?.value ?? null, kpi.unit),
          edit: editable && value !== null,
          value: q?.value ?? null,
          unit: kpi.unit,
          tone:
            value === null
              ? 'na'
              : q?.value == null
                ? 'empty'
                : q.source === 'SUGGESTED'
                  ? 'sug'
                  : 'user',
        };
      }
    }
  }

  private rowQuarterTotal(kpi: EmployeePlanKpi, employeeId: string): GridCell {
    const cell = this.store.cell(kpi, employeeId);
    const q = cell?.quarters.map((v) => v.value) ?? [];
    const total =
      q.length === 4 && q.every((v) => v !== null)
        ? q.reduce<number>((s, v) => s + (v ?? 0), 0)
        : null;
    return {
      text: total === null ? '' : this.store.format(total, kpi.unit),
      value: total,
      unit: kpi.unit,
      tone: 'ro',
    };
  }

  private rowQuarterDiff(kpi: EmployeePlanKpi, employeeId: string): GridCell {
    const cell = this.store.cell(kpi, employeeId);
    const year = cell?.year.value ?? null;
    const q = cell?.quarters.map((v) => v.value) ?? [];
    const total =
      q.length === 4 && q.every((v) => v !== null)
        ? q.reduce<number>((s, v) => s + (v ?? 0), 0)
        : null;
    const gap = total === null || year === null ? null : total - year;
    if (gap === null) {
      return { text: '', tone: 'ro' };
    }
    const text =
      gap === 0 ? '0' : `${gap > 0 ? '+' : '−'}${this.store.format(Math.abs(gap), kpi.unit)}`;
    return {
      text,
      tone: 'ro',
      badge: gap !== 0 ? { text, tone: 'err' } : undefined,
    };
  }

  /** Total row (employees) and department row (the BM number and the gap) of a KPI card. */
  /** Bold total rows under the employees; a SUM KPI also gets "gap = assigned − department", red when off. */
  private totalRows(kpi: EmployeePlanKpi): GridRow[] {
    const rows: GridRow[] = [
      { id: SUM_ROW, kind: 'first' },
      { id: DEPT_ROW, kind: 'total' },
    ];
    if (this.store.isSum(kpi)) {
      const off =
        (this.store.gap(kpi) ?? 0) !== 0 ||
        (this.step() === 'quarter' && this.store.quarterColumnGaps(kpi).some((g) => !!g));
      rows.push({ id: GAP_ROW, kind: off ? 'bad' : 'total' });
    }
    return rows;
  }

  private gapCell(kpi: EmployeePlanKpi, col: GridColumn): GridCell {
    const signed = (v: number | null): GridCell => ({
      text:
        v === null
          ? ''
          : `${v > 0 ? '+' : v < 0 ? '−' : ''}${this.store.format(Math.abs(v), kpi.unit)}`,
      tone: 'ro',
    });
    if (col.key === 'name') {
      return { text: this.localization.employeePlan.gapRow, tone: 'ro' };
    }
    if (col.key === 'plan' || col.key === 'yearValue') {
      return signed(this.store.gap(kpi));
    }
    return col.key.startsWith('q')
      ? signed(this.store.quarterColumnGaps(kpi)[Number(col.key.slice(1))] ?? null)
      : { text: '', tone: 'ro' };
  }

  private totalCell(kpi: EmployeePlanKpi, rowId: string, col: GridColumn): GridCell {
    const e = this.localization.employeePlan;
    const isSum = this.store.isSum(kpi);
    const agg = (values: (number | null)[]) => {
      const set = values.filter((v): v is number => v !== null);
      return set.length
        ? isSum
          ? set.reduce((s, v) => s + v, 0)
          : set.reduce((s, v) => s + v, 0) / set.length
        : null;
    };
    const shown = (v: number | null): GridCell => ({
      text: v === null ? '—' : this.store.format(v, kpi.unit),
      value: v,
      unit: kpi.unit,
      tone: 'ro',
    });
    const total = agg(kpi.employees.map((x) => x.year.value));
    if (col.key === 'name') {
      return { text: rowId === SUM_ROW ? (isSum ? e.sumRow : e.avgRow) : e.deptRow, tone: 'ro' };
    }
    if (rowId === SUM_ROW) {
      switch (col.key) {
        case 'mt':
          return shown(agg(kpi.employees.map((x) => this.prev(x.history)?.target ?? null)));
        case 'tt':
          return shown(agg(kpi.employees.map((x) => this.prev(x.history)?.actual ?? null)));
        case 'plan':
        case 'yearValue':
          return shown(total);
        case 'share':
          return { text: isSum ? this.percent(total, kpi.department.year) : '', tone: 'ro' };
        default:
          return col.key.startsWith('q') && isSum
            ? shown(
                agg(kpi.employees.map((x) => x.quarters[Number(col.key.slice(1))]?.value ?? null)),
              )
            : { text: '', tone: 'ro' };
      }
    }
    const prev = this.prev(kpi.history);
    switch (col.key) {
      case 'mt':
        return shown(prev?.target ?? null);
      case 'tt':
        return shown(prev?.actual ?? null);
      case 'ht':
        return { text: this.percent(prev?.actual, prev?.target), tone: 'ro' };
      case 'plan':
      case 'yearValue':
        return shown(kpi.department.year);
      case 'vsActual':
        return { text: '', delta: this.change(kpi.department.year, prev?.actual, kpi) };
      case 'share': {
        const gap = this.store.gap(kpi);
        if (!isSum) {
          return { text: e.notAdded, tone: 'ro' };
        }
        return gap === null
          ? { text: '', tone: 'ro' }
          : {
              text: '',
              badge: {
                text:
                  gap === 0
                    ? e.check.match
                    : `${gap > 0 ? e.overBy : e.shortBy} ${this.store.format(Math.abs(gap), kpi.unit)}`,
                tone: gap === 0 ? 'ok' : 'warn',
              },
            };
      }
      case 'check': {
        const off = this.store.quarterColumnGaps(kpi).filter((g) => g !== null && g !== 0).length;
        return {
          text: '',
          badge: off ? { text: e.columnsOff.replace('{n}', `${off}`), tone: 'warn' } : null,
        };
      }
      default: {
        if (!col.key.startsWith('q')) {
          return { text: '', tone: 'ro' };
        }
        const i = Number(col.key.slice(1));
        const gap = this.store.quarterColumnGaps(kpi)[i];
        return {
          ...shown(kpi.department.quarters[i] ?? null),
          sub: gap ? this.signed(gap, kpi) : undefined,
        };
      }
    }
  }

  private parseOf(
    kpi: EmployeePlanKpi,
    employeeId: string,
    col: GridColumn,
    text: string,
  ): GridParse {
    const cell = this.store.cell(kpi, employeeId);
    if (col.key === 'plan') {
      return this.store.read(text, kpi, employeeId);
    }
    const q = cell?.quarters.map((v) => v.value) ?? [];
    return this.store.read(text, kpi, employeeId, {
      NAM: cell?.year.value ?? null,
      PBQ: kpi.department.quarters[Number(col.key.slice(1))] ?? null,
      Q1: q[0] ?? null,
      Q2: q[1] ?? null,
      Q3: q[2] ?? null,
      Q4: q[3] ?? null,
    });
  }

  /** Grid edits: year numbers become cells, quarter edits become whole quarter rows of the employee. */
  private commitChanges(changes: (GridChange & { kpiId: string; employeeId: string })[]): void {
    const cells = changes
      .filter((c) => c.colKey === 'plan')
      .map((c) => ({
        kpiId: c.kpiId,
        employeeId: c.employeeId,
        value: c.value,
        source: 'USER' as const,
      }));
    this.store.saveCells(cells);
    const rows = new Map<
      string,
      {
        kpiId: string;
        employeeId: string;
        quarters: (number | null)[];
        sources: ('USER' | 'SUGGESTED' | null)[];
      }
    >();
    for (const c of changes.filter((x) => x.colKey.startsWith('q'))) {
      const key = `${c.kpiId}|${c.employeeId}`;
      if (!rows.has(key)) {
        const current =
          this.store.cell(
            this.store.kpis().find((k) => k.kpiId === c.kpiId)!,
            c.employeeId,
          )?.quarters ?? [];
        rows.set(key, {
          kpiId: c.kpiId,
          employeeId: c.employeeId,
          quarters: QUARTERS.map((i) => current[i]?.value ?? null),
          sources: QUARTERS.map((i) =>
            current[i]?.source === 'SUGGESTED'
              ? 'SUGGESTED'
              : current[i]?.value == null
                ? null
                : 'USER',
          ),
        });
      }
      const row = rows.get(key)!;
      const i = Number(c.colKey.slice(1));
      row.quarters[i] = c.value;
      row.sources[i] = c.value === null ? null : 'USER';
    }
    this.store.saveQuarters([...rows.values()]);
  }
}
