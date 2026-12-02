import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanCellInput,
  PlanDepartment,
  PlanKpi,
  PlanQuarterInput,
  PlanValueSource,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import {
  BranchMethod,
  DeptBasis,
  DeptMethod,
  distribute,
  QuarterMethod,
  splitDepartments,
  splitQuarters,
  stepOf,
  suggestAverage,
  suggestBranch,
} from './plan-engine';
import { evaluate, fromInput, isFormula, MoneyUnit, scaleOf, toInput } from './plan-number';

/** Settings the BM picks on the toolbar menus, remembered per browser (D5 / D6). */
export interface PlanPrefs {
  branchMethod: BranchMethod;
  pct: number;
  deptMethod: DeptMethod;
  quarterMethod: QuarterMethod;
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
  money: 'trieu',
  moneyStep: 1e7,
  compareTwoYears: false,
};

/** A plan scope: the branch (`null`) or a department. */
export type Scope = string | null;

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

  readonly year = computed(() => this.plan()?.year ?? 0);
  readonly prevYear = computed(() => this.year() - 1);
  readonly kpis = computed(() => this.plan()?.kpis ?? []);
  readonly departments = computed(() => this.plan()?.departments ?? []);
  readonly isDraft = computed(() => this.plan()?.status === 'DRAFT');

  // ---------------------------------------------------------------- reading helpers

  departmentName(id: string): string {
    return this.departments().find((d) => d.id === id)?.name ?? id;
  }

  /** Departments a KPI is set for: eligible ones, plus any with a number already (none for NO_AGGREGATION). */
  deptCells(kpi: PlanKpi) {
    return kpi.departments.filter((d) => d.eligible || d.year.value !== null);
  }

  isSum(kpi: PlanKpi): boolean {
    return kpi.aggregationType === 'SUM';
  }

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

  /** Year step done: branch number set, every department set, SUM totals equal (D2). */
  yearDone(kpi: PlanKpi): boolean {
    return (
      kpi.year.value !== null &&
      this.missingDepts(kpi).length === 0 &&
      (this.deptGap(kpi) ?? 0) === 0
    );
  }

  /** Quarter rows of a KPI: the departments (or the branch when it has none). Only SUM KPIs are split. */
  quarterScopes(kpi: PlanKpi): Scope[] {
    if (!this.isSum(kpi)) {
      return [];
    }
    const cells = this.deptCells(kpi);
    return cells.length ? cells.map((d) => d.departmentId) : [null];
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

  historyOf(kpi: PlanKpi, scope: Scope) {
    return scope === null
      ? kpi.history
      : (kpi.departments.find((d) => d.departmentId === scope)?.history ?? []);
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
    const sums = kpis.filter((k) => this.isSum(k) && this.deptCells(k).length);
    return {
      kpis: kpis.length,
      branchSet: kpis.filter((k) => k.year.value !== null).length,
      yearDone: kpis.filter((k) => this.yearDone(k)).length,
      missingCells: kpis.reduce((n, k) => n + this.missingDepts(k).length, 0),
      suggested: this.suggestedCells().length,
      quarterRows: sums.reduce((n, k) => n + this.quarterScopes(k).length, 0),
      quarterOpen: sums.reduce((n, k) => n + this.openQuarterScopes(k).length, 0),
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

  create(kpiIds: string[]): Observable<YearPlan> {
    return this.api.create(this.branchId()!, this.year() || this.plan()!.year, kpiIds);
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
    this.run(this.api.saveCells(this.branchId()!, this.year(), cells));
  }

  saveQuarters(rows: PlanQuarterInput[], label?: string): void {
    if (!rows.length) {
      return;
    }
    if (label) {
      this.remember(label, [], rows);
    }
    this.run(this.api.saveQuarters(this.branchId()!, this.year(), rows));
  }

  undo(): void {
    const entry = this.undoStack.pop();
    this.canUndo.set(this.undoStack.length > 0);
    if (!entry) {
      return;
    }
    if (entry.cells.length) {
      this.run(this.api.saveCells(this.branchId()!, this.year(), entry.cells));
    }
    if (entry.quarters.length) {
      this.run(this.api.saveQuarters(this.branchId()!, this.year(), entry.quarters));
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

  clearSuggestedQuarters(): number {
    const rows: PlanQuarterInput[] = [];
    for (const k of this.kpis()) {
      for (const scope of this.quarterScopes(k)) {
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

  suggestedQuarterCount(): number {
    return this.kpis().reduce(
      (n, k) =>
        n +
        this.quarterScopes(k).reduce(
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
