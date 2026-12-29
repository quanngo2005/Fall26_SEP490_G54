import { isEasier } from '../../target-setup/adjust/outlook';
import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { concat, last, map, Observable, of, switchMap, tap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import {
  EmployeeAdjustRow,
  EmployeePlan,
  EmployeePlanCell,
  EmployeePlanCellInput,
  EmployeePlanDraftItem,
  EmployeePlanKpi,
  EmployeePlanQuarterInput,
  EmployeePlanSecondaryInput,
  EmployeePlanSnapshot,
  EmployeePlanSource,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanHistory, PlanValue } from '../../../core/target-plan.models';
import {
  DeptMethod,
  distribute,
  isBalance,
  isSplit,
  matchQuarters,
  splitDepartments,
  stepOf,
  wholeOf,
} from '../../target-setup/plan/plan-engine';
import {
  evaluate,
  fromInput,
  isFormula,
  maxExceeded,
  MoneyUnit,
  scaleOf,
  toInput,
  toShown,
  unitName,
  wholeNumber,
} from '../../target-setup/plan/plan-number';
import { SaveQueue } from '../../target-setup/plan/save-queue';

export type BalanceMethod = 'KEEP_OWN' | 'PROPORTIONAL' | 'PREV_ACTUAL' | 'EVEN';

/** Quarter suggestion: the department's quarter shape (BM), the employee's last-year actual shape, or 4 equal parts. */
export type EmployeeQuarterMethod = 'DEPT_SHAPE' | 'SEASON_PREV' | 'EVEN';
/** Employee split methods offered to the DM (a subset of the department engines). */
export type EmployeeMethod = Extract<DeptMethod, 'MOMENTUM_FLOOR' | 'PREV_ACTUAL' | 'PREV_TARGET'>;
export const EMPLOYEE_METHODS: readonly EmployeeMethod[] = [
  'MOMENTUM_FLOOR',
  'PREV_ACTUAL',
  'PREV_TARGET',
];
export const EMPLOYEE_QUARTER_METHODS: readonly EmployeeQuarterMethod[] = [
  'DEPT_SHAPE',
  'SEASON_PREV',
  'EVEN',
];

export interface EmployeePlanPrefs {
  employeeMethod: EmployeeMethod;
  quarterMethod: EmployeeQuarterMethod;
  money: MoneyUnit;
  moneyStep: number;
}

const PREFS_KEY = 'bpms_employee_plan_prefs';
const DEFAULT_PREFS: EmployeePlanPrefs = {
  employeeMethod: 'MOMENTUM_FLOOR',
  quarterMethod: 'DEPT_SHAPE',
  money: 'trieu',
  moneyStep: 1e7,
};
const EMPTY: PlanValue = { value: null, source: null };

/** Picks the (KPI, employee) cells a bulk action applies to. */
export type CellMatch = (kpi: EmployeePlanKpi, employeeId: string) => boolean;

interface UndoEntry {
  label: string;
  cells: EmployeePlanCellInput[];
  quarters: EmployeePlanQuarterInput[];
}

const sumOf = (values: readonly (number | null)[]): number =>
  values.reduce<number>((s, v) => s + (v ?? 0), 0);

/**
 * State of the DM allocation page: the employee plan of one department and year, the toolbar settings, completion
 * counts and every write. Before publishing each write is one request (a flexible draft: totals may be short or over).
 * After publishing the edits stay on screen until "send again", which adjusts each changed KPI with a reason.
 */
@Injectable()
export class EmployeePlanStore {
  private readonly api = inject(EmployeePlanService);
  private readonly i18n = inject(I18nService);

  readonly departmentId = signal<string | null>(null);
  readonly plan = signal<EmployeePlan | null>(null);
  readonly saving = signal(false);
  private readonly queue = new SaveQueue(this.saving, (error) => this.notifyError(error));
  readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  private messageTimer?: ReturnType<typeof setTimeout>;
  readonly prefs = signal<EmployeePlanPrefs>(this.readPrefs());
  /** Bumped after every change so the grids re-read their cells. */
  readonly version = signal(0);
  readonly canUndo = signal(false);
  private readonly undoStack: UndoEntry[] = [];

  readonly drafts = signal<EmployeePlanDraftItem[]>([]);
  readonly activeDraftId = signal<string | null>(null);
  /** KPIs changed on screen after sending, not sent again yet. */
  readonly dirty = signal<ReadonlySet<string>>(new Set());
  private stored: EmployeePlan | null = null;

  readonly year = computed(() => this.plan()?.year ?? 0);
  readonly prevYear = computed(() => this.year() - 1);
  readonly kpis = computed(() => this.plan()?.kpis ?? []);
  readonly employees = computed(() => this.plan()?.employees ?? []);
  readonly isSent = computed(() => this.plan()?.status === 'SENT');
  /** Numbers can be typed once the BM has published the department numbers. */
  readonly editable = computed(() => this.plan()?.departmentStatus === 'ACTIVE');

  // ---------------------------------------------------------------- reading helpers

  employeeName(id: string): string {
    return this.employees().find((e) => e.id === id)?.name ?? id;
  }

  cell(kpi: EmployeePlanKpi, employeeId: string): EmployeePlanCell | undefined {
    return kpi.employees.find((e) => e.employeeId === employeeId);
  }

  yearOf(kpi: EmployeePlanKpi, employeeId: string): number | null {
    return this.cell(kpi, employeeId)?.year.value ?? null;
  }

  historyOf(kpi: EmployeePlanKpi, employeeId: string | null): PlanHistory[] {
    return employeeId === null ? kpi.history : (this.cell(kpi, employeeId)?.history ?? []);
  }

  /** KPIs an employee carries (eligible for). */
  kpisOf(employeeId: string): EmployeePlanKpi[] {
    return this.kpis().filter((k) => k.employees.some((e) => e.employeeId === employeeId));
  }

  /** Preserves each (kpiId, employeeId) prior-year history so removing and re-adding a row keeps last year's figures. */
  private readonly historyCache = new Map<string, PlanHistory[]>();

  private historyKey(kpiId: string, employeeId: string): string {
    return `${kpiId}:${employeeId}`;
  }

  private cacheHistory(kpiId: string, employeeId: string, history: PlanHistory[]): void {
    if (history.length > 0) {
      this.historyCache.set(this.historyKey(kpiId, employeeId), history);
    }
  }

  /** Add an employee row to a KPI (or a KPI row to an employee) so DM can assign a target. */
  addEmployeeToKpi(kpiId: string, employeeId: string): void {
    const kpi = this.kpis().find((k) => k.kpiId === kpiId);
    if (!kpi || kpi.employees.some((e) => e.employeeId === employeeId)) {
      return;
    }
    kpi.employees.push({
      employeeId,
      year: { value: null, source: null },
      quarters: [
        { value: null, source: null },
        { value: null, source: null },
        { value: null, source: null },
        { value: null, source: null },
      ],
      history: this.historyCache.get(this.historyKey(kpiId, employeeId)) ?? [],
      responsible: true,
    });
    this.version.update((v) => v + 1);
  }

  /** Remove an employee row from a KPI (clears their target value if set, then removes the row). */
  removeEmployeeFromKpi(kpiId: string, employeeId: string): void {
    const kpi = this.kpis().find((k) => k.kpiId === kpiId);
    if (!kpi) {
      return;
    }
    const idx = kpi.employees.findIndex((e) => e.employeeId === employeeId);
    if (idx < 0) {
      return;
    }
    this.cacheHistory(kpiId, employeeId, kpi.employees[idx].history);
    const hadValue = kpi.employees[idx].year.value !== null;
    kpi.employees.splice(idx, 1);
    if (hadValue) {
      this.saveCells([{ kpiId, employeeId, value: null, source: null }]);
    } else {
      this.version.update((v) => v + 1);
    }
  }

  /** Remove all employee rows from a KPI (clears every assigned value on that KPI). */
  removeAllEmployeesFromKpi(kpiId: string): void {
    const kpi = this.kpis().find((k) => k.kpiId === kpiId);
    const removed = kpi?.employees.filter((e) => e.responsible) ?? [];
    if (!kpi || removed.length === 0) {
      return;
    }
    for (const e of removed) {
      this.cacheHistory(kpiId, e.employeeId, e.history);
    }
    const toClear = removed
      .filter((e) => e.year.value !== null)
      .map((e) => ({
        kpiId,
        employeeId: e.employeeId,
        value: null as number | null,
        source: null,
      }));
    kpi.employees.splice(0, kpi.employees.length, ...kpi.employees.filter((e) => !e.responsible));
    if (toClear.length) {
      this.saveCells(toClear);
    } else {
      this.version.update((v) => v + 1);
    }
  }

  /** Employees with no number: they are not assigned the KPI (not an error). */
  missing(kpi: EmployeePlanKpi): string[] {
    return kpi.employees.filter((e) => e.year.value === null).map((e) => e.employeeId);
  }

  /**
   * Employees assigned the KPI: a number, and not 0 on a split KPI where more is better. Empty or that 0 means
   * "not assigned"; nothing is published for them (the backend drops those rows). On a lower-is-better KPI (risk
   * events, complaints) 0 is a real target.
   */
  assigned(kpi: EmployeePlanKpi): EmployeePlanCell[] {
    return kpi.employees.filter(
      (e) => e.year.value !== null && (e.year.value !== 0 || !zeroIsNone(kpi)),
    );
  }

  total(kpi: EmployeePlanKpi): number | null {
    const set = kpi.employees.filter((e) => e.year.value !== null);
    return set.length ? sumOf(set.map((e) => e.year.value)) : null;
  }

  /** Employee total of a split KPI against the department number: below 0 short, above 0 over, null nothing typed. */
  gap(kpi: EmployeePlanKpi): number | null {
    const total = this.total(kpi);
    return !isSplit(kpi) || total === null ? null : total - kpi.department.year;
  }

  /** Employees asked for less than the department on an average or ratio: the branch manager approves that, once sent. */
  easier(kpi: EmployeePlanKpi): EmployeePlanCell[] {
    return isSplit(kpi)
      ? []
      : this.assigned(kpi).filter((e) =>
          isEasier(kpi.direction, e.year.value ?? 0, kpi.department.year),
        );
  }

  /** Year step done: someone is assigned and, for a split KPI, the assigned numbers add up to the department. */
  yearDone(kpi: EmployeePlanKpi): boolean {
    const n = this.assigned(kpi).length;
    if (!isSplit(kpi)) {
      return n > 0 && (this.isSent() || !this.easier(kpi).length);
    }
    return (this.gap(kpi) ?? -kpi.department.year) === 0 && (n > 0 || kpi.department.year === 0);
  }

  /**
   * An employee's 4 quarters match their year (SUM adds up, a balance ends on it, others equal it). Once sent, someone who received the KPI
   * during the year has no number for the quarters before.
   */
  quarterRowDone(kpi: EmployeePlanKpi, employeeId: string): boolean {
    const c = this.cell(kpi, employeeId);
    const year = c?.year.value ?? null;
    const q = c?.quarters.map((v) => v.value) ?? [];
    const empty = q.filter((v) => v === null).length;
    if (year === null || q.length !== 4 || empty === 4 || (empty > 0 && !this.isSent())) {
      return false;
    }
    // a level that was sent may differ by quarter: changed from a later one, or a balance on its way to the year end
    return isSplit(kpi) ? wholeOf(kpi, q) === year : this.isSent() || q.every((v) => v === year);
  }

  /** No KPI of the employee waits for a number in this step (a KPI given out in full waits for nobody). */
  employeeDone(employeeId: string, step: 'year' | 'quarter'): boolean {
    return this.kpisOf(employeeId).every((k) => {
      if (step === 'year') {
        return this.yearOf(k, employeeId) !== null || this.yearDone(k);
      }
      const given = this.assigned(k).some((e) => e.employeeId === employeeId);
      return !given || !isSplit(k) || this.quarterRowDone(k, employeeId);
    });
  }

  quarterDone(kpi: EmployeePlanKpi): boolean {
    return (
      this.yearDone(kpi) && this.assigned(kpi).every((e) => this.quarterRowDone(kpi, e.employeeId))
    );
  }

  /** Employees of a split KPI against each department quarter (warning only; publishing checks the rows). */
  quarterColumnGaps(kpi: EmployeePlanKpi): (number | null)[] {
    return [0, 1, 2, 3].map((i) => {
      const values = kpi.employees.map((e) => e.quarters[i]?.value ?? null);
      return !isSplit(kpi) || values.every((v) => v === null)
        ? null
        : sumOf(values) - (kpi.department.quarters[i] ?? 0);
    });
  }

  readonly counts = computed(() => {
    this.version();
    const kpis = this.kpis();
    return {
      kpis: kpis.length,
      yearDone: kpis.filter((k) => this.yearDone(k)).length,
      quarterDone: kpis.filter((k) => this.quarterDone(k)).length,
      suggestedYear: this.suggestedCount(false),
      suggestedQuarter: this.suggestedCount(true),
    };
  });

  /** KPIs whose department number was changed by the BM and no longer matches the employee total. */
  readonly changedKpis = computed(() =>
    this.kpis().filter(
      (k) => k.department.previousValue !== null && isSplit(k) && (this.gap(k) ?? 0) !== 0,
    ),
  );

  /** Suggested years, or suggested quarters of the KPIs that are split by quarter. */
  private suggestedCount(quarters: boolean): number {
    const kpis = this.kpis().filter((k) => !quarters || isSplit(k));
    return kpis.reduce(
      (n, k) =>
        n +
        k.employees.reduce(
          (m, e) =>
            m +
            (quarters
              ? e.quarters.filter((q) => q.source === 'SUGGESTED').length
              : e.year.source === 'SUGGESTED'
                ? 1
                : 0),
          0,
        ),
      0,
    );
  }

  // ---------------------------------------------------------------- numbers

  /** A number as the tables show it: rounded, without its unit. */
  format(value: number | null, unit: string): string {
    return toShown(value, unit, this.prefs().money);
  }

  /** The full number, as it is typed. */
  raw(value: number | null, unit: string): string {
    return toInput(value, unit, this.prefs().money);
  }

  unitLabel(unit: string): string {
    return unitName(unit, this.prefs().money, this.i18n.localization.targetPlan);
  }

  withUnit(value: number, unit: string): string {
    return `${this.format(value, unit)} ${this.unitLabel(unit)}`;
  }

  /** Typed text: a number in the chosen unit, or a formula over the employee's row (`=TT26*1,1`, `=PB*30%`, `+10%`). */
  read(
    text: string,
    kpi: EmployeePlanKpi,
    employeeId: string | null,
    extra: Record<string, number | null> = {},
  ): { value: number | null } | { error: string } {
    const t = this.i18n.localization.targetPlan.formula;
    if (isFormula(text)) {
      const history = this.historyOf(kpi, employeeId);
      const prev = history.find((h) => h.year === this.prevYear());
      const yy = `${this.prevYear() % 100}`;
      const vars: Record<string, number | null> = {
        TT26: prev?.actual ?? null,
        MT26: prev?.target ?? null,
        [`TT${yy}`]: prev?.actual ?? null,
        [`MT${yy}`]: prev?.target ?? null,
        PB: kpi.department.year,
        ...extra,
      };
      const result = evaluate(text, vars, scaleOf(kpi.unit, this.prefs().money));
      if ('error' in result) {
        return { error: t[result.error].replace('{name}', result.name ?? '') };
      }
      return this.withinMax(wholeNumber(result.value, kpi.unit), kpi.unit);
    }
    const value = fromInput(text, kpi.unit, this.prefs().money);
    if (value === undefined) {
      return { error: t.invalid };
    }
    return this.withinMax(value, kpi.unit);
  }

  private withinMax<T extends number | null>(
    value: T,
    unit: string,
  ): { value: T } | { error: string } {
    const max = maxExceeded(value, unit);
    const { overMax } = this.i18n.localization.targetPlan.formula;
    return max === null ? { value } : { error: overMax.replace('{max}', `${max}`) };
  }

  // ---------------------------------------------------------------- loading and writes

  load(departmentId: string, year: number): Observable<EmployeePlan> {
    this.departmentId.set(departmentId);
    return this.api.get(departmentId, year).pipe(tap((plan) => this.setPlan(plan)));
  }

  setPlan(plan: EmployeePlan): void {
    for (const kpi of plan.kpis) {
      for (const emp of kpi.employees) {
        this.cacheHistory(kpi.kpiId, emp.employeeId, emp.history);
      }
    }
    this.plan.set(plan);
    this.stored = plan;
    this.dirty.set(new Set());
    this.version.update((v) => v + 1);
  }

  /** The numbers of the employee differ from the ones the server has. */
  isChanged(kpi: EmployeePlanKpi, employeeId: string): boolean {
    const stored = this.stored?.kpis.find((k) => k.kpiId === kpi.kpiId);
    const numbers = (cell?: EmployeePlanCell) =>
      [cell?.year, ...(cell?.quarters ?? [])].map((v) => v?.value ?? null).join();
    return numbers(this.cell(kpi, employeeId)) !== numbers(stored && this.cell(stored, employeeId));
  }

  /** Saves year numbers; `label` makes a bulk write undoable from the toolbar. */
  saveCells(changes: EmployeePlanCellInput[], label?: string): void {
    const cells = this.changeable(changes);
    if (!cells.length) {
      return;
    }
    if (label) {
      this.remember(label, cells, []);
    }
    if (this.isSent()) {
      this.applyLocal(cells, []);
      return;
    }
    this.run(
      this.api.saveCells(this.departmentId()!, this.year(), cells),
      this.withTyped(cells, []),
    );
  }

  saveQuarters(changes: EmployeePlanQuarterInput[], label?: string): void {
    const rows = this.changeable(changes);
    if (!rows.length) {
      return;
    }
    if (label) {
      this.remember(label, [], rows);
    }
    if (this.isSent()) {
      this.applyLocal([], rows);
      return;
    }
    this.run(
      this.api.saveQuarters(this.departmentId()!, this.year(), rows),
      this.withTyped([], rows),
    );
  }

  /** Without the people who keep their numbers (they left or no longer work on the KPI). */
  private changeable<T extends { kpiId: string; employeeId: string }>(changes: T[]): T[] {
    const kpis = new Map(this.kpis().map((k) => [k.kpiId, k]));
    return changes.filter((c) => {
      const kpi = kpis.get(c.kpiId);
      return !kpi || this.cell(kpi, c.employeeId)?.responsible !== false;
    });
  }

  /** Secondary (stretch) targets on top of the primary split; editable until the year is sent. */
  saveSecondary(rows: EmployeePlanSecondaryInput[]): void {
    if (rows.length && !this.isSent()) {
      this.run(this.api.saveSecondary(this.departmentId()!, this.year(), rows));
    }
  }

  undo(): void {
    const entry = this.undoStack.pop();
    this.canUndo.set(this.undoStack.length > 0);
    if (!entry) {
      return;
    }
    if (this.isSent()) {
      this.applyLocal(entry.cells, entry.quarters);
    } else {
      const cells$ = entry.cells.length
        ? this.api.saveCells(this.departmentId()!, this.year(), entry.cells)
        : of(this.plan()!);
      this.run(
        cells$.pipe(
          switchMap((plan) =>
            entry.quarters.length
              ? this.api.saveQuarters(this.departmentId()!, this.year(), entry.quarters)
              : of(plan),
          ),
        ),
      );
    }
    this.notify('ok', this.i18n.localization.targetPlan.undone.replace('{label}', entry.label));
  }

  /** After sending: the change stays on screen and marks its KPI for "send again". */
  private applyLocal(cells: EmployeePlanCellInput[], rows: EmployeePlanQuarterInput[]): void {
    this.plan.set(this.withTyped(cells, rows));
    this.dirty.update((set) => new Set([...set, ...this.kpisIn(cells, rows)]));
    this.version.update((v) => v + 1);
  }

  private kpisIn(cells: EmployeePlanCellInput[], rows: EmployeePlanQuarterInput[]): Set<string> {
    return new Set([...cells.map((c) => c.kpiId), ...rows.map((r) => r.kpiId)]);
  }

  /** The plan with the typed numbers in it. */
  private withTyped(
    cells: EmployeePlanCellInput[],
    rows: EmployeePlanQuarterInput[],
  ): EmployeePlan {
    const plan = this.plan()!;
    const touched = this.kpisIn(cells, rows);
    const kpis = plan.kpis.map((k) => {
      if (!touched.has(k.kpiId)) {
        return k;
      }
      const employees = k.employees.map((e) => {
        let next = e;
        for (const c of cells.filter((x) => x.kpiId === k.kpiId && x.employeeId === e.employeeId)) {
          const year: PlanValue = {
            value: c.value,
            source: c.value === null ? null : (c.source ?? 'USER'),
          };
          // the last quarter of a balance follows its year; an average / ratio keeps the year value in every quarter
          const old = next.year.value;
          const follows = (q: PlanValue, i: number) =>
            isBalance(k) && i === 3 && (q.value === null || q.value === old);
          next = {
            ...next,
            year,
            quarters: isSplit(k)
              ? next.quarters.map((q, i) => (follows(q, i) ? year : q))
              : [0, 1, 2, 3].map(() => year),
          };
        }
        for (const r of rows.filter((x) => x.kpiId === k.kpiId && x.employeeId === e.employeeId)) {
          next = {
            ...next,
            quarters: r.quarters.map((v, i) => ({
              value: v,
              source: v === null ? null : (r.sources?.[i] ?? 'USER'),
            })),
          };
        }
        return next;
      });
      return { ...k, employees };
    });
    return { ...plan, kpis };
  }

  private remember(
    label: string,
    cells: EmployeePlanCellInput[],
    rows: EmployeePlanQuarterInput[],
  ): void {
    const kpi = (id: string) => this.kpis().find((k) => k.kpiId === id);
    this.undoStack.push({
      label,
      cells: cells.map((c) => {
        const old =
          kpi(c.kpiId)?.employees.find((e) => e.employeeId === c.employeeId)?.year ?? EMPTY;
        return { ...c, value: old.value, source: old.source as EmployeePlanSource | null };
      }),
      quarters: rows.map((r) => {
        const old =
          kpi(r.kpiId)?.employees.find((e) => e.employeeId === r.employeeId)?.quarters ?? [];
        return {
          ...r,
          quarters: [0, 1, 2, 3].map((i) => old[i]?.value ?? null),
          sources: [0, 1, 2, 3].map((i) => (old[i]?.source ?? null) as EmployeePlanSource | null),
        };
      }),
    });
    this.canUndo.set(true);
  }

  private run(request: Observable<EmployeePlan>, typed?: EmployeePlan): void {
    const before = this.plan()!;
    this.message.set(null);
    if (typed) {
      this.plan.set(typed);
      this.version.update((v) => v + 1);
    }
    this.queue.add(request.pipe(map((plan) => ({ show: () => this.setPlan(plan) }))), () =>
      this.setPlan(before),
    );
  }

  /** A success disappears by itself; an error stays until the next message, or `clear` with its text. */
  notify(kind: 'ok' | 'error' | 'clear', text: string): void {
    if (kind === 'clear') {
      if (this.message()?.text === text) {
        this.message.set(null);
      }
      return;
    }
    const message = { kind, text };
    this.message.set(message);
    clearTimeout(this.messageTimer);
    if (kind === 'ok') {
      this.messageTimer = setTimeout(() => this.message.set(null), 5000);
    }
  }

  notifyError(error: HttpErrorResponse): void {
    const body = error.error as ApiResponse<unknown> | undefined;
    const details = body?.errors?.length ? ` ${body.errors.join(' ')}` : '';
    this.notify('error', (body?.message ?? this.i18n.localization.targetPlan.saveFailed) + details);
  }

  // ---------------------------------------------------------------- suggestions

  /**
   * Suggestion for the year cells of a KPI. AVG / RATIO: each empty cell per employee. Split: the suggestion always lands
   * on the department number (the BM quota): numbers the DM typed stay, empty and suggested cells take what is left,
   * also when the KPI is already short or over.
   */
  splitChanges(kpi: EmployeePlanKpi): EmployeePlanCellInput[] {
    if (isSplit(kpi)) {
      const none = this.assigned(kpi).length === 0 && kpi.department.year !== 0;
      return none || this.gap(kpi) ? (this.balanceChanges(kpi, 'KEEP_OWN') ?? []) : [];
    }
    const empty = kpi.employees.filter((e) => e.year.value === null);
    if (!empty.length) {
      return [];
    }
    const prev = this.prevYear();
    const sug = (employeeId: string, value: number): EmployeePlanCellInput => ({
      kpiId: kpi.kpiId,
      employeeId,
      value,
      source: 'SUGGESTED',
    });
    // the department number, or the employee's own last-year actual when that is already better
    return empty.map((e) => {
      const actual = e.history.find((h) => h.year === prev)?.actual ?? null;
      const own =
        actual === null
          ? kpi.department.year
          : kpi.direction === 'LOWER_BETTER'
            ? Math.min(kpi.department.year, actual)
            : Math.max(kpi.department.year, actual);
      return sug(e.employeeId, own);
    });
  }

  /**
   * Cells that bring a split KPI to exactly the department number, largest remainder on the money / unit step.
   * KEEP_OWN keeps the numbers the DM typed and splits the rest; PROPORTIONAL scales everyone by their current number;
   * PREV_ACTUAL re-splits by last year's actual; EVEN gives everyone the same. Null when it cannot
   * (the kept numbers alone exceed the department).
   */
  balanceChanges(kpi: EmployeePlanKpi, method: BalanceMethod): EmployeePlanCellInput[] | null {
    if (!isSplit(kpi)) {
      return [];
    }
    const assigned = this.assigned(kpi);
    // the manager is on the list too, without a number this year or a result last year
    const hadResult = (e: EmployeePlanCell) =>
      e.history.some((h) => h.year === this.prevYear() && (h.actual ?? 0) > 0);
    const anyResult = kpi.employees.some(hadResult);
    const isEmpty = (e: EmployeePlanCell) => e.year.value === null && (!anyResult || hadResult(e));
    // the two methods that share out what is left also fill who has no number yet; with nobody assigned, all do
    const fills = method === 'KEEP_OWN' || method === 'EVEN';
    const pool = assigned.length
      ? kpi.employees.filter((e) => assigned.includes(e) || (fills && isEmpty(e)))
      : kpi.employees;
    const fixed = pool.filter(
      (e) =>
        !e.responsible ||
        (method === 'KEEP_OWN' && e.year.source !== 'SUGGESTED' && e.year.value !== null),
    );
    const free = pool.filter((e) => !fixed.includes(e));
    const left = kpi.department.year - fixed.reduce((s, e) => s + (e.year.value ?? 0), 0);
    if (left < 0 || (!free.length && left !== 0)) {
      return null;
    }
    const step = stepOf(kpi.unit, this.prefs().moneyStep);
    const current = free.map((e) => e.year.value ?? 0);
    const works = free.map((e, i) => (current[i] > 0 || hadResult(e) ? 1 : 0));
    const parts =
      method === 'EVEN'
        ? distribute(left, works.some((w) => w > 0) ? works : free.map(() => 1), step)
        : method !== 'PREV_ACTUAL' && current.length && current.every((v) => v > 0)
          ? distribute(left, current, step)
          : splitDepartments(
              left,
              free.map((e) => ({ departmentId: e.employeeId, headcount: 1, history: e.history })),
              method === 'PREV_ACTUAL' ? 'PREV_ACTUAL' : this.prefs().employeeMethod,
              this.prevYear(),
              step,
            );
    // a floor method can land above the quota (each floor rounded up); scale back so the total is exact
    const sum = parts.reduce((t, v) => t + v, 0);
    const exact =
      Math.abs(sum - left) < 1e-6
        ? parts
        : distribute(left, sum > 0 ? parts : free.map(() => 1), step);
    return free
      .map((e, i) => ({
        kpiId: kpi.kpiId,
        employeeId: e.employeeId,
        value: exact[i],
        source: 'SUGGESTED' as const,
      }))
      .filter((c, i) => c.value !== free[i].year.value);
  }

  /** Applies {@link balanceChanges}; the number of changed cells, or null when the KPI cannot be balanced that way. */
  balance(kpi: EmployeePlanKpi, method: BalanceMethod): number | null {
    const cells = this.balanceChanges(kpi, method);
    if (cells === null) {
      return null;
    }
    const label = this.i18n.localization.employeePlan.balance.applied;
    this.saveCells(cells, label);
    // the 4 quarters of each changed employee follow the new year number (same quarter method as "suggest")
    const p = this.prefs();
    const step = stepOf(kpi.unit, p.moneyStep);
    const quarters = cells.flatMap((c) => {
      const e = kpi.employees.find((x) => x.employeeId === c.employeeId);
      if (!e || c.value === null || e.quarters.every((q) => q.value === null)) {
        return [];
      }
      const shape = this.quarterShape(kpi, e, p.quarterMethod);
      return [
        {
          kpiId: kpi.kpiId,
          employeeId: c.employeeId,
          quarters: distribute(c.value, shape.some((w) => w > 0) ? shape : [1, 1, 1, 1], step),
          sources: ['SUGGESTED', 'SUGGESTED', 'SUGGESTED', 'SUGGESTED'] as EmployeePlanSource[],
        },
      ];
    });
    if (quarters.length) {
      this.saveQuarters(
        this.matchDepartment(
          kpi,
          quarters,
          quarters.map(() => [true, true, true, true]),
          step,
        ),
        label,
      );
    }
    return cells.length;
  }

  fillEmptyYear(only?: EmployeePlanKpi): number {
    const cells = (only ? [only] : this.kpis()).flatMap((k) => this.splitChanges(k));
    this.saveCells(cells, this.i18n.localization.targetPlan.fillEmpty);
    return cells.length;
  }

  /** Clears the suggested year numbers the match keeps (all by default). */
  clearSuggestedYear(match: CellMatch = () => true): number {
    const cells = this.kpis().flatMap((k) =>
      k.employees
        .filter((e) => e.year.source === 'SUGGESTED' && match(k, e.employeeId))
        .map((e) => ({ kpiId: k.kpiId, employeeId: e.employeeId, value: null, source: null })),
    );
    this.saveCells(cells, this.i18n.localization.targetPlan.clearSuggested);
    return cells.length;
  }

  /** The BM changed the department number: re-split it over the employees in their current proportions. */
  splitDifference(kpi: EmployeePlanKpi): number {
    const set = kpi.employees.filter((e) => e.year.value !== null && e.responsible);
    const kept = sumOf(kpi.employees.filter((e) => !e.responsible).map((e) => e.year.value));
    if (!set.length || kept > kpi.department.year) {
      return 0;
    }
    const parts = distribute(
      kpi.department.year - kept,
      set.map((e) => e.year.value ?? 0),
      stepOf(kpi.unit, this.prefs().moneyStep),
    );
    const cells = set.map((e, i) => ({
      kpiId: kpi.kpiId,
      employeeId: e.employeeId,
      value: parts[i],
      source: 'SUGGESTED' as const,
    }));
    this.saveCells(cells, this.i18n.localization.employeePlan.bmChange.split);
    return cells.length;
  }

  /** Empty quarters of split rows with a year: what the typed quarters leave, in the proportions of the method. */
  fillEmptyQuarters(match: CellMatch = () => true): number {
    let filled = 0;
    const rows: EmployeePlanQuarterInput[] = [];
    const p = this.prefs();
    for (const k of this.kpis().filter((x) => isSplit(x))) {
      const step = stepOf(k.unit, p.moneyStep);
      const added: EmployeePlanQuarterInput[] = [];
      const empty: boolean[][] = [];
      const balances = isBalance(k) ? this.filledBalances(k, step) : null;
      for (const e of k.employees.filter((x) => x.responsible && match(k, x.employeeId))) {
        const year = e.year.value;
        const open = e.quarters.map((q, i) => (q.value === null ? i : -1)).filter((i) => i >= 0);
        if (year === null || !open.length) {
          continue;
        }
        const values = balances?.get(e.employeeId) ?? this.filledQuarters(k, e, year, open, step);
        filled += open.length;
        empty.push(e.quarters.map((q) => q.value === null));
        added.push({
          kpiId: k.kpiId,
          employeeId: e.employeeId,
          quarters: values,
          sources: e.quarters.map((q) =>
            q.value === null ? 'SUGGESTED' : ((q.source ?? 'USER') as EmployeePlanSource),
          ),
        });
      }
      rows.push(...(balances ? added : this.matchDepartment(k, added, empty, step)));
    }
    this.saveQuarters(rows, this.i18n.localization.targetPlan.fillEmpty);
    return filled;
  }

  /** The quarters of an employee, the `open` ones filled with what the others leave of the year. */
  private filledQuarters(
    kpi: EmployeePlanKpi,
    cell: EmployeePlanCell,
    year: number,
    open: number[],
    step: number,
  ): (number | null)[] {
    const values = cell.quarters.map((q) => q.value);
    const shape = this.quarterShape(kpi, cell, this.prefs().quarterMethod);
    const weights = open.map((i) => shape[i]);
    const shares = distribute(
      Math.max(0, year - sumOf(values)),
      weights.some((w) => w > 0) ? weights : open.map(() => 1),
      step,
    );
    open.forEach((i, j) => (values[i] = shares[j]));
    return values;
  }

  /**
   * The quarters of a balance by employee: the empty ones share what the typed ones leave of the department's quarter,
   * by their years; the last quarter is the year.
   */
  private filledBalances(kpi: EmployeePlanKpi, step: number): Map<string, (number | null)[]> {
    const rows = this.assigned(kpi).map((e) => ({
      id: e.employeeId,
      year: e.year.value ?? 0,
      quarters: e.quarters.map((q) => q.value),
    }));
    for (const i of [0, 1, 2]) {
      const open = rows.filter((r) => r.quarters[i] === null);
      const left = (kpi.department.quarters[i] ?? 0) - sumOf(rows.map((r) => r.quarters[i]));
      const parts = distribute(
        Math.max(0, left),
        open.map((r) => r.year),
        step,
      );
      open.forEach((r, j) => (r.quarters[i] = parts[j]));
    }
    return new Map(rows.map((r) => [r.id, [...r.quarters.slice(0, 3), r.quarters[3] ?? r.year]]));
  }

  /** Rows by the department shape, their `open` quarters evened out so the employees add up to the department's. */
  private matchDepartment(
    kpi: EmployeePlanKpi,
    rows: EmployeePlanQuarterInput[],
    open: boolean[][],
    step: number,
  ): EmployeePlanQuarterInput[] {
    if (this.prefs().quarterMethod !== 'DEPT_SHAPE') {
      return rows;
    }
    const kept = kpi.employees.filter((e) => !rows.some((r) => r.employeeId === e.employeeId));
    const matched = matchQuarters(
      [
        ...rows.map((r) => r.quarters.map((v) => v ?? 0)),
        ...kept.map((e) => e.quarters.map((q) => q.value ?? 0)),
      ],
      [...open, ...kept.map((e) => e.quarters.map(() => false))],
      kpi.department.quarters.map((q) => q ?? 0),
      step,
    );
    return rows.map((r, i) => ({ ...r, quarters: matched[i] }));
  }

  private quarterShape(
    kpi: EmployeePlanKpi,
    cell: EmployeePlanCell,
    method: EmployeeQuarterMethod,
  ): number[] {
    const shape = kpi.department.quarters.map((q) => q ?? 0);
    if (method === 'DEPT_SHAPE' && sumOf(shape) > 0) {
      return shape;
    }
    const last = cell.history.find((h) => h.year === this.prevYear())?.actualQuarters ?? [];
    if (method === 'SEASON_PREV' && last.length === 4 && sumOf(last) > 0) {
      return last.map((v) => v ?? 0);
    }
    return [1, 1, 1, 1];
  }

  /** What clearing leaves in the quarters of a row (the last one of a balance goes back to the year); null for no change. */
  clearedQuarters(kpi: EmployeePlanKpi, cell: EmployeePlanCell, all: boolean): PlanValue[] | null {
    const next = cell.quarters.map((q, i) =>
      q.value === null || !(all || q.source === 'SUGGESTED')
        ? q
        : isBalance(kpi) && i === 3
          ? { value: cell.year.value, source: null }
          : EMPTY,
    );
    return next.some((q, i) => q.value !== cell.quarters[i].value) ? next : null;
  }

  /** Clears suggested quarters (`all = false`) or every quarter (`all = true`) of the split rows the match keeps. */
  clearQuarters(match: CellMatch, all: boolean, label: string): number {
    const rows: EmployeePlanQuarterInput[] = [];
    for (const k of this.kpis().filter((x) => isSplit(x))) {
      for (const e of k.employees.filter((x) => match(k, x.employeeId))) {
        const next = this.clearedQuarters(k, e, all);
        if (next) {
          rows.push({
            kpiId: k.kpiId,
            employeeId: e.employeeId,
            quarters: next.map((q) => q.value),
            sources: next.map((q) => q.source as EmployeePlanSource | null),
          });
        }
      }
    }
    this.saveQuarters(rows, label);
    return rows.length;
  }

  // ---------------------------------------------------------------- saved versions

  loadDrafts(): void {
    const departmentId = this.departmentId();
    if (!departmentId || !this.year()) {
      return;
    }
    this.api.listDrafts(departmentId, this.year()).subscribe({
      next: (drafts) => this.drafts.set(drafts),
      error: (error: HttpErrorResponse) => this.notifyError(error),
    });
  }

  snapshot(): EmployeePlanSnapshot {
    const cells: EmployeePlanCellInput[] = [];
    const quarters: EmployeePlanQuarterInput[] = [];
    for (const k of this.kpis()) {
      for (const e of k.employees) {
        cells.push({
          kpiId: k.kpiId,
          employeeId: e.employeeId,
          value: e.year.value,
          source: e.year.source as EmployeePlanSource | null,
        });
        if (isSplit(k)) {
          quarters.push({
            kpiId: k.kpiId,
            employeeId: e.employeeId,
            quarters: e.quarters.map((q) => q.value),
            sources: e.quarters.map((q) => q.source as EmployeePlanSource | null),
          });
        }
      }
    }
    return { version: 1, cells, quarters };
  }

  saveVersion(overwrite: boolean): void {
    const departmentId = this.departmentId();
    const openId = this.activeDraftId();
    if (!departmentId || !this.year()) {
      return;
    }
    const payload = JSON.stringify(this.snapshot());
    const request =
      overwrite && openId
        ? this.api.updateDraft(openId, { payload })
        : this.api.createDraft(departmentId, this.year(), null, payload);
    this.saving.set(true);
    request.subscribe({
      next: (draft) => {
        this.saving.set(false);
        this.activeDraftId.set(draft.id);
        this.loadDrafts();
        this.notify(
          'ok',
          this.i18n.localization.targetPlan.versions.saved.replace('{name}', draft.name),
        );
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.notifyError(error);
      },
    });
  }

  /** Puts a saved version on screen: the year numbers first, then the quarters that differ. */
  openVersion(draftId: string): void {
    this.saving.set(true);
    this.api
      .getDraft(draftId)
      .pipe(
        switchMap((draft) => {
          this.activeDraftId.set(draft.id);
          return this.restore(JSON.parse(draft.payload) as Partial<EmployeePlanSnapshot>);
        }),
      )
      .subscribe({
        next: (plan) => {
          this.saving.set(false);
          this.setPlan(plan);
          this.notify('ok', this.i18n.localization.targetPlan.versions.opened);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.notifyError(error);
        },
      });
  }

  private restore(snapshot: Partial<EmployeePlanSnapshot>): Observable<EmployeePlan> {
    const current = this.snapshot();
    const key = (k: string, e: string) => `${k}|${e}`;
    const before = new Map(current.cells.map((c) => [key(c.kpiId, c.employeeId), c]));
    const inPlan = new Set(before.keys());
    const cells = (snapshot.cells ?? []).filter((c) => {
      const old = before.get(key(c.kpiId, c.employeeId));
      return old && (old.value !== c.value || old.source !== c.source);
    });
    const quarterBefore = new Map(
      current.quarters.map((r) => [key(r.kpiId, r.employeeId), JSON.stringify(r.quarters)]),
    );
    const quarters = (snapshot.quarters ?? []).filter(
      (r) =>
        inPlan.has(key(r.kpiId, r.employeeId)) &&
        quarterBefore.get(key(r.kpiId, r.employeeId)) !== JSON.stringify(r.quarters),
    );
    const departmentId = this.departmentId()!;
    const year = this.year();
    const cells$ = cells.length ? this.api.saveCells(departmentId, year, cells) : of(this.plan()!);
    return cells$.pipe(
      switchMap((plan) =>
        quarters.length ? this.api.saveQuarters(departmentId, year, quarters) : of(plan),
      ),
    );
  }

  // ---------------------------------------------------------------- publish and send again

  publish(): Observable<EmployeePlan> {
    const anchor = this.plan()?.anchorDeptYearId;
    return this.api
      .publish(anchor!)
      .pipe(switchMap(() => this.load(this.departmentId()!, this.year())));
  }

  /** Sends the KPIs changed after publishing, one adjustment per KPI with the same reason, then reloads. */
  sendAgain(reason: string): Observable<EmployeePlan> {
    const changed = this.kpis().filter((k) => this.dirty().has(k.kpiId));
    const requests = changed.map((k) => this.api.adjust(k.deptYearId, this.adjustRows(k), reason));
    return concat(...requests, of(undefined)).pipe(
      last(),
      switchMap(() => this.load(this.departmentId()!, this.year())),
    );
  }

  private adjustRows(kpi: EmployeePlanKpi): EmployeeAdjustRow[] {
    return kpi.employees
      .filter((e) => e.year.value !== null)
      .map((e) => {
        const q = e.quarters.map((v) => v.value ?? 0);
        return {
          employeeId: e.employeeId,
          year: e.year.value!,
          q1: q[0],
          q2: q[1],
          q3: q[2],
          q4: q[3],
        };
      });
  }

  // ---------------------------------------------------------------- prefs

  setPrefs(patch: Partial<EmployeePlanPrefs>): void {
    this.prefs.update((p) => ({ ...p, ...patch }));
    this.version.update((v) => v + 1);
    try {
      localStorage.setItem(PREFS_KEY, JSON.stringify(this.prefs()));
    } catch {
      // private mode: keep the settings for this page only
    }
  }

  private readPrefs(): EmployeePlanPrefs {
    try {
      const raw = localStorage.getItem(PREFS_KEY);
      return raw
        ? { ...DEFAULT_PREFS, ...(JSON.parse(raw) as Partial<EmployeePlanPrefs>) }
        : DEFAULT_PREFS;
    } catch {
      return DEFAULT_PREFS;
    }
  }
}

/** 0 means "not assigned" only on a split KPI where more is better. */
export function zeroIsNone(kpi: Pick<EmployeePlanKpi, 'aggregationType' | 'direction'>): boolean {
  return isSplit(kpi) && kpi.direction === 'HIGHER_BETTER';
}
