import { computed, Directive, inject, input } from '@angular/core';
import { PlanKpi } from '../../../core/target-plan.models';
import { LegendItem } from '../adjust/adjust-sheet.component';
import { RowPickerOption } from './plan-row-picker.component';
import { GridCell, GridChange, GridRow } from './plan-grid.component';
import { PlanRows } from './plan-rows';
import { Scope, TargetPlanStore } from './target-plan.store';

export type PlanView = 'kpi' | 'dept';
export type PlanFilter = 'all' | 'open' | 'sug';

/** Id of the branch where a department id is expected. */
export const BRANCH = '__branch';
export const toScope = (id: string): Scope => (id === BRANCH ? null : id);

/** Row of a KPI of a department (or of the branch, listed like a department). */
export const childId = (kpi: PlanKpi, department: string) => `${kpi.kpiId}|${department}`;

/**
 * What the year, quarter and month steps share: one table of KPIs with their departments inside, or of departments
 * with their KPIs inside.
 */
@Directive()
export abstract class PlanStep extends PlanRows {
  protected override readonly store = inject(TargetPlanStore);

  readonly view = input<PlanView>('kpi');
  readonly query = input('');
  readonly filter = input<PlanFilter>('all');
  /** Picked KPI group and department; empty for all. */
  readonly group = input('');
  readonly unit = input('');
  readonly compareTwoYears = input(false);

  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;

  /** KPIs of the step, before the search and the filter. */
  protected abstract kpisOfStep(): PlanKpi[];
  /** The KPI still has an empty or unbalanced number, for one department or for any row. */
  protected abstract isOpen(kpi: PlanKpi, department?: string): boolean;
  protected abstract hasSuggested(kpi: PlanKpi, department?: string): boolean;
  /** Departments listed in the department view. */
  protected abstract scopeIds(): string[];
  protected abstract kpisOfScope(department: string): PlanKpi[];

  /** KPIs left by the search, the group and the department. */
  private readonly candidates = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    const ofUnit = this.unit() ? new Set(this.kpisOfScope(this.unit())) : null;
    return this.kpisOfStep().filter(
      (k) =>
        (!q ||
          this.matches(k, q) ||
          this.store.departmentsOf(k).some((d) => d.name.toLowerCase().includes(q))) &&
        this.inGroup(k) &&
        (!ofUnit || ofUnit.has(k)),
    );
  });

  /** KPIs left by every filter. */
  protected readonly shownKpis = computed(() => this.withStatus(this.filter()));

  /** How many KPIs each status leaves. */
  readonly facets = computed(() => ({
    total: this.kpisOfStep().length,
    all: this.candidates().length,
    open: this.withStatus('open').length,
    sug: this.withStatus('sug').length,
    shown: this.shownKpis().length,
  }));

  protected readonly summary = computed(() => {
    this.store.version();
    const kpis = this.kpisOfStep();
    return this.splitSummary(kpis.filter((k) => !this.isOpen(k)).length, kpis.length);
  });
  /** Colours of the table that need a word. */
  protected legend(): LegendItem[] {
    return [];
  }

  private withStatus(status: PlanFilter): PlanKpi[] {
    const unit = this.unit() || undefined;
    return this.candidates().filter(
      (k) =>
        (status !== 'open' || this.isOpen(k, unit)) &&
        (status !== 'sug' || this.hasSuggested(k, unit)),
    );
  }

  protected inGroup(kpi: PlanKpi): boolean {
    return !this.group() || kpi.groupName === this.group();
  }

  /** The department the buttons of a KPI act on: the picked row, else the only one the filter lists. */
  protected targetUnit(kpiId: string): string | null {
    return this.pickedUnit(kpiId) ?? (this.unit() || null);
  }

  /** The rows of a department are listed: no department is picked, or this one is. */
  protected listed(department: string | null): boolean {
    return !this.unit() || department === this.unit();
  }

  /** Departments left by every filter, with their KPIs of the picked group. */
  protected readonly scopes = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    return this.scopeIds()
      .filter((id) => this.listed(id))
      .map((id) => ({
        id,
        name: this.scopeName(id),
        kpis: this.kpisOfScope(id).filter((k) => this.inGroup(k)),
      }))
      .filter(
        (s) =>
          (!this.group() || s.kpis.length > 0) &&
          (!q || s.name.toLowerCase().includes(q) || s.kpis.some((k) => this.matches(k, q))) &&
          (this.filter() !== 'open' ||
            !s.kpis.length ||
            s.kpis.some((k) => this.isOpen(k, s.id))) &&
          (this.filter() !== 'sug' || s.kpis.some((k) => this.hasSuggested(k, s.id))),
      );
  });

  private matches(kpi: PlanKpi, q: string): boolean {
    return `${kpi.code} ${kpi.name}`.toLowerCase().includes(q);
  }

  // ---------------------------------------------------------------- rows

  protected kpiById(id: string): PlanKpi {
    return this.store.kpis().find((k) => k.kpiId === id)!;
  }

  protected kpiOf(row: GridRow): PlanKpi {
    return this.kpiById(row.id.split('|')[0]);
  }

  protected scopeOf(row: GridRow): Scope {
    return toScope(this.unitOf(row) ?? BRANCH);
  }

  /** The changes of rows still in the plan: an undo can name one that was taken out since. */
  protected ofPlan(changes: GridChange[]): GridChange[] {
    return changes.filter((c) =>
      this.store.inPlan(c.rowId.split('|')[0], this.scopeOf({ id: c.rowId })),
    );
  }

  protected scopeName(department: string): string {
    return department === BRANCH
      ? this.localization.targetPlan.branchOnly
      : this.store.departmentName(department);
  }

  expandAll(): void {
    this.open.set(
      new Set(
        this.view() === 'kpi'
          ? this.shownKpis().map((k) => k.kpiId)
          : this.scopes().map((s) => s.id),
      ),
    );
  }

  /** Opens the first KPI, or department, that still has something to fill. */
  openFirstPending(): void {
    this.openOnly(
      this.view() === 'kpi'
        ? this.kpisOfStep().find((k) => this.isOpen(k))?.kpiId
        : this.scopeIds().find((s) => this.kpisOfScope(s).some((k) => this.isOpen(k, s))),
    );
  }

  /** What a version adds: a KPI, departments of one, or a department. */
  protected tagOf(kpi: PlanKpi, department?: string): GridCell['tag'] {
    const t = this.localization.targetPlan.version.added;
    const newKpi = { text: t.newKpi, short: t.short };
    const isNew = this.store.isAdded(kpi, null);
    if (department && department !== BRANCH) {
      return this.store.isAdded(kpi, department)
        ? isNew && this.view() === 'dept'
          ? newKpi
          : isNew
            ? undefined
            : { text: t.newDepartment, short: t.short }
        : undefined;
    }
    const given = this.store.deptCells(kpi).filter((d) => this.store.isAdded(kpi, d.departmentId));
    return isNew
      ? newKpi
      : given.length
        ? {
            text: t.newDepartments.replace('{n}', `${given.length}`),
            short: t.shortDepartments.replace('{n}', `${given.length}`),
          }
        : undefined;
  }

  /** The KPI, or the department's part of it, can be taken out: the year is being set up, or this version adds it. */
  protected removable(kpi: PlanKpi, scope: Scope): boolean {
    return this.store.canShape() || (this.store.isDraft() && this.store.isAdded(kpi, scope));
  }

  protected addableDepartments(kpi: PlanKpi): RowPickerOption[] {
    const t = this.localization.targetPlan.rowPicker;
    const free = new Set(
      kpi.departments.filter((d) => d.eligible && d.deptYearId === null).map((d) => d.departmentId),
    );
    return this.store
      .departments()
      .filter((d) => free.has(d.id))
      .map((d) => ({
        id: d.id,
        label: d.name,
        sub: d.code,
        category: d.code.includes('PGD') ? t.deptCatPgd : t.deptCatOther,
      }));
  }

  protected addDepartments(kpi: PlanKpi, ids: string[]): void {
    this.store.setDepartments(ids.map((departmentId) => ({ kpiId: kpi.kpiId, departmentId })));
  }

  /** The buttons that change who has the KPI in a version: departments to add, or a KPI to take out again. */
  protected shapes(kpi: PlanKpi): boolean {
    return (
      this.store.isVersion() &&
      this.store.isDraft() &&
      (this.store.isAdded(kpi, null) || this.addableDepartments(kpi).length > 0)
    );
  }

  /** ✕ at the end of a row: takes the KPI out of the year, or away from a department. */
  protected removeCell(row: GridRow): GridCell {
    const t = this.localization.targetPlan;
    const kpi = this.kpiOf(row);
    const department = this.unitOf(row);
    if (department === undefined || department === BRANCH) {
      return {
        text: '',
        remove: this.removable(kpi, null) ? t.removeKpi.replace('{kpi}', kpi.code) : null,
      };
    }
    return {
      text: '',
      remove: this.removable(kpi, department)
        ? t.removeDepartmentKpi
            .replace('{kpi}', kpi.code)
            .replace('{name}', this.store.departmentName(department))
        : null,
    };
  }

  protected remove(row: GridRow): void {
    const kpi = this.kpiOf(row);
    const department = this.unitOf(row);
    if (department === undefined || department === BRANCH) {
      this.store.updateKpis([], [kpi.kpiId]);
    } else {
      this.store.removeDepartmentFromKpi(kpi.kpiId, department);
    }
  }
}
