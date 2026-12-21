import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, of, switchMap, tap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanCellInput,
  PlanDepartment,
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
  MonthMethod,
  QuarterMethod,
  splitDepartments,
  splitMonths,
  splitQuarters,
  stepOf,
  suggestAverage,
  suggestBranch,
} from './plan-engine';
import { evaluate, fromInput, isFormula, MoneyUnit, scaleOf, toInput } from './plan-number';
import { GridCell } from './plan-grid.component';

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
const asPlanValue = (v: VersionValue | undefined): PlanValue => ({
  value: v?.value ?? null,
  source: v?.value == null ? null : 'USER',
});

/**
 * The published plan with the numbers of a version on top: the same KPIs, keeping only the departments the version
 * has, so the year, quarter and month steps read a version like a new year.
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
          departments: k.departments
            .filter((d) => rows.has(d.departmentId))
            .map((d) => ({ ...fill(d, rows.get(d.departmentId)!), eligible: true })),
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
  readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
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
    return this.isVersion()
      ? kpi.departments
      : kpi.departments.filter((d) => d.deptYearId !== null);
  }

  /** Gives KPIs of a new year to departments, or takes them back with their numbers. */
  setDepartments(add: PlanDepartmentKpi[], remove: PlanDepartmentKpi[] = []): void {
    if (add.length || remove.length) {
      this.run(this.api.updateDepartments(this.branchId()!, this.year(), add, remove));
    }
  }

  removeDepartmentFromKpi(kpiId: string, departmentId: string): void {
    this.setDepartments([], [{ kpiId, departmentId }]);
  }

  /** Takes every KPI back from a department; for the branch, removes the KPIs no department has. */
  removeAllKpisForDepartment(departmentId: string): void {
    const has = (k: PlanKpi) => this.deptCells(k).some((d) => d.departmentId === departmentId);
    if (departmentId === '__branch') {
      const branchOnly = this.kpis().filter((k) => !this.deptCells(k).length);
      if (branchOnly.length) {
        this.updateKpis(
          [],
          branchOnly.map((k) => k.kpiId),
        );
      }
      return;
    }
    this.setDepartments(
      [],
      this.kpis()
        .filter(has)
        .map((k) => ({ kpiId: k.kpiId, departmentId })),
    );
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
    this.isVersion()
      ? []
      : this.kpis().filter((k) => this.isShared(k) && !this.deptCells(k).length),
  );

  /** The KPI is worked on by departments: it must be given to one of them. */
  isShared(kpi: PlanKpi): boolean {
    return this.deptCells(kpi).length > 0 || kpi.departments.some((d) => d.eligible);
  }

  isSum(kpi: PlanKpi): boolean {
    return kpi.aggregationType === 'SUM';
  }

  /** Departments with a real target for the KPI: a number, and for a SUM KPI not 0. */
  assignedDepts(kpi: PlanKpi) {
    // 0 is a real target on a lower-is-better KPI (risk events, complaints)
    return this.deptCells(kpi).filter(
      (d) =>
        d.year.value !== null &&
        (d.year.value !== 0 || !this.isSum(kpi) || kpi.direction !== 'HIGHER_BETTER'),
    );
  }

  /** Departments that have the KPI but no number yet. */
  missingDepts(kpi: PlanKpi): string[] {
    return this.deptCells(kpi)
      .filter((d) => d.year.value === null)
      .map((d) => d.departmentId);
  }

  /** Department total of a SUM KPI against the branch number (null when nothing to compare). */
  deptGap(kpi: PlanKpi): number | null {
    const cells = this.deptCells(kpi);
    if (!this.isSum(kpi) || kpi.year.value === null || !cells.some((d) => d.year.value !== null)) {
      return null;
    }
    return cells.reduce((s, d) => s + (d.year.value ?? 0), 0) - kpi.year.value;
  }

  /**
   * Year step done: branch number set, given to a department (when one works on it), every department filled and SUM
   * totals equal (D2).
   */
  yearDone(kpi: PlanKpi): boolean {
    const cells = this.deptCells(kpi);
    return (
      kpi.year.value !== null &&
      cells.every((d) => d.year.value !== null) &&
      (cells.length > 0 || !this.isShared(kpi)) &&
      (!cells.length || this.assignedDepts(kpi).length > 0 || kpi.year.value === 0) &&
      (this.deptGap(kpi) ?? (cells.length && this.isSum(kpi) ? -kpi.year.value : 0)) === 0
    );
  }

  /** Quarter rows of a KPI: its departments (the branch when no department can have it). Only SUM KPIs are split. */
  quarterScopes(kpi: PlanKpi): Scope[] {
    if (!this.isSum(kpi)) {
      return [];
    }
    return this.isShared(kpi) ? this.assignedDepts(kpi).map((d) => d.departmentId) : [null];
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
    // a version of a plan published without months has nothing to split by month
    if (
      this.isVersion() &&
      [1, 2, 3].every(
        (m) => this.versionValue(kpi.kpiId, scope, 'MONTH', qIndex * 3 + m)?.value == null,
      )
    ) {
      return true;
    }
    const qVal = this.quartersOf(kpi, scope)[qIndex]?.value ?? null;
    if (qVal === null) {
      return false;
    }
    const ms = this.monthsOf(kpi, scope)
      .slice(qIndex * 3, qIndex * 3 + 3)
      .map((v) => v.value);
    if (ms.length === 3 && ms.every((v) => v !== null)) {
      const sum = ms.reduce<number>((s, v) => s + (v ?? 0), 0);
      return Math.abs(sum - qVal) <= 1e-6;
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

  /** A quarter row is done when its 4 quarters add up to its year. */
  quarterDone(kpi: PlanKpi, scope: Scope): boolean {
    const year = this.yearOf(kpi, scope);
    const q = this.quartersOf(kpi, scope).map((v) => v.value);
    return (
      year !== null &&
      q.length === 4 &&
      q.every((v) => v !== null) &&
      q.reduce<number>((s, v) => s + (v ?? 0), 0) === year
    );
  }

  openQuarterScopes(kpi: PlanKpi): Scope[] {
    return this.quarterScopes(kpi).filter((s) => !this.quarterDone(kpi, s));
  }

  readonly counts = computed(() => {
    const kpis = this.kpis();
    const sums = kpis.filter((k) => this.isSum(k) && this.quarterScopes(k).length);
    const deptSums = kpis.filter((k) => this.isSum(k) && this.deptCells(k).length);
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

  format(value: number | null, unit: string): string {
    return toInput(value, unit, this.prefs().money);
  }

  unitLabel(unit: string): string {
    const money = this.i18n.localization.targetPlan.money;
    return /VND|đồng/i.test(unit) ? money[this.prefs().money] : unit;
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
      return result;
    }
    const value = fromInput(text, kpi.unit, this.prefs().money);
    return value === undefined ? { error: t.invalid } : { value };
  }

  // ---------------------------------------------------------------- loading and writes

  load(branchId: string, year: number): Observable<YearPlan> {
    this.branchId.set(branchId);
    return this.api.get(branchId, year);
  }

  setPlan(plan: YearPlan): void {
    this.plan.set(plan);
    this.version.update((v) => v + 1);
  }

  // ---------------------------------------------------------------- version mode

  /** Opens a version in the steps, over the published plan on screen. */
  openPlanVersion(version: PlanVersionDetail): void {
    this.basePlan ??= this.plan();
    this.showVersion(version);
  }

  /** Back to the published plan. */
  closePlanVersion(): void {
    if (this.basePlan) {
      this.versionDetail.set(null);
      this.setPlan(this.basePlan);
      this.basePlan = null;
      this.undoStack.length = 0;
      this.canUndo.set(false);
    }
  }

  private showVersion(version: PlanVersionDetail): void {
    this.versionDetail.set(version);
    this.setPlan(overlayVersion(this.basePlan!, version));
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
   * only (🔒 for a closed period); a number that differs from the one in effect gets a dot and its old value as a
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
      return {
        ...cell,
        edit: false,
        tone: 'ro',
        locked: locked || cell.locked,
        title: locked ? this.i18n.localization.targetPlan.progress.locked : cell.title,
      };
    }
    const follows = scope === null && this.isSum(kpi) && kpi.departments.length > 0;
    const edit = !!cell.edit && value.editable && !follows;
    const changed = value.value !== value.applied;
    const t = this.i18n.localization.targetPlan.version;
    return {
      ...cell,
      edit,
      tone: edit ? (changed ? 'imp' : 'user') : 'ro',
      locked: !value.editable,
      text: `${changed ? '● ' : ''}${cell.text}`,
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
    const follows = this.isSum(kpi) && kpi.departments.length > 0;
    return this.isDraft() && !follows && !!this.versionValue(kpi.kpiId, null, 'YEAR', 1)?.editable;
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
        const follows =
          r.departmentId === null && !!kpi && this.isSum(kpi) && kpi.departments.length > 0;
        return r.value !== null && !follows && !!current?.editable && current.value !== r.value;
      })
      .map((r) => ({
        kpiId: r.kpiId,
        departmentId: r.departmentId,
        periodType: r.type,
        index: r.index,
        value: r.value!,
      }));
  }

  private runVersion(cells: VersionCellInput[]): void {
    const version = this.versionDetail();
    if (!version || !cells.length) {
      this.version.update((v) => v + 1);
      return;
    }
    this.saving.set(true);
    this.api.saveVersionCells(version.id, cells).subscribe({
      next: (detail) => {
        this.saving.set(false);
        this.showVersion(detail);
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.notifyError(error);
        this.version.update((v) => v + 1);
      },
    });
  }

  private writeCells(cells: PlanCellInput[]): void {
    if (this.isVersion()) {
      this.runVersion(
        this.versionInputs(cells.map((c) => ({ ...c, type: 'YEAR' as const, index: 1 }))),
      );
    } else {
      this.run(this.api.saveCells(this.branchId()!, this.year(), cells));
    }
  }

  private writeQuarters(rows: PlanQuarterInput[]): void {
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
      );
    } else {
      this.run(this.api.saveQuarters(this.branchId()!, this.year(), rows));
    }
  }

  private writeMonths(rows: PlanMonthInput[]): void {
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
      );
    } else {
      this.run(this.api.saveMonths(this.branchId()!, this.year(), rows));
    }
  }

  updateKpis(add: string[], remove: string[]): void {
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
   * Auto-fills empty month rows (for all SUM KPIs or a single KPI, all 4 quarters or one quarter) using last year's
   * same-period monthly actuals as weights (falling back to equal 1/3 split when no history exists). Respects locked
   * months by keeping their existing values and distributing the remainder over open months.
   */
  fillEmptyMonths(onlyKpi?: PlanKpi, onlyQuarter?: number): number {
    const kpis = onlyKpi ? [onlyKpi] : this.kpis().filter((k) => this.isSum(k));
    const quartersToFill = onlyQuarter !== undefined ? [onlyQuarter - 1] : [0, 1, 2, 3];
    const inputs: PlanMonthInput[] = [];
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
          const openIndices = [0, 1, 2].filter((m) => !lockedFlags[m]);
          if (openIndices.length === 0) {
            continue;
          }
          const lockedSum = [0, 1, 2].reduce(
            (sum, m) => sum + (lockedFlags[m] ? (serverMonths[m] ?? 0) : 0),
            0,
          );
          const remaining = qVal - lockedSum;
          if (remaining < 0) {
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
          const months: (number | null)[] = [null, null, null];
          openIndices.forEach((m, idx) => {
            months[m] = parts[idx];
          });
          inputs.push({
            kpiId: kpi.kpiId,
            departmentId: scope,
            quarter: qIndex + 1,
            months,
          });
        }
      }
    }
    if (inputs.length) {
      this.saveMonths(inputs);
    }
    return inputs.length;
  }

  /** Month rows (KPI, scope, quarter) with an open month entered that `match` picks. */
  private monthRowsToClear(match: QuarterMatch): PlanMonthInput[] {
    const rows: PlanMonthInput[] = [];
    for (const kpi of this.kpis().filter((k) => this.isSum(k))) {
      for (const scope of this.quarterScopes(kpi).filter((s) => match(kpi, s))) {
        const months = this.monthsOf(kpi, scope);
        [0, 1, 2, 3]
          .filter((q) =>
            [0, 1, 2].some(
              (m) => !this.isMonthLocked(q * 3 + m + 1) && months[q * 3 + m]?.value != null,
            ),
          )
          .forEach((q) =>
            rows.push({
              kpiId: kpi.kpiId,
              departmentId: scope,
              quarter: q + 1,
              months: [null, null, null],
            }),
          );
      }
    }
    return rows;
  }

  monthClearCount(match: QuarterMatch): number {
    return this.monthRowsToClear(match).length;
  }

  /** Clears the open months of the picked rows, quarter by quarter. */
  clearMonths(match: QuarterMatch): number {
    const rows = this.monthRowsToClear(match);
    this.saveMonths(rows);
    return rows.length;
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
      (p) => !pairsAfter.has(pairKey(p)) && !remove.includes(p.kpiId),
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
    if (entry.cells.length) {
      this.writeCells(entry.cells);
    }
    if (entry.quarters.length) {
      this.writeQuarters(entry.quarters);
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

  private run(request: Observable<YearPlan>): void {
    this.saving.set(true);
    request.subscribe({
      next: (plan) => {
        this.saving.set(false);
        this.setPlan(plan);
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        const body = error.error as ApiResponse<unknown> | undefined;
        this.notify('error', body?.message ?? this.i18n.localization.targetPlan.saveFailed);
        this.version.update((v) => v + 1);
      },
    });
  }

  notify(kind: 'ok' | 'error', text: string): void {
    this.message.set({ kind, text });
  }

  // ---------------------------------------------------------------- suggestions

  private basisOf(kpi: PlanKpi): DeptBasis[] {
    return this.deptCells(kpi).map((d) => ({
      departmentId: d.departmentId,
      headcount: d.headcount,
      history: d.history,
    }));
  }

  /** Suggested branch number (or the one already set). */
  branchFor(kpi: PlanKpi): number | null {
    const p = this.prefs();
    return (
      kpi.year.value ??
      suggestBranch(
        kpi.history,
        this.prevYear(),
        p.branchMethod,
        p.pct,
        kpi.direction,
        stepOf(kpi.unit, p.moneyStep),
      )
    );
  }

  /** Empty department cells of one KPI: SUM from what the branch still has left, AVG / RATIO per department (D4). */
  splitChanges(kpi: PlanKpi, total = this.branchFor(kpi)): PlanCellInput[] {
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
    if (!this.isSum(kpi)) {
      return this.basisOf(kpi)
        .filter((b) => empty.some((d) => d.departmentId === b.departmentId))
        .map((b) => sug(b.departmentId, suggestAverage(total, b, this.prevYear())));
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
      .flatMap((k) => this.splitChanges(k, k.year.value))
      .filter((c) => c.departmentId === departmentId);
    this.saveCells(cells, this.i18n.localization.targetPlan.fillEmpty);
    return cells.length;
  }

  clearSuggestedYear(): number {
    const cells = this.suggestedCells();
    this.saveCells(cells, this.i18n.localization.targetPlan.clearSuggested);
    return cells.length;
  }

  /** Fills every empty quarter row with the quarter method (rows keep what is typed: only empty quarters change). */
  fillEmptyQuarters(only?: PlanKpi): number {
    const rows: PlanQuarterInput[] = [];
    const p = this.prefs();
    for (const k of only ? [only] : this.kpis()) {
      for (const scope of this.quarterScopes(k)) {
        const year = this.yearOf(k, scope);
        const current = this.quartersOf(k, scope);
        if (year === null || current.every((q) => q.value !== null)) {
          continue;
        }
        // the empty quarters share what the typed ones leave, in the proportions of the quarter method
        const step = stepOf(k.unit, p.moneyStep);
        const shape = splitQuarters(
          year,
          this.historyOf(k, scope),
          this.prevYear(),
          p.quarterMethod,
          step,
        );
        const open = current.map((q, i) => (q.value === null ? i : -1)).filter((i) => i >= 0);
        const left = Math.max(0, year - current.reduce((s, q) => s + (q.value ?? 0), 0));
        const weights = open.map((i) => shape[i]);
        const shares = distribute(
          left,
          weights.some((w) => w > 0) ? weights : open.map(() => 1),
          step,
        );
        const parts = current.map((q) => q.value);
        open.forEach((i, j) => (parts[i] = shares[j]));
        rows.push({
          kpiId: k.kpiId,
          departmentId: scope,
          quarters: parts,
          sources: current.map((q) =>
            q.value === null ? 'SUGGESTED' : q.source,
          ) as (PlanValueSource | null)[],
        });
      }
    }
    this.saveQuarters(rows, this.i18n.localization.targetPlan.fillEmpty);
    return rows.length;
  }

  /**
   * Clears the suggested quarters of the rows `match` keeps (all rows by default: a KPI card passes its KPI, a
   * department row or card its department); typed and imported quarters stay.
   */
  clearSuggestedQuarters(match: QuarterMatch = () => true): number {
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
    return rows.length;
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
