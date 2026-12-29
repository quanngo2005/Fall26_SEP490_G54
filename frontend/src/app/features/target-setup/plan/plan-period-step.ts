import { computed, Directive, Signal } from '@angular/core';
import { ActionIconName } from '../../../shared/ui';
import { PlanKpi } from '../../../core/target-plan.models';
import { isBalance, wholeOf } from './plan-engine';
import { GridCell, GridChange, GridColumn, GridParse, GridRow } from './plan-grid.component';
import { scopeRow, slotRow } from './plan-rows';
import { BRANCH, childId, PlanStep, toScope } from './plan-step';
import { Scope, VersionPeriod } from './target-plan.store';

export interface StepAction {
  readonly icon: ActionIconName;
  readonly label: string;
  readonly run: () => void;
}

/** A row that carries the shares of a KPI. */
const shareRow = (kpi: PlanKpi): GridRow => ({ id: `${kpi.kpiId}||share`, kind: 'note', level: 2 });

/**
 * What the quarter and the month step share: the split KPIs, over periods for each department, with a chart under the
 * open KPI (a balance has only its buttons). The numbers of a KPI with departments are their totals (read only).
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

  /** The number of the row its periods have to make. */
  protected abstract wholeOfRow(row: GridRow): number | null;
  /** "3/4 quý" */
  protected abstract readonly partsText: Signal<string>;
  /** What the link icon of a balance means. */
  protected abstract readonly linkText: Signal<string>;
  /** The buttons of an open balance, for the rows `match` picks. */
  protected abstract balanceActions(kpi: PlanKpi, match: (scope: Scope) => boolean): StepAction[];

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

  /** The table has a balance: its link icon needs a word. */
  protected readonly hasLinks = computed(() => this.kpisOfStep().some(isBalance));

  /** Under an open row: its chart, or the buttons of a balance. */
  private readonly detail = (kpi: PlanKpi, id: string): GridRow[] =>
    !isBalance(kpi)
      ? [slotRow('chart', id)]
      : this.actionsOf(id).length
        ? [slotRow('actions', id)]
        : [];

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
      ...(kpi.year.value && !isBalance(kpi) ? [shareRow(kpi)] : []),
      ...this.detail(kpi, kpi.kpiId),
      ...(this.shapes(kpi) ? [slotRow('shape', kpi.kpiId)] : []),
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
            return [{ id, level: 2, open }, ...(open ? this.detail(k, id) : [])];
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

  /** The buttons under the balance `ref` (a KPI, or a KPI of a department). */
  protected actionsOf(ref: string): StepAction[] {
    if (!this.store.isDraft()) {
      return [];
    }
    const row = { id: ref };
    const own = this.unitOf(row);
    // a version goes back to the numbers in effect for the whole KPI
    const picked = own || this.store.isVersion() ? null : this.targetUnit(this.kpiOf(row).kpiId);
    const department = own ?? picked;
    return this.balanceActions(
      this.kpiOf(row),
      (scope) => department === null || scope === toScope(department),
    ).map((action) =>
      picked && action.icon === 'delete'
        ? { ...action, label: `${action.label} · ${this.store.departmentName(picked)}` }
        : action,
    );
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

  /** The cell of the last period; the one of a balance shows how it stands to the number it makes. */
  protected lastPeriodCell(row: GridRow, cell: GridCell): GridCell {
    return isBalance(this.kpiOf(row)) && !this.isTotal(row)
      ? this.linkedCell(cell, this.wholeOfRow(row), this.linkText())
      : cell;
  }

  /** The number over the periods; in a version, after the one it replaces. */
  protected wholeCell(row: GridRow, type: VersionPeriod, index: number): GridCell {
    const kpi = this.kpiOf(row);
    const was = this.store.replaced(kpi, this.scopeOf(row), type, index);
    return {
      ...this.numberCell(this.wholeOfRow(row), kpi),
      strong: this.unitOf(row) === undefined || was !== null,
      ...(was === null
        ? {}
        : { was: this.store.format(was, kpi.unit), linked: isBalance(kpi) && type === 'YEAR' }),
    };
  }

  /**
   * What the periods of a row add up to (how many a balance has); for a KPI with departments, how many of them are
   * complete.
   */
  protected givenCell(row: GridRow, parts: readonly (number | null)[]): GridCell {
    const whole = this.wholeOfRow(row);
    const kpi = this.kpiOf(row);
    const made = wholeOf(kpi, parts);
    const left = whole === null || made === null ? null : whole - made;
    if (!this.isTotal(row)) {
      if (whole === null) {
        return { text: '' };
      }
      const done = this.rowDone(kpi, this.scopeOf(row));
      const first = this.startOf(kpi, this.scopeOf(row));
      return isBalance(kpi) || first !== null
        ? this.partsCell(kpi, this.partsText(), parts.slice(first ?? 0), whole, done)
        : { ...this.numberCell(made, kpi), split: this.splitState(kpi, left, done) };
    }
    // a KPI just added has no year before its first quarter is typed
    if (whole === null && this.startOf(kpi, null) === null) {
      return { text: '' };
    }
    const scopes = this.store.quarterScopes(kpi);
    const missing = scopes.filter((s) => !this.rowDone(kpi, s)).length;
    const { departments } = this.localization.targetPlan.split;
    return {
      text: this.countText(departments, scopes.length - missing, scopes.length),
      split: this.splitState(kpi, left, !missing, missing),
    };
  }

  /**
   * The first period (from 0) of a KPI given during the year, whose periods are counted: together they always make its
   * year. Null for one that has the whole year.
   */
  protected abstract startOf(kpi: PlanKpi, scope: Scope): number | null;

  /** The columns that do not depend on the period. */
  protected commonCell(row: GridRow, col: GridColumn): GridCell {
    const kpi = this.kpiOf(row);
    const department = this.unitOf(row);
    switch (col.key) {
      case 'name':
        return this.view() === 'kpi' && department
          ? { text: this.store.departmentName(department), tag: this.tagOf(kpi, department) }
          : { text: kpi.code, sub: kpi.name, tag: this.tagOf(kpi, department) };
      case 'unit':
        return { text: this.view() === 'kpi' && department ? '' : this.store.unitLabel(kpi.unit) };
      default:
        return this.removeCell(row);
    }
  }
}
