import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { map, Observable, of, switchMap, tap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanCellInput,
  PlanDepartment,
  PlanDepartmentCell,
  PlanDepartmentKpi,
  PlanKpi,
  PlanMonthInput,
  PlanQuarterInput,
  PlanSnapshot,
  PlanValue,
  PlanValueSource,
  PlanVersionDetail,
  TargetPlanDraftItem,
  VersionCellInput,
  VersionKpiInput,
  VersionRow,
  VersionValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import {
  BranchMethod,
  DeptBasis,
  DeptMethod,
  distribute,
  isBalance,
  isSplit,
  MonthMethod,
  QuarterMethod,
  splitDepartments,
  splitMonths,
  splitQuarters,
  stepOf,
  straightLine,
  suggestBranch,
  wholeOf,
} from './plan-engine';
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
} from './plan-number';
import { GridCell } from './plan-grid.component';
import { SaveAnswer, SaveQueue } from './save-queue';

/** Settings the BM picks on the toolbar menus, remembered per browser (D5 / D6). */
export interface PlanPrefs {
  branchMethod: BranchMethod;
  pct: number;
  deptMethod: DeptMethod;
  quarterMethod: QuarterMethod;
  monthMethod: MonthMethod;
  money: MoneyUnit;
  moneyStep: number;
  compareTwoYears: boolean;
}

const PREFS_KEY = 'bpms_target_plan_prefs';
const DEFAULT_PREFS: PlanPrefs = {
  branchMethod: 'PCT_ACTUAL',
  pct: 10,
  deptMethod: 'MOMENTUM_FLOOR',
  quarterMethod: 'SEASON_PREV',
  monthMethod: 'MONTH_PREV',
  money: 'trieu',
  moneyStep: 1e7,
  compareTwoYears: false,
};

/** A plan scope: the branch (`null`) or a department. */
export type Scope = string | null;
/** Picks the quarter rows (KPI, department or branch) a bulk action applies to. */
export type QuarterMatch = (kpi: PlanKpi, scope: Scope) => boolean;

/** A version saved without a plan (an empty start) has no lists: they read as empty. */
function parseSnapshot(payload: string): PlanSnapshot {
  const parsed = JSON.parse(payload) as Partial<PlanSnapshot>;
  return {
    version: 1,
    kpiIds: parsed.kpiIds ?? [],
    cells: parsed.cells ?? [],
    quarters: parsed.quarters ?? [],
    // versions saved before departments were picked: the ones with a number had the KPI
    departments:
      parsed.departments ??
      (parsed.cells ?? []).flatMap((c) =>
        c.departmentId !== null && c.value !== null
          ? [{ kpiId: c.kpiId, departmentId: c.departmentId }]
          : [],
      ),
  };
}

export type VersionPeriod = VersionCellInput['periodType'];

const rowKey = (kpiId: string, scope: Scope) => `${kpiId}:${scope ?? ''}`;
const monthKey = (kpiId: string, scope: Scope, qIndex: number) =>
  `${rowKey(kpiId, scope)}:${qIndex}`;
const typedValue = (value: number | null, source?: PlanValueSource | null): PlanValue => ({
  value,
  source: value === null ? null : (source ?? 'USER'),
});
const asPlanValue = (v: VersionValue | undefined): PlanValue => ({
  value: v?.value ?? null,
  source: v?.value == null ? null : 'USER',
});

/** The row of a department that gets a KPI with the version. */
const ADDED_ROW = 'added';
const NO_VALUE: PlanValue = { value: null, source: null };
const noValues = (n: number): PlanValue[] => Array.from({ length: n }, () => NO_VALUE);

/**
 * The published plan with the numbers of a version on top: the same KPIs, with the departments the version has, so the
 * year, quarter and month steps read a version like a new year. A department that could still get the KPI stays empty.
 */
export function overlayVersion(plan: YearPlan, version: PlanVersionDetail): YearPlan {
  const byKpi = new Map(version.kpis.map((k) => [k.kpiId, k]));
  const fill = <T extends { year: PlanValue; quarters: PlanValue[]; months?: PlanValue[] }>(
    target: T,
    row: VersionRow,
  ): T => ({
    ...target,
    year: asPlanValue(row.year),
    quarters: [0, 1, 2, 3].map((i) => asPlanValue(row.quarters[i])),
    months: Array.from({ length: 12 }, (_, i) => asPlanValue(row.months[i])),
  });
  return {
    ...plan,
    periods: version.periods,
    kpis: plan.kpis
      .filter((k) => byKpi.has(k.kpiId))
      .map((k) => {
        const v = byKpi.get(k.kpiId)!;
        const rows = new Map(v.departments.map((r) => [r.departmentId, r]));
        return {
          ...fill(k, v.branch),
          departments: k.departments.flatMap((d): PlanDepartmentCell[] => {
            const row = rows.get(d.departmentId);
            return row
              ? [{ ...fill(d, row), eligible: true, deptYearId: d.deptYearId ?? ADDED_ROW }]
              : d.eligible && d.deptYearId === null
                ? [{ ...d, year: NO_VALUE, quarters: noValues(4), months: noValues(12) }]
                : [];
          }),
        };
      }),
  };
}

interface UndoEntry {
  label: string;
  cells: PlanCellInput[];
  quarters: PlanQuarterInput[];
}

/**
 * State of the year-plan screen: the plan from the API, the toolbar settings, completion counts for the red dots,
 * and every write (cells, quarters, suggestions, clearing, undo). Each write sends one request and replaces the plan
 * with the server's answer.
 */
@Injectable()
export class TargetPlanStore {
  private readonly api = inject(TargetPlanService);
  private readonly i18n = inject(I18nService);

  readonly branchId = signal<string | null>(null);
  readonly plan = signal<YearPlan | null>(null);
  readonly saving = signal(false);
  private readonly queue = new SaveQueue(this.saving, (error) => this.notifyError(error));
  readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  private messageTimer?: ReturnType<typeof setTimeout>;
  readonly prefs = signal<PlanPrefs>(this.readPrefs());
  /** Bumped after every write so the grids re-read their cells. */
  readonly version = signal(0);
  private readonly undoStack: UndoEntry[] = [];
  readonly canUndo = signal(false);

  /** Saved versions of this year, newest first, and the one on screen (null: unsaved work). */
  readonly drafts = signal<TargetPlanDraftItem[]>([]);
  readonly activeDraftId = signal<string | null>(null);

  readonly year = computed(() => this.plan()?.year ?? 0);
  readonly prevYear = computed(() => this.year() - 1);
  readonly kpis = computed(() => this.plan()?.kpis ?? []);
  readonly departments = computed(() => this.plan()?.departments ?? []);
  /** A version of the published plan being edited in the year / quarter / month steps (null: the plan itself). */
  readonly versionDetail = signal<PlanVersionDetail | null>(null);
  /** The published plan the version is laid over. */
  private basePlan: YearPlan | null = null;
  /** KPIs a version adds, by id, as the plan reads them once it has them. */
  private readonly added = signal<ReadonlyMap<string, PlanKpi>>(new Map());
  readonly isPublished = computed(() => this.plan()?.status === 'ACTIVE');
  readonly isVersion = computed(() => this.versionDetail() !== null);
  /** Numbers can be typed: a year being set up, or a version still in draft. */
  readonly isDraft = computed(() => {
    const version = this.versionDetail();
    return version ? version.status === 'DRAFT' : this.plan()?.status === 'DRAFT';
  });
  /** KPIs and departments can be added or removed: only while setting up a new year. */
  readonly canShape = computed(() => this.isDraft() && !this.isVersion());
  private readonly versionRows = computed(
    () =>
      new Map(
        (this.versionDetail()?.kpis ?? []).flatMap((k) =>
          [k.branch, ...k.departments].map((r) => [rowKey(k.kpiId, r.departmentId), r] as const),
        ),
      ),
  );

  // ---------------------------------------------------------------- reading helpers

  departmentName(id: string): string {
    return this.departments().find((d) => d.id === id)?.name ?? id;
  }

  /** Departments that have the KPI, with or without a number yet. */
  deptCells(kpi: PlanKpi) {
    return kpi.departments.filter((d) => d.deptYearId !== null);
  }

  /** The version on screen gives the KPI, or gives it to the department: nothing of it is in effect. */
  isAdded(kpi: PlanKpi, scope: Scope): boolean {
    const row = this.isVersion() ? this.versionRows().get(rowKey(kpi.kpiId, scope)) : undefined;
    return !!row && row.year.applied === null;
  }

  /** The branch number is the sum of the departments: typed only while a year is set up. */
  private follows(kpi: PlanKpi, scope: Scope): boolean {
    return scope === null && isSplit(kpi) && this.deptCells(kpi).length > 0;
  }

  /** The KPI is in the plan, and the department (when given) has it. */
  inPlan(kpiId: string, department: Scope): boolean {
    const kpi = this.kpis().find((k) => k.kpiId === kpiId);
    return (
      !!kpi &&
      (department === null || this.deptCells(kpi).some((d) => d.departmentId === department))
    );
  }

  /** Gives KPIs of a new year to departments, or takes them back with their numbers. */
  setDepartments(add: PlanDepartmentKpi[], remove: PlanDepartmentKpi[] = []): void {
    if (this.isVersion()) {
      this.shapeVersion(add, remove);
    } else if (add.length || remove.length) {
      this.run(this.api.updateDepartments(this.branchId()!, this.year(), add, remove));
    }
  }

  removeDepartmentFromKpi(kpiId: string, departmentId: string): void {
    this.setDepartments([], [{ kpiId, departmentId }]);
  }

  /** KPIs of the plan a department does not have yet but can work on. */
  givable(departmentId: string): PlanKpi[] {
    return this.kpis().filter((k) =>
      k.departments.some(
        (d) => d.departmentId === departmentId && d.eligible && d.deptYearId === null,
      ),
    );
  }

  /** Of those, the KPIs the department had last year. */
  lastYearKpis(departmentId: string): PlanKpi[] {
    return this.givable(departmentId).filter(
      (k) =>
        this.historyOf(k, departmentId).find((h) => h.year === this.prevYear())?.target != null,
    );
  }

  /** KPIs of the branch that some department can work on but none has. */
  readonly unassignedKpis = computed(() =>
    this.kpis().filter((k) => this.isShared(k) && !this.deptCells(k).length),
  );

  /** The KPI is worked on by departments: it must be given to one of them. What is in effect may stay with the branch. */
  isShared(kpi: PlanKpi): boolean {
    return (
      this.deptCells(kpi).length > 0 ||
      (kpi.departments.some((d) => d.eligible) && (!this.isVersion() || this.isAdded(kpi, null)))
    );
  }

  /** The plan has numbers given with a file: the branch numbers are not suggested any more. */
  readonly hasAssigned = computed(() => this.kpis().some((k) => k.year.source === 'IMPORTED'));

  /** Departments with a real target for the KPI: a number, and for a split KPI not 0. */
  assignedDepts(kpi: PlanKpi) {
    // 0 is a real target on a lower-is-better KPI (risk events, complaints)
    return this.deptCells(kpi).filter(
      (d) =>
        d.year.value !== null &&
        (d.year.value !== 0 || !isSplit(kpi) || kpi.direction !== 'HIGHER_BETTER'),
    );
  }

  /** Departments that have the KPI but no number yet. */
  missingDepts(kpi: PlanKpi): string[] {
    return this.deptCells(kpi)
      .filter((d) => d.year.value === null)
      .map((d) => d.departmentId);
  }

  /** Department total of a split KPI against the branch number (null when nothing to compare). */
  deptGap(kpi: PlanKpi): number | null {
    const cells = this.deptCells(kpi);
    if (!isSplit(kpi) || kpi.year.value === null || !cells.some((d) => d.year.value !== null)) {
      return null;
    }
    return cells.reduce((s, d) => s + (d.year.value ?? 0), 0) - kpi.year.value;
  }

  /**
   * Year step done: branch number set, given to a department (when one works on it), every department filled and the
   * totals of a split KPI equal (D2).
   */
  yearDone(kpi: PlanKpi): boolean {
    const cells = this.deptCells(kpi);
    return (
      kpi.year.value !== null &&
      cells.every((d) => d.year.value !== null) &&
      (cells.length > 0 || !this.isShared(kpi)) &&
      (!cells.length || this.assignedDepts(kpi).length > 0 || kpi.year.value === 0) &&
      (this.deptGap(kpi) ?? (cells.length && isSplit(kpi) ? -kpi.year.value : 0)) === 0
    );
  }

  /** Quarter rows of a KPI: its departments (the branch when no department can have it). A level KPI has none. */
  quarterScopes(kpi: PlanKpi): Scope[] {
    if (!isSplit(kpi)) {
      return [];
    }
    if (!this.isShared(kpi)) {
      return [null];
    }
    const assigned = new Set(this.assignedDepts(kpi).map((d) => d.departmentId));
    return this.deptCells(kpi)
      .map((d) => d.departmentId)
      .filter((id) => assigned.has(id) || this.isAdded(kpi, id));
  }

  yearOf(kpi: PlanKpi, scope: Scope): number | null {
    return scope === null
      ? kpi.year.value
      : (kpi.departments.find((d) => d.departmentId === scope)?.year.value ?? null);
  }

  quartersOf(kpi: PlanKpi, scope: Scope) {
    return scope === null
      ? kpi.quarters
      : (kpi.departments.find((d) => d.departmentId === scope)?.quarters ?? []);
  }

  monthsOf(kpi: PlanKpi, scope: Scope) {
    return scope === null
      ? (kpi.months ?? [])
      : (kpi.departments.find((d) => d.departmentId === scope)?.months ?? []);
  }

  /** Months typed in a quarter that does not add up yet (`kpi:scope:quarter`): not saved until they do. */
  private readonly monthDrafts = signal<Record<string, (number | null)[]>>({});
  readonly hasMonthDrafts = computed(() => Object.keys(this.monthDrafts()).length > 0);

  monthDraft(kpi: PlanKpi, scope: Scope, qIndex: number): (number | null)[] | undefined {
    return this.monthDrafts()[monthKey(kpi.kpiId, scope, qIndex)];
  }

  /** Keeps the typed months of a quarter on screen until they are saved. */
  setMonthDraft(kpi: PlanKpi, scope: Scope, qIndex: number, months: (number | null)[]): void {
    this.monthDrafts.update((d) => ({ ...d, [monthKey(kpi.kpiId, scope, qIndex)]: months }));
    this.version.update((v) => v + 1);
  }

  /** Forgets, once a write has succeeded, the typed months it replaced; those typed since stay. */
  private forgetsMonths(keys: string[]): () => void {
    const sent = this.monthDrafts();
    return () =>
      this.monthDrafts.update((drafts) =>
        Object.fromEntries(
          Object.entries(drafts).filter(([key, v]) => !keys.includes(key) || v !== sent[key]),
        ),
      );
  }

  isQuarterLocked(quarterNumber: number): boolean {
    const period = (this.plan()?.periods ?? []).find(
      (p) => p.type === 'QUARTER' && p.index === quarterNumber,
    );
    if (!period) {
      return false;
    }
    return (
      period.locked ||
      period.state === 'ENDED' ||
      period.status === 'LOCKED' ||
      period.status === 'CLOSED' ||
      (!this.isVersion() && period.status !== 'OPEN')
    );
  }

  isMonthLocked(monthNumber: number): boolean {
    const quarterNumber = Math.ceil(monthNumber / 3);
    if (this.isQuarterLocked(quarterNumber)) {
      return true;
    }
    const period = (this.plan()?.periods ?? []).find(
      (p) => p.type === 'MONTH' && p.index === monthNumber,
    );
    if (!period) {
      return false;
    }
    return (
      period.locked ||
      period.state === 'ENDED' ||
      period.status === 'LOCKED' ||
      period.status === 'CLOSED' ||
      (!this.isVersion() && period.status !== 'OPEN')
    );
  }

  /** True when the 3 months of quarter `qIndex` (0..3) are explicitly filled and add up to the quarter target. */
  monthQuarterEntered(kpi: PlanKpi, scope: Scope, qIndex: number): boolean {
    if (this.monthDraft(kpi, scope, qIndex)) {
      return false;
    }
    const qVal = this.quartersOf(kpi, scope)[qIndex]?.value ?? null;
    if (qVal === null && this.isAdded(kpi, scope)) {
      return qIndex < this.firstQuarter(kpi, scope);
    }
    // a version of a plan published without months has nothing to split by month
    if (
      this.isVersion() &&
      [1, 2, 3].every(
        (m) => this.versionValue(kpi.kpiId, scope, 'MONTH', qIndex * 3 + m)?.value == null,
      )
    ) {
      return true;
    }
    if (qVal === null) {
      return qIndex < this.firstQuarter(kpi, scope);
    }
    const ms = this.monthsOf(kpi, scope)
      .slice(qIndex * 3, qIndex * 3 + 3)
      .map((v) => v.value);
    if (ms.length === 3 && ms.every((v) => v !== null)) {
      return Math.abs(wholeOf(kpi, ms)! - qVal) <= 1e-6;
    }
    return false;
  }

  monthRowEntered(kpi: PlanKpi, scope: Scope): boolean {
    return [0, 1, 2, 3].every((q) => this.monthQuarterEntered(kpi, scope, q));
  }

  unenteredMonthScopes(kpi: PlanKpi): Scope[] {
    return this.quarterScopes(kpi).filter((s) => !this.monthRowEntered(kpi, s));
  }

  historyOf(kpi: PlanKpi, scope: Scope) {
    return scope === null
      ? kpi.history
      : (kpi.departments.find((d) => d.departmentId === scope)?.history ?? []);
  }

  /** Current plan year's actuals achieved so far (quarters & months), for the branch or a department. */
  progressOf(kpi: PlanKpi, scope: Scope) {
    return scope === null
      ? (kpi.progress ?? null)
      : (kpi.departments.find((d) => d.departmentId === scope)?.progress ?? null);
  }

  /** The first quarter (0-3) a row has a target in: a KPI given during a published year may start later than the year. */
  firstQuarter(kpi: PlanKpi, scope: Scope): number {
    return this.plan()?.status === 'ACTIVE'
      ? Math.max(
          this.quartersOf(kpi, scope).findIndex((v) => v.value !== null),
          0,
        )
      : 0;
  }

  /** A quarter row is done when its quarters, from its first one on, make its year. */
  quarterDone(kpi: PlanKpi, scope: Scope): boolean {
    const year = this.yearOf(kpi, scope);
    const q = this.quartersOf(kpi, scope).map((v) => v.value);
    return (
      year !== null &&
      q.length === 4 &&
      q.slice(this.firstQuarter(kpi, scope)).every((v) => v !== null) &&
      wholeOf(kpi, q) === year
    );
  }

  openQuarterScopes(kpi: PlanKpi): Scope[] {
    return this.quarterScopes(kpi).filter((s) => !this.quarterDone(kpi, s));
  }

  readonly counts = computed(() => {
    const kpis = this.kpis();
    const sums = kpis.filter((k) => isSplit(k) && this.quarterScopes(k).length);
    const deptSums = kpis.filter((k) => isSplit(k) && this.deptCells(k).length);
    return {
      kpis: kpis.length,
      branchSet: kpis.filter((k) => k.year.value !== null).length,
      yearDone: kpis.filter((k) => this.yearDone(k)).length,
      missingCells: kpis.reduce((n, k) => n + this.missingDepts(k).length, 0),
      suggested: this.suggestedCells().length,
      quarterRows: deptSums.reduce((n, k) => n + this.quarterScopes(k).length, 0),
      quarterOpen: deptSums.reduce((n, k) => n + this.openQuarterScopes(k).length, 0),
      monthRows: sums.reduce((n, k) => n + this.quarterScopes(k).length, 0),
      monthEntered: sums.reduce(
        (n, k) => n + this.quarterScopes(k).filter((s) => this.monthRowEntered(k, s)).length,
        0,
      ),
    };
  });

  /** Year cells still holding an engine suggestion. */
  suggestedCells(): PlanCellInput[] {
    const cells: PlanCellInput[] = [];
    for (const k of this.kpis()) {
      if (k.year.source === 'SUGGESTED') {
        cells.push({ kpiId: k.kpiId, departmentId: null, value: null, source: null });
      }
      for (const d of k.departments) {
        if (d.year.source === 'SUGGESTED') {
          cells.push({ kpiId: k.kpiId, departmentId: d.departmentId, value: null, source: null });
        }
      }
    }
    return cells;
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

  /** Text typed in a year / quarter cell: a number in the chosen unit or a formula over the row's values. */
  read(
    text: string,
    kpi: PlanKpi,
    scope: Scope,
    extra: Record<string, number | null> = {},
  ): { value: number | null } | { error: string } {
    const t = this.i18n.localization.targetPlan.formula;
    if (isFormula(text)) {
      const prev = this.historyOf(kpi, scope).find((h) => h.year === this.prevYear());
      const prev2 = this.historyOf(kpi, scope).find((h) => h.year === this.prevYear() - 1);
      const yy = `${this.prevYear() % 100}`;
      const yy2 = `${(this.prevYear() - 1) % 100}`;
      const vars: Record<string, number | null> = {
        TT26: prev?.actual ?? null,
        MT26: prev?.target ?? null,
        TT25: prev2?.actual ?? null,
        MT25: prev2?.target ?? null,
        [`TT${yy}`]: prev?.actual ?? null,
        [`MT${yy}`]: prev?.target ?? null,
        [`TT${yy2}`]: prev2?.actual ?? null,
        [`MT${yy2}`]: prev2?.target ?? null,
        CN: kpi.year.value,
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

  load(branchId: string, year: number): Observable<YearPlan> {
    this.branchId.set(branchId);
    this.forgetUndo();
    return this.api.get(branchId, year);
  }

  setPlan(plan: YearPlan): void {
    this.plan.set(plan);
    // a KPI or a department taken out of the plan takes its typed months along
    const keys = new Set(
      this.kpis().flatMap((k) =>
        this.quarterScopes(k).flatMap((s) => [0, 1, 2, 3].map((q) => monthKey(k.kpiId, s, q))),
      ),
    );
    this.monthDrafts.update((drafts) =>
      Object.fromEntries(Object.entries(drafts).filter(([key]) => keys.has(key))),
    );
    this.version.update((v) => v + 1);
  }

  // ---------------------------------------------------------------- version mode

  /** Opens a version in the steps, over the published plan on screen. */
  openPlanVersion(version: PlanVersionDetail): void {
    this.basePlan ??= this.plan();
    this.forgetUndo();
    this.showVersion(version);
    const unknown = version.kpis.map((k) => k.kpiId).filter((id) => !this.knows(id));
    if (unknown.length) {
      this.learn(unknown).subscribe({
        next: () => this.basePlan && this.showVersion(this.versionDetail() ?? version),
        error: (error: HttpErrorResponse) => this.notifyError(error),
      });
    }
  }

  /** The KPIs of the plan in effect and those a version adds, under the version on screen. */
  inEffect(): readonly PlanKpi[] {
    const kpis = (this.basePlan ?? this.plan())?.kpis ?? [];
    const own = new Set(kpis.map((k) => k.kpiId));
    const order = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);
    const added = this.added();
    return added.size
      ? [...kpis, ...[...added.values()].filter((k) => !own.has(k.kpiId))].sort(
          (a, b) => order(a.groupCode, b.groupCode) || order(a.code, b.code),
        )
      : kpis;
  }

  private knows(kpiId: string): boolean {
    return this.inEffect().some((k) => k.kpiId === kpiId);
  }

  /** Reads KPIs the plan does not have: their unit, history and the departments that can work on them. */
  private learn(kpiIds: string[]): Observable<YearPlan> {
    return this.api.get(this.branchId()!, this.year(), kpiIds).pipe(
      tap((plan) => {
        const read = plan.kpis.filter((k) => kpiIds.includes(k.kpiId));
        this.added.update((all) => new Map([...all, ...read.map((k) => [k.kpiId, k] as const)]));
      }),
    );
  }

  /** Changes who has which KPI in the draft on screen; a KPI added to the branch goes to every department that can take it. */
  private shapeVersion(add: VersionKpiInput[], remove: VersionKpiInput[]): void {
    const version = this.versionDetail();
    if (!version || !(add.length || remove.length)) {
      return;
    }
    const unknown = add.map((a) => a.kpiId).filter((id) => !this.knows(id));
    const everyone = (input: VersionKpiInput): VersionKpiInput[] => {
      const able = this.inEffect()
        .find((k) => k.kpiId === input.kpiId)!
        .departments.filter((d) => d.eligible);
      return input.departmentId !== null || !able.length
        ? [input]
        : able.map((d) => ({ kpiId: input.kpiId, departmentId: d.departmentId }));
    };
    const ready: Observable<unknown> = unknown.length ? this.learn(unknown) : of(null);
    this.enqueue(
      ready.pipe(
        switchMap(() => this.api.saveVersionKpis(version.id, add.flatMap(everyone), remove)),
        map((detail) => ({ show: () => this.showVersion(detail) })),
      ),
    );
  }

  /** Back to the published plan. */
  closePlanVersion(): void {
    if (this.basePlan) {
      this.versionDetail.set(null);
      this.setPlan(this.basePlan);
      this.basePlan = null;
      this.added.set(new Map());
      this.forgetUndo();
    }
  }

  /** The numbers were replaced from outside (a file, a version): older steps cannot be undone over them. */
  forgetUndo(): void {
    this.monthDrafts.set({});
    this.undoStack.length = 0;
    this.canUndo.set(false);
  }

  private showVersion(version: PlanVersionDetail): void {
    this.versionDetail.set(version);
    const taken = new Set(version.kpis.map((k) => k.kpiId));
    this.setPlan(
      overlayVersion(
        {
          ...this.basePlan!,
          kpis: [...this.inEffect()],
          catalog: this.basePlan!.catalog.filter((k) => !taken.has(k.kpiId)),
        },
        version,
      ),
    );
  }

  private versionValue(kpiId: string, scope: Scope, type: VersionPeriod, index: number) {
    const row = this.versionRows().get(rowKey(kpiId, scope));
    return type === 'YEAR'
      ? row?.year
      : type === 'QUARTER'
        ? row?.quarters[index - 1]
        : row?.months[index - 1];
  }

  /**
   * A cell of the steps in version mode: closed periods and the branch total of a KPI split by department are read
   * only (🔒 for a closed period); a number that differs from the one in effect is highlighted, its old value in the
   * tooltip. Outside version mode the cell is returned as it is.
   */
  versionCell(
    cell: GridCell,
    kpi: PlanKpi,
    scope: Scope,
    type: VersionPeriod,
    index: number,
  ): GridCell {
    if (!this.isVersion()) {
      return cell;
    }
    const value = this.versionValue(kpi.kpiId, scope, type, index);
    if (!value || value.value === null) {
      const locked =
        (type === 'MONTH' && this.isMonthLocked(index)) ||
        (type === 'QUARTER' && this.isQuarterLocked(index));
      if (value?.editable && !locked && type !== 'MONTH' && !this.follows(kpi, scope)) {
        // a quarter the KPI does not start in yet, or a year nobody has typed
        return { ...cell, edit: this.isDraft(), tone: this.isDraft() ? 'empty' : 'ro' };
      }
      return {
        ...cell,
        edit: false,
        tone: 'ro',
        locked: locked || cell.locked,
        title: locked ? this.i18n.localization.targetPlan.progress.locked : cell.title,
      };
    }
    const edit = !!cell.edit && value.editable && !this.follows(kpi, scope);
    const changed = value.value !== value.applied && value.applied !== null;
    const t = this.i18n.localization.targetPlan.version;
    return {
      ...cell,
      edit,
      tone: changed ? 'changed' : edit ? 'user' : 'ro',
      locked: !value.editable,
      title: changed
        ? t.was.replace('{value}', this.format(value.applied, kpi.unit))
        : value.editable
          ? undefined
          : this.i18n.localization.targetPlan.progress.locked,
    };
  }

  /** The branch number of a KPI can be typed on its card (a version: not when it is the sum of its departments). */
  branchEditable(kpi: PlanKpi): boolean {
    if (!this.isVersion()) {
      return kpi.status === 'DRAFT';
    }
    return (
      this.isDraft() &&
      !this.follows(kpi, null) &&
      !!this.versionValue(kpi.kpiId, null, 'YEAR', 1)?.editable
    );
  }

  /** The number in effect that a version changes; null when it does not. */
  replaced(kpi: PlanKpi, scope: Scope, type: VersionPeriod, index: number): number | null {
    const value = this.isVersion() ? this.versionValue(kpi.kpiId, scope, type, index) : undefined;
    return value && value.value !== value.applied ? value.applied : null;
  }

  /** The rows of a balance a version changes. */
  replacedScopes(kpi: PlanKpi, match: (scope: Scope) => boolean): Scope[] {
    const changed = (scope: Scope, type: VersionPeriod, count: number) =>
      Array.from({ length: count }, (_, i) => i + 1).some(
        (i) => this.replaced(kpi, scope, type, i) !== null,
      );
    return this.quarterScopes(kpi).filter(
      (s) => match(s) && (changed(s, 'QUARTER', 4) || changed(s, 'MONTH', 12)),
    );
  }

  /** Puts the numbers in effect back into a version: a quarter moves its months, so these come after it. */
  restoreInEffect(kpi: PlanKpi, scopes: Scope[]): void {
    const cells = (type: VersionPeriod, count: number) =>
      scopes.flatMap((scope) =>
        Array.from({ length: count }, (_, i) => i + 1).flatMap((index) => {
          const value = this.versionValue(kpi.kpiId, scope, type, index);
          return value?.applied != null && value.editable
            ? [
                {
                  kpiId: kpi.kpiId,
                  departmentId: scope,
                  periodType: type,
                  index,
                  value: value.applied,
                },
              ]
            : [];
        }),
      );
    this.runVersion([...cells('QUARTER', 4), ...cells('MONTH', 12)], () => undefined);
  }

  /** Changed numbers of a version as cells of its API, keeping only open periods that really change. */
  private versionInputs(
    rows: {
      kpiId: string;
      departmentId: Scope;
      type: VersionPeriod;
      index: number;
      value: number | null;
    }[],
  ): VersionCellInput[] {
    return rows
      .filter((r) => {
        const kpi = this.kpis().find((k) => k.kpiId === r.kpiId);
        const current = this.versionValue(r.kpiId, r.departmentId, r.type, r.index);
        const empties = r.value === null && r.type !== 'MONTH' && current?.applied === null;
        return (
          (r.value !== null || empties) &&
          !(kpi && this.follows(kpi, r.departmentId)) &&
          !!current?.editable &&
          current.value !== r.value
        );
      })
      .map((r) => ({
        kpiId: r.kpiId,
        departmentId: r.departmentId,
        periodType: r.type,
        index: r.index,
        value: r.value,
      }));
  }

  private runVersion(cells: VersionCellInput[], saved: () => void): void {
    const version = this.versionDetail();
    if (!version || !cells.length) {
      saved();
      this.version.update((v) => v + 1);
      return;
    }
    this.enqueue(
      this.api
        .saveVersionCells(version.id, cells)
        .pipe(map((detail) => ({ saved, show: () => this.showVersion(detail) }))),
    );
  }

  private enqueue(save: Observable<SaveAnswer>, typed?: YearPlan): void {
    const before = this.plan()!;
    this.message.set(null);
    if (typed) {
      this.plan.set(typed);
      this.version.update((v) => v + 1);
    }
    this.queue.add(save, () => this.setPlan(before));
  }

  /** The plan with the typed numbers in it. */
  private withTyped(cells: PlanCellInput[], rows: PlanQuarterInput[]): YearPlan {
    const years = new Map(cells.map((c) => [rowKey(c.kpiId, c.departmentId), c]));
    const quarters = new Map(rows.map((r) => [rowKey(r.kpiId, r.departmentId), r]));
    const patch = <T extends { year: PlanValue; quarters: PlanValue[] }>(
      numbers: T,
      key: string,
    ): T => {
      const cell = years.get(key);
      const row = quarters.get(key);
      return {
        ...numbers,
        year: cell ? typedValue(cell.value, cell.source) : numbers.year,
        quarters: row?.quarters.map((v, i) => typedValue(v, row.sources?.[i])) ?? numbers.quarters,
      };
    };
    const plan = this.plan()!;
    return {
      ...plan,
      kpis: plan.kpis.map((k) => ({
        ...patch(k, rowKey(k.kpiId, null)),
        departments: k.departments.map((d) => patch(d, rowKey(k.kpiId, d.departmentId))),
      })),
    };
  }

  private writeCells(cells: PlanCellInput[]): void {
    const saved = this.forgetsMonths(
      cells.flatMap((c) => [0, 1, 2, 3].map((q) => monthKey(c.kpiId, c.departmentId, q))),
    );
    if (this.isVersion()) {
      this.runVersion(
        this.versionInputs(cells.map((c) => ({ ...c, type: 'YEAR' as const, index: 1 }))),
        saved,
      );
    } else {
      this.run(
        this.api.saveCells(this.branchId()!, this.year(), cells),
        saved,
        this.withTyped(cells, []),
      );
    }
  }

  private writeQuarters(rows: PlanQuarterInput[]): void {
    // a quarter that keeps its number keeps its months
    const saved = this.forgetsMonths(
      rows.flatMap((r) => {
        const kpi = this.kpis().find((k) => k.kpiId === r.kpiId);
        const old = kpi ? this.quartersOf(kpi, r.departmentId) : [];
        return [0, 1, 2, 3]
          .filter((q) => (old[q]?.value ?? null) !== r.quarters[q])
          .map((q) => monthKey(r.kpiId, r.departmentId, q));
      }),
    );
    if (this.isVersion()) {
      this.runVersion(
        this.versionInputs(
          rows.flatMap((r) =>
            r.quarters.map((value, i) => ({
              kpiId: r.kpiId,
              departmentId: r.departmentId,
              type: 'QUARTER' as const,
              index: i + 1,
              value,
            })),
          ),
        ),
        saved,
      );
    } else {
      this.run(
        this.api.saveQuarters(this.branchId()!, this.year(), rows),
        saved,
        this.withTyped([], rows),
      );
    }
  }

  private writeMonths(rows: PlanMonthInput[]): void {
    const saved = this.forgetsMonths(
      rows.map((r) => monthKey(r.kpiId, r.departmentId, r.quarter - 1)),
    );
    if (this.isVersion()) {
      this.runVersion(
        this.versionInputs(
          rows.flatMap((r) =>
            r.months.map((value, m) => ({
              kpiId: r.kpiId,
              departmentId: r.departmentId,
              type: 'MONTH' as const,
              index: (r.quarter - 1) * 3 + m + 1,
              value,
            })),
          ),
        ),
        saved,
      );
    } else {
      this.run(this.api.saveMonths(this.branchId()!, this.year(), rows), saved);
    }
  }

  updateKpis(add: string[], remove: string[]): void {
    if (this.isVersion()) {
      const branch = (kpiId: string): VersionKpiInput => ({ kpiId, departmentId: null });
      this.shapeVersion(add.map(branch), remove.map(branch));
      return;
    }
    this.run(this.api.updateKpis(this.branchId()!, this.year(), add, remove));
  }

  /** Saves year cells; `label` makes the write undoable from the toolbar (bulk actions). */
  saveCells(cells: PlanCellInput[], label?: string): void {
    if (!cells.length) {
      return;
    }
    if (label) {
      this.remember(label, cells, []);
    }
    this.writeCells(cells);
  }

  saveQuarters(rows: PlanQuarterInput[], label?: string): void {
    if (!rows.length) {
      return;
    }
    if (label) {
      this.remember(label, [], rows);
    }
    this.writeQuarters(rows);
  }

  /** The 3 months of some quarters (no undo entry: changing a quarter clears its months on the server). */
  saveMonths(rows: PlanMonthInput[]): void {
    if (rows.length) {
      this.writeMonths(rows);
    }
  }

  /**
   * Auto-fills empty month rows (for all split KPIs or a single KPI, all 4 quarters or one quarter) using last year's
   * same-period monthly actuals as weights (falling back to equal 1/3 split when no history exists). Respects locked
   * months and typed ones by keeping their values and distributing the remainder over the other months.
   */
  fillEmptyMonths(onlyKpi?: PlanKpi, onlyQuarter?: number): number {
    const kpis = onlyKpi ? [onlyKpi] : this.kpis().filter((k) => isSplit(k));
    const quartersToFill = onlyQuarter !== undefined ? [onlyQuarter - 1] : [0, 1, 2, 3];
    const inputs: PlanMonthInput[] = [];
    let filled = 0;
    for (const kpi of kpis) {
      const unitStep = stepOf(kpi.unit, this.prefs().moneyStep);
      for (const scope of this.quarterScopes(kpi)) {
        const hist = this.historyOf(kpi, scope).find((h) => h.year === this.prevYear());
        for (const qIndex of quartersToFill) {
          const qVal = this.quartersOf(kpi, scope)[qIndex]?.value ?? null;
          if (qVal === null || this.monthQuarterEntered(kpi, scope, qIndex)) {
            continue;
          }
          const serverMonths = this.monthsOf(kpi, scope)
            .slice(qIndex * 3, qIndex * 3 + 3)
            .map((v) => v.value);
          const lockedFlags = [0, 1, 2].map((m) => this.isMonthLocked(qIndex * 3 + m + 1));
          const typed = this.monthDraft(kpi, scope, qIndex);
          const months = [0, 1, 2].map((m) => (lockedFlags[m] ? null : (typed?.[m] ?? null)));
          const openIndices = [0, 1, 2].filter((m) => !lockedFlags[m] && months[m] === null);
          if (isBalance(kpi)) {
            const known = months.map((v, m) => (lockedFlags[m] ? serverMonths[m] : v));
            if ((known[2] ?? qVal) === qVal) {
              const line = straightLine(
                this.openingOf(kpi, scope, qIndex),
                [known[0], known[1], qVal],
                unitStep,
              );
              filled += openIndices.length;
              inputs.push({
                kpiId: kpi.kpiId,
                departmentId: scope,
                quarter: qIndex + 1,
                months: line.map((v, m) => (lockedFlags[m] ? null : v)),
              });
            }
            continue;
          }
          const remaining = [0, 1, 2].reduce(
            (rest, m) => rest - (lockedFlags[m] ? (serverMonths[m] ?? 0) : (months[m] ?? 0)),
            qVal,
          );
          // typed months that add up but could not be saved are sent again
          const again = !openIndices.length && !!typed && Math.abs(remaining) <= 1e-6;
          if (!again && (!openIndices.length || remaining < 0)) {
            continue;
          }
          const rawWeights = openIndices.map((m) =>
            Math.max(hist?.actualMonths?.[qIndex * 3 + m] ?? 0, 0),
          );
          const weights =
            rawWeights.reduce((s, w) => s + w, 0) > 0 ? rawWeights : openIndices.map(() => 1);
          const step =
            remaining >= unitStep * openIndices.length
              ? unitStep
              : remaining === Math.floor(remaining)
                ? 1
                : 0;
          // a quarter with no locked month follows the month method of the toolbar
          const byMethod =
            openIndices.length === 3 && remaining > 0
              ? splitMonths(
                  remaining,
                  qIndex + 1,
                  this.historyOf(kpi, scope),
                  this.prevYear(),
                  this.prefs().monthMethod,
                  step,
                )
              : null;
          const parts =
            remaining === 0
              ? openIndices.map(() => 0)
              : (byMethod ?? distribute(remaining, weights, step));
          openIndices.forEach((m, idx) => {
            months[m] = parts[idx];
          });
          filled += openIndices.length || months.filter((v) => v !== null).length;
          inputs.push({
            kpiId: kpi.kpiId,
            departmentId: scope,
            quarter: qIndex + 1,
            months,
          });
        }
      }
    }
    this.saveMonths(inputs);
    return filled;
  }

  /** Open months entered in a quarter (0-2), saved or only typed. */
  private openMonths(kpi: PlanKpi, scope: Scope, q: number): number[] {
    const saved = this.monthsOf(kpi, scope).slice(q * 3, q * 3 + 3);
    const months = this.monthDraft(kpi, scope, q) ?? saved.map((v) => v.value);
    return [0, 1, 2].filter((m) => !this.isMonthLocked(q * 3 + m + 1) && months[m] != null);
  }

  /** Quarters with open months entered, of the rows `match` picks. */
  private quartersWithMonths(match: QuarterMatch) {
    return this.kpis()
      .filter((k) => isSplit(k))
      .flatMap((kpi) =>
        this.quarterScopes(kpi)
          .filter((scope) => match(kpi, scope))
          .flatMap((scope) => [0, 1, 2, 3].map((q) => ({ kpi, scope, q }))),
      )
      .map((x) => ({ ...x, count: this.openMonths(x.kpi, x.scope, x.q).length }))
      .filter((x) => x.count);
  }

  monthClearCount(match: QuarterMatch = () => true): number {
    return this.quartersWithMonths(match).reduce((n, x) => n + x.count, 0);
  }

  /** Clears the open months of the picked rows; the quarter numbers stay. */
  clearMonths(match: QuarterMatch = () => true): void {
    this.saveMonths(
      this.quartersWithMonths(match).map((x) => ({
        kpiId: x.kpi.kpiId,
        departmentId: x.scope,
        quarter: x.q + 1,
        months: [null, null, null],
      })),
    );
  }

  // ---------------------------------------------------------------- saved versions

  loadDrafts(): void {
    const branchId = this.branchId();
    const year = this.year();
    if (!branchId || !year) {
      return;
    }
    this.api.listDrafts(branchId, year).subscribe({
      next: (drafts) => this.drafts.set(drafts),
      error: (error: HttpErrorResponse) => this.notifyError(error),
    });
  }

  /** The plan as it is on screen, in the form a saved version keeps. */
  snapshot(): PlanSnapshot {
    const kpis = this.plan()?.kpis ?? [];
    const cells: PlanCellInput[] = [];
    const quarters: PlanQuarterInput[] = [];
    for (const kpi of kpis) {
      cells.push({
        kpiId: kpi.kpiId,
        departmentId: null,
        value: kpi.year.value,
        source: kpi.year.source,
      });
      for (const dept of this.deptCells(kpi)) {
        cells.push({
          kpiId: kpi.kpiId,
          departmentId: dept.departmentId,
          value: dept.year.value,
          source: dept.year.source,
        });
      }
      for (const scope of this.quarterScopes(kpi)) {
        const values = this.quartersOf(kpi, scope);
        quarters.push({
          kpiId: kpi.kpiId,
          departmentId: scope,
          quarters: values.map((v) => v.value),
          sources: values.map((v) => v.source),
        });
      }
    }
    return {
      version: 1,
      kpiIds: kpis.map((k) => k.kpiId),
      cells,
      quarters,
      departments: kpis.flatMap((k) =>
        this.deptCells(k).map((d) => ({ kpiId: k.kpiId, departmentId: d.departmentId })),
      ),
    };
  }

  /** Saves the plan on screen as a new version, or overwrites the open one when `overwrite` is true. */
  saveVersion(name: string | null, overwrite: boolean): void {
    const branchId = this.branchId();
    const year = this.year();
    const openId = this.activeDraftId();
    if (!branchId || !year) {
      return;
    }
    const payload = JSON.stringify(this.snapshot());
    const request =
      overwrite && openId
        ? this.api.updateDraft(openId, { name, payload })
        : this.api.createDraft(branchId, year, name, payload);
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

  /** Puts a saved version on screen: the differences with the plan on screen are sent to the server. */
  openVersion(draftId: string): void {
    this.saving.set(true);
    this.api
      .getDraft(draftId)
      .pipe(
        switchMap((draft) => {
          this.activeDraftId.set(draft.id);
          return this.restore(parseSnapshot(draft.payload));
        }),
      )
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.notify('ok', this.i18n.localization.targetPlan.versions.opened);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.reloadAfterFailedOpen(error);
        },
      });
  }

  /** The version is applied in several requests: after a failure the screen shows what the server kept. */
  private reloadAfterFailedOpen(failure: HttpErrorResponse): void {
    const branchId = this.branchId();
    if (!branchId) {
      this.notifyError(failure);
      return;
    }
    const reason = (failure.error as ApiResponse<unknown> | undefined)?.message ?? '';
    this.api.get(branchId, this.year()).subscribe({
      next: (plan) => {
        this.setPlan(plan);
        this.notify(
          'error',
          this.i18n.localization.targetPlan.versions.openFailed.replace('{reason}', reason).trim(),
        );
      },
      error: (error: HttpErrorResponse) => this.notifyError(error),
    });
  }

  /**
   * Makes the plan equal to `snapshot`: KPIs added or removed first, then their departments, then the year numbers and
   * quarters that differ.
   */
  private restore(snapshot: PlanSnapshot): Observable<YearPlan> {
    const plan = this.plan()!;
    const current = this.snapshot();

    const onScreen = plan.kpis.map((k) => k.kpiId);
    const add = snapshot.kpiIds.filter((id) => !onScreen.includes(id));
    const remove = onScreen.filter((id) => !snapshot.kpiIds.includes(id));
    const cellKey = (c: PlanCellInput) => `${c.kpiId}|${c.departmentId ?? ''}`;
    const before = new Map(current.cells.map((c) => [cellKey(c), c]));
    const cells = snapshot.cells.filter((c) => {
      const old = before.get(cellKey(c));
      return !old || old.value !== c.value || old.source !== c.source;
    });
    const quarterKey = (r: PlanQuarterInput) => `${r.kpiId}|${r.departmentId ?? ''}`;
    const quarterBefore = new Map(
      current.quarters.map((r) => [quarterKey(r), JSON.stringify(r.quarters)]),
    );
    const quarters = snapshot.quarters.filter(
      (r) => quarterBefore.get(quarterKey(r)) !== JSON.stringify(r.quarters),
    );
    const pairKey = (p: PlanDepartmentKpi) => `${p.kpiId}|${p.departmentId}`;
    const pairsBefore = new Set(current.departments.map(pairKey));
    const pairsAfter = new Set(snapshot.departments.map(pairKey));
    const give = snapshot.departments.filter((p) => !pairsBefore.has(pairKey(p)));
    const take = current.departments.filter(
      (p) => !pairsAfter.has(pairKey(p)) && snapshot.kpiIds.includes(p.kpiId),
    );
    const branchId = this.branchId()!;
    const year = this.year();

    const kpis$ =
      add.length || remove.length ? this.api.updateKpis(branchId, year, add, remove) : of(plan);
    return kpis$.pipe(
      tap((p) => this.setPlan(p)),
      switchMap(() =>
        give.length || take.length
          ? this.api.updateDepartments(branchId, year, give, take)
          : of(this.plan()!),
      ),
      tap((p) => this.setPlan(p)),
      switchMap(() =>
        cells.length ? this.api.saveCells(branchId, year, cells) : of(this.plan()!),
      ),
      tap((p) => this.setPlan(p)),
      switchMap(() =>
        quarters.length ? this.api.saveQuarters(branchId, year, quarters) : of(this.plan()!),
      ),
      tap((p) => this.setPlan(p)),
    );
  }

  private notifyError(error: HttpErrorResponse): void {
    const body = error.error as ApiResponse<unknown> | undefined;
    this.notify('error', body?.message ?? this.i18n.localization.targetPlan.saveFailed);
  }

  undo(): void {
    const entry = this.undoStack.pop();
    this.canUndo.set(this.undoStack.length > 0);
    if (!entry) {
      return;
    }
    // what was taken out of the plan since cannot get its numbers back
    const cells = entry.cells.filter((c) => this.inPlan(c.kpiId, c.departmentId));
    const quarters = entry.quarters.filter((r) => this.inPlan(r.kpiId, r.departmentId));
    if (cells.length) {
      this.writeCells(cells);
    }
    if (quarters.length) {
      this.writeQuarters(quarters);
    }
    this.notify('ok', this.i18n.localization.targetPlan.undone.replace('{label}', entry.label));
  }

  private remember(label: string, cells: PlanCellInput[], quarters: PlanQuarterInput[]): void {
    const kpis = this.kpis();
    const find = (id: string) => kpis.find((k) => k.kpiId === id);
    this.undoStack.push({
      label,
      cells: cells.map((c) => {
        const k = find(c.kpiId);
        const old =
          c.departmentId === null
            ? k?.year
            : k?.departments.find((d) => d.departmentId === c.departmentId)?.year;
        return {
          kpiId: c.kpiId,
          departmentId: c.departmentId,
          value: old?.value ?? null,
          source: old?.source ?? null,
        };
      }),
      quarters: quarters.map((r) => {
        const k = find(r.kpiId);
        const old = k ? this.quartersOf(k, r.departmentId) : [];
        return {
          kpiId: r.kpiId,
          departmentId: r.departmentId,
          quarters: old.map((v) => v.value),
          sources: old.map((v) => v.source),
        };
      }),
    });
    this.canUndo.set(true);
  }

  private run(request: Observable<YearPlan>, saved?: () => void, typed?: YearPlan): void {
    this.enqueue(request.pipe(map((plan) => ({ saved, show: () => this.setPlan(plan) }))), typed);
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

  // ---------------------------------------------------------------- suggestions

  private basisOf(kpi: PlanKpi): DeptBasis[] {
    return this.deptCells(kpi).map((d) => ({
      departmentId: d.departmentId,
      headcount: d.headcount,
      history: d.history,
    }));
  }

  /** The branch number already set, else a suggested one (never next to numbers given with a file). */
  branchFor(kpi: PlanKpi): number | null {
    const p = this.prefs();
    return kpi.year.value !== null || this.hasAssigned()
      ? kpi.year.value
      : suggestBranch(
          kpi.history,
          this.prevYear(),
          p.branchMethod,
          p.pct,
          kpi.direction,
          stepOf(kpi.unit, p.moneyStep),
          kpi.aggregationType,
        );
  }

  /** Empty department cells of one KPI: SUM from what the branch still has left, a level KPI gets the branch number. */
  splitChanges(kpi: PlanKpi, total = kpi.year.value): PlanCellInput[] {
    const cells = this.deptCells(kpi);
    const empty = cells.filter((d) => d.year.value === null);
    if (total === null || !empty.length) {
      return [];
    }
    const sug = (departmentId: string, value: number): PlanCellInput => ({
      kpiId: kpi.kpiId,
      departmentId,
      value,
      source: 'SUGGESTED',
    });
    if (!isSplit(kpi)) {
      return empty.map((d) => sug(d.departmentId, total));
    }
    const step = stepOf(kpi.unit, this.prefs().moneyStep);
    const all = this.basisOf(kpi);
    const basis =
      empty.length === cells.length
        ? all
        : all.filter((b) => empty.some((d) => d.departmentId === b.departmentId));
    const left = Math.max(0, total - cells.reduce((s, d) => s + (d.year.value ?? 0), 0));
    const parts = splitDepartments(
      empty.length === cells.length ? total : left,
      basis,
      this.prefs().deptMethod,
      this.prevYear(),
      step,
    );
    return basis.map((b, i) => sug(b.departmentId, parts[i]));
  }

  /** Fills every empty year cell (branch numbers first, then departments). */
  fillEmptyYear(only?: PlanKpi): number {
    const cells: PlanCellInput[] = [];
    for (const k of only ? [only] : this.kpis()) {
      const total = this.branchFor(k);
      if (k.year.value === null && total !== null) {
        cells.push({ kpiId: k.kpiId, departmentId: null, value: total, source: 'SUGGESTED' });
      }
      cells.push(...this.splitChanges(k, total));
    }
    this.saveCells(cells, this.i18n.localization.targetPlan.fillEmpty);
    return cells.length;
  }

  /** Fills the empty numbers of one department from what the branch still has left. */
  fillDepartment(departmentId: string): number {
    const cells = this.kpis()
      .flatMap((k) => this.splitChanges(k))
      .filter((c) => c.departmentId === departmentId);
    this.saveCells(cells, this.i18n.localization.targetPlan.fillEmpty);
    return cells.length;
  }

  clearSuggestedYear(): number {
    const cells = this.suggestedCells();
    this.saveCells(cells, this.i18n.localization.targetPlan.clearSuggested);
    return cells.length;
  }

  /** The balance a quarter (0-3) starts from: the quarter before it, or the last one of last year. */
  openingOf(kpi: PlanKpi, scope: Scope, q: number): number | null {
    return q
      ? (this.quartersOf(kpi, scope)[q - 1]?.value ?? null)
      : (this.historyOf(kpi, scope).find((h) => h.year === this.prevYear())?.actualQuarters[3] ??
          null);
  }

  /** The 4 quarters of a row, the empty ones filled. */
  private filledQuarters(kpi: PlanKpi, scope: Scope, year: number): (number | null)[] {
    const p = this.prefs();
    const parts = this.quartersOf(kpi, scope).map((q) => q.value);
    const step = stepOf(kpi.unit, p.moneyStep);
    if (isBalance(kpi)) {
      return straightLine(
        this.openingOf(kpi, scope, 0),
        parts.map((v, i) => (i === 3 ? (v ?? year) : v)),
        step,
      );
    }
    // the empty quarters share what the typed ones leave, in the proportions of the quarter method
    const shape = splitQuarters(
      year,
      this.historyOf(kpi, scope),
      this.prevYear(),
      p.quarterMethod,
      step,
    );
    const open = parts.map((v, i) => (v === null ? i : -1)).filter((i) => i >= 0);
    const left = Math.max(0, year - parts.reduce<number>((s, v) => s + (v ?? 0), 0));
    const weights = open.map((i) => shape[i]);
    const shares = distribute(left, weights.some((w) => w > 0) ? weights : open.map(() => 1), step);
    open.forEach((i, j) => (parts[i] = shares[j]));
    return parts;
  }

  /** Fills every empty quarter row with the quarter method (rows keep what is typed: only empty quarters change). */
  fillEmptyQuarters(only?: PlanKpi): number {
    const rows: PlanQuarterInput[] = [];
    for (const k of only ? [only] : this.kpis()) {
      for (const scope of this.quarterScopes(k)) {
        const year = this.yearOf(k, scope);
        const current = this.quartersOf(k, scope);
        if (year === null || current.every((q) => q.value !== null)) {
          continue;
        }
        rows.push({
          kpiId: k.kpiId,
          departmentId: scope,
          quarters: this.filledQuarters(k, scope, year),
          sources: current.map((q) =>
            q.value === null ? 'SUGGESTED' : q.source,
          ) as (PlanValueSource | null)[],
        });
      }
    }
    const filled = rows.reduce(
      (n, r) =>
        n +
        this.quartersOf(
          this.kpis().find((k) => k.kpiId === r.kpiId)!,
          r.departmentId,
        ).filter((q) => q.value === null).length,
      0,
    );
    this.saveQuarters(rows, this.i18n.localization.targetPlan.fillEmpty);
    return filled;
  }

  /** Splits the years a version gives over their quarters like last year's results, from the quarter each starts in. */
  suggestAdded(kpi: PlanKpi): void {
    const step = stepOf(kpi.unit, this.prefs().moneyStep);
    this.saveQuarters(
      this.quarterScopes(kpi)
        .filter((scope) => this.isAdded(kpi, scope) && this.yearOf(kpi, scope))
        .map((scope) => {
          const year = this.yearOf(kpi, scope)!;
          const first = this.firstQuarter(kpi, scope);
          const past = this.historyOf(kpi, scope).find((h) => h.year === this.prevYear());
          const weights = [0, 1, 2, 3]
            .slice(first)
            .map((q) => Math.max(past?.actualQuarters[q] ?? 0, 0));
          const parts = distribute(
            year,
            weights.some((w) => w > 0) ? weights : weights.map(() => 1),
            year >= step * weights.length ? step : Number.isInteger(year) ? 1 : 0,
          );
          return {
            kpiId: kpi.kpiId,
            departmentId: scope,
            quarters: [0, 1, 2, 3].map((q) => (q < first ? null : parts[q - first])),
            sources: [null, null, null, null],
          };
        }),
      this.i18n.localization.targetPlan.splitKpi,
    );
  }

  /**
   * Clears the suggested quarters of the rows `match` keeps (all rows by default: a KPI card passes its KPI, a
   * department row or card its department); typed and imported quarters stay.
   */
  clearSuggestedQuarters(match: QuarterMatch = () => true): void {
    const rows: PlanQuarterInput[] = [];
    for (const k of this.kpis()) {
      for (const scope of this.quarterScopes(k).filter((s) => match(k, s))) {
        const q = this.quartersOf(k, scope);
        if (q.some((v) => v.source === 'SUGGESTED')) {
          rows.push({
            kpiId: k.kpiId,
            departmentId: scope,
            quarters: q.map((v) => (v.source === 'SUGGESTED' ? null : v.value)),
            sources: q.map((v) => (v.source === 'SUGGESTED' ? null : v.source)),
          });
        }
      }
    }
    this.saveQuarters(rows, this.i18n.localization.targetPlan.clearSuggested);
  }

  /** Empties the quarters of a balance; its last one goes back to the year. */
  clearBalance(kpi: PlanKpi, match: (scope: Scope) => boolean): void {
    this.saveQuarters(
      this.quarterScopes(kpi)
        .filter(match)
        .map((scope) => ({
          kpiId: kpi.kpiId,
          departmentId: scope,
          quarters: [null, null, null, this.yearOf(kpi, scope)],
          sources: [null, null, null, null],
        })),
      this.i18n.localization.targetPlan.balance.clear,
    );
  }

  /** Suggested quarter cells of the rows `match` keeps (all rows by default). */
  suggestedQuarterCount(match: QuarterMatch = () => true): number {
    return this.kpis().reduce(
      (n, k) =>
        n +
        this.quarterScopes(k)
          .filter((s) => match(k, s))
          .reduce(
            (m, s) => m + this.quartersOf(k, s).filter((v) => v.source === 'SUGGESTED').length,
            0,
          ),
      0,
    );
  }

  // ---------------------------------------------------------------- prefs

  setPrefs(patch: Partial<PlanPrefs>): void {
    this.prefs.update((p) => ({ ...p, ...patch }));
    this.version.update((v) => v + 1);
    try {
      localStorage.setItem(PREFS_KEY, JSON.stringify(this.prefs()));
    } catch {
      // private mode: keep the settings for this page only
    }
  }

  private readPrefs(): PlanPrefs {
    try {
      const raw = localStorage.getItem(PREFS_KEY);
      return raw ? { ...DEFAULT_PREFS, ...(JSON.parse(raw) as Partial<PlanPrefs>) } : DEFAULT_PREFS;
    } catch {
      return DEFAULT_PREFS;
    }
  }

  departmentsOf(kpi: PlanKpi): PlanDepartment[] {
    const ids = new Set(this.deptCells(kpi).map((d) => d.departmentId));
    return this.departments().filter((d) => ids.has(d.id));
  }
}
