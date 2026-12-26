import { computed, Directive, Signal } from '@angular/core';
import { PlanKpi } from '../../../core/target-plan.models';
import { GridCell, GridChange, GridColumn, GridParse, GridRow } from './plan-grid.component';
import { scopeRow, slotRow } from './plan-rows';
import { BRANCH, childId, PlanStep, toScope } from './plan-step';
import { Scope } from './target-plan.store';

/** A row that carries the shares of a KPI. */
const shareRow = (kpi: PlanKpi): GridRow => ({ id: `${kpi.kpiId}||share`, kind: 'note', level: 2 });

/**
 * What the quarter and the month step share: the KPIs that add up, split over periods for each department, with a
 * chart under the open KPI. The numbers of a KPI with departments are their totals (read only).
 */
@Directive()
export abstract class PlanPeriodStep extends PlanStep {
  protected abstract readonly columns: Signal<GridColumn[]>;
  protected abstract readonly cell: (row: GridRow, col: GridColumn) => GridCell;
  protected abstract readonly parse: (row: GridRow, col: GridColumn, text: string) => GridParse;
  protected abstract commit(changes: GridChange[]): void;

  /** The periods of a row are filled and add up. */
  protected abstract rowDone(kpi: PlanKpi, scope: Scope): boolean;
  protected abstract rowSuggested(kpi: PlanKpi, scope: Scope): boolean;
  protected abstract shareCell(row: GridRow, col: GridColumn): GridCell;

  protected abstract fill(kpi: PlanKpi): void;
  protected abstract clearCount(kpis: ReadonlySet<PlanKpi>, scope?: Scope): number;
  protected abstract clearLabel(count: number, name: string | null): string;
  protected abstract clear(kpis: ReadonlySet<PlanKpi>, scope?: Scope): void;

  protected abstract chartTitle(): string;
  protected abstract past(
    kpi: PlanKpi,
    scope: Scope,
    field: 'target' | 'actual',
  ): (number | null)[];
  protected abstract planned(kpi: PlanKpi, scope: Scope): (number | null)[];
  protected abstract plannedActual(kpi: PlanKpi, scope: Scope): (number | null)[];

  protected override kpisOfStep(): PlanKpi[] {
    return this.store.kpis().filter((k) => this.store.quarterScopes(k).length);
  }

  protected override isOpen(kpi: PlanKpi, department?: string): boolean {
    return department === undefined
      ? this.store.quarterScopes(kpi).some((s) => !this.rowDone(kpi, s))
      : !this.rowDone(kpi, toScope(department));
  }

  protected override hasSuggested(kpi: PlanKpi, department?: string): boolean {
    return department === undefined
      ? this.store.quarterScopes(kpi).some((s) => this.rowSuggested(kpi, s))
      : this.rowSuggested(kpi, toScope(department));
  }

  protected override scopeIds(): string[] {
    return [BRANCH, ...this.store.departments().map((d) => d.id)].filter(
      (id) => this.kpisOfScope(id).length,
    );
  }

  protected override kpisOfScope(department: string): PlanKpi[] {
    const scope = toScope(department);
    return this.store.kpis().filter((k) => this.store.quarterScopes(k).includes(scope));
  }

  // ---------------------------------------------------------------- rows

  protected readonly rows = computed<GridRow[]>(() => {
    const rows =
      this.view() === 'kpi'
        ? this.banded(this.shownKpis(), (k) => this.kpiRows(k))
        : this.scopes().flatMap((s) => this.departmentRows(s.id, s.kpis));
    return rows.length ? rows : [slotRow('empty')];
  });

  private kpiRows(kpi: PlanKpi): GridRow[] {
    const open = this.open().has(kpi.kpiId);
    const row: GridRow = { id: kpi.kpiId, level: 1, open };
    if (!open) {
      return [row];
    }
    const departments = this.store
      .quarterScopes(kpi)
      .filter((s) => s !== null)
      .filter((s) => this.listed(s))
      .map((s) => ({ id: childId(kpi, s), level: 2 as const }));
    return [
      row,
      ...departments,
      ...(kpi.year.value ? [shareRow(kpi)] : []),
      slotRow('chart', kpi.kpiId),
    ];
  }

  /** The KPIs of a department; each opens its own chart. */
  private departmentRows(department: string, kpis: PlanKpi[]): GridRow[] {
    return [
      scopeRow('department', department),
      ...(this.open().has(department)
        ? kpis.flatMap((k): GridRow[] => {
            const id = childId(k, department);
            const open = this.open().has(id);
            return [{ id, level: 2, open }, ...(open ? [slotRow('chart', id)] : [])];
          })
        : []),
    ];
  }

  /** The number of the row is the total of the departments. */
  protected isTotal(row: GridRow): boolean {
    return this.unitOf(row) === undefined && this.store.quarterScopes(this.kpiOf(row))[0] !== null;
  }

  // ---------------------------------------------------------------- department rows and charts

  protected doneIn(department: string): number {
    return this.kpisOfScope(department).filter((k) => this.rowDone(k, toScope(department))).length;
  }

  /** The "clear" button of a department. */
  protected departmentClear(department: string) {
    const kpis = new Set(this.kpisOfScope(department).filter((k) => this.inGroup(k)));
    const scope = toScope(department);
    const count = this.clearCount(kpis, scope);
    return { count, label: this.clearLabel(count, null), run: () => this.clear(kpis, scope) };
  }

  /** What the chart row `ref` (a KPI, or a KPI of a department) shows, with its buttons. */
  protected chartOf(ref: string) {
    const row = { id: ref };
    const kpi = this.kpiOf(row);
    const child = this.unitOf(row);
    const department = child ?? this.targetUnit(kpi.kpiId);
    const scope = department ? toScope(department) : null;
    const kpis = new Set([kpi]);
    const cleared = department ? scope : undefined;
    const count = this.clearCount(kpis, cleared);
    const picked = !child && department ? this.store.departmentName(department) : null;
    return {
      kpi,
      heading: this.chartHeading(
        this.chartTitle(),
        kpi,
        scope === null ? null : this.store.departmentName(scope),
        this.store.historyOf(kpi, scope),
      ),
      target: this.past(kpi, scope, 'target'),
      actual: this.past(kpi, scope, 'actual'),
      plan: this.planned(kpi, scope),
      planActual: this.plannedActual(kpi, scope),
      tick: (v: number) => this.store.format(v, kpi.unit),
      format: (v: number) => this.store.withUnit(v, kpi.unit),
      count,
      label: this.clearLabel(count, picked),
      clear: () => this.clear(kpis, cleared),
    };
  }

  // ---------------------------------------------------------------- columns and cells

  protected firstColumns(): GridColumn[] {
    const t = this.localization.targetPlan.col;
    return [
      {
        key: 'name',
        label: this.view() === 'kpi' ? t.kpiDept : t.deptKpi,
        width: 172,
        frozen: true,
      },
      { key: 'unit', label: t.unit, width: 88 },
    ];
  }

  protected lastColumns(): GridColumn[] {
    return [this.givenColumn(), { key: 'remove', label: '', width: 28 }];
  }

  /** What the periods of a row add up to; for a KPI with departments, how many of them are complete. */
  protected givenCell(
    row: GridRow,
    whole: number | null,
    parts: readonly (number | null)[],
  ): GridCell {
    if (whole === null) {
      return { text: '' };
    }
    const kpi = this.kpiOf(row);
    const sum = parts.reduce<number>((s, v) => s + (v ?? 0), 0);
    if (!this.isTotal(row)) {
      const done = this.rowDone(kpi, this.scopeOf(row));
      return { ...this.numberCell(sum, kpi), split: this.splitState(kpi, whole - sum, done) };
    }
    const scopes = this.store.quarterScopes(kpi);
    const missing = scopes.filter((s) => !this.rowDone(kpi, s)).length;
    const { departments } = this.localization.targetPlan.split;
    return {
      text: this.countText(departments, scopes.length - missing, scopes.length),
      split: this.splitState(kpi, whole - sum, !missing, missing),
    };
  }

  /** The columns that do not depend on the period. */
  protected commonCell(row: GridRow, col: GridColumn): GridCell {
    const kpi = this.kpiOf(row);
    const department = this.unitOf(row);
    switch (col.key) {
      case 'name':
        return this.view() === 'kpi' && department
          ? { text: this.store.departmentName(department) }
          : { text: kpi.code, sub: kpi.name };
      case 'unit':
        return { text: this.view() === 'kpi' && department ? '' : this.store.unitLabel(kpi.unit) };
      default:
        return this.removeCell(row);
    }
  }
}
