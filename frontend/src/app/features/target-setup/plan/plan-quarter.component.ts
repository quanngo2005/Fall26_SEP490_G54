import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanKpi, PlanQuarterInput, PlanValueSource } from '../../../core/target-plan.models';
import { PlanQuarterChartComponent } from './plan-charts.component';
import { PlanQuarterSummaryComponent } from './plan-quarter-summary.component';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridNotice,
  GridParse,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';
import { pctOf } from './plan-number';
import { PlanFilter, PlanView } from './plan-year.component';
import { QuarterMatch, Scope, TargetPlanStore } from './target-plan.store';

interface QuarterGrid {
  columns: GridColumn[];
  rows: () => GridRow[];
  cell: (row: GridRow, col: GridColumn) => GridCell;
  parse: (row: GridRow, col: GridColumn, text: string) => GridParse;
  address: (row: GridRow, col: GridColumn) => string;
  commit: (changes: GridChange[]) => void;
}

/** Rows a "clear suggestions" button of a card applies to, with its label and how many cells it clears. */
interface ClearTarget {
  match: QuarterMatch;
  count: number;
  label: string;
}

const BRANCH = '__branch';
const toScope = (id: string): Scope => (id === BRANCH ? null : id);

/**
 * Step 2 of the year plan: quarters of the SUM KPIs, one card per KPI (its departments inside) or one card per
 * department (its KPIs inside). The branch quarters of a KPI with departments are their totals (read only).
 * Average / ratio KPIs need no split: every quarter keeps the year value.
 */
@Component({
  selector: 'app-plan-quarter',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlanGridComponent, PlanQuarterChartComponent, PlanQuarterSummaryComponent],
  templateUrl: './plan-quarter.component.html',
  styleUrls: ['./plan-cards.scss'],
})
export class PlanQuarterComponent extends LocalizedComponent {
  protected readonly store = inject(TargetPlanStore);

  readonly view = input<PlanView>('kpi');
  readonly query = input('');
  readonly filter = input<PlanFilter>('all');
  readonly compareTwoYears = input(false);
  readonly notify = output<GridNotice>();

  protected readonly openKpis = signal<ReadonlySet<string>>(new Set());
  protected readonly openScopes = signal<ReadonlySet<string>>(new Set());
  /** Row shown in the chart of each card. */
  protected readonly chartRow = signal<Record<string, string>>({});
  private readonly grids = new Map<string, QuarterGrid>();

  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;

  /** SUM KPIs that are split by quarter, after the filters. */
  protected readonly kpiGroups = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    const groups: { name: string; kpis: PlanKpi[] }[] = [];
    for (const k of this.store.kpis().filter((x) => this.store.quarterScopes(x).length)) {
      const deptHit = this.store
        .deptCells(k)
        .some((d) => this.store.departmentName(d.departmentId).toLowerCase().includes(q));
      if (q && !`${k.code} ${k.name}`.toLowerCase().includes(q) && !deptHit) {
        continue;
      }
      if (this.filter() === 'open' && !this.store.openQuarterScopes(k).length) {
        continue;
      }
      if (
        this.filter() === 'sug' &&
        !this.store
          .quarterScopes(k)
          .some((s) => this.store.quartersOf(k, s).some((v) => v.source === 'SUGGESTED'))
      ) {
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

  /** Average / ratio KPIs: shown as a count, their quarters follow the year value. */
  protected readonly fixedCount = computed(
    () =>
      this.store
        .kpis()
        .filter((k) => !this.store.isSum(k) && k.aggregationType !== 'NO_AGGREGATION').length,
  );

  protected readonly scopes = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    return [
      { id: BRANCH, name: this.localization.targetPlan.branchOnly },
      ...this.store.departments().map((d) => ({ id: d.id, name: d.name })),
    ]
      .map((s) => ({ ...s, kpis: this.kpisOfScope(s.id) }))
      .filter((s) => s.kpis.length > 0)
      .filter(
        (s) =>
          !q ||
          s.name.toLowerCase().includes(q) ||
          s.kpis.some((k) => `${k.code} ${k.name}`.toLowerCase().includes(q)),
      )
      .filter((s) => this.filter() !== 'open' || this.openInScope(s.id) > 0);
  });

  private kpisOfScope(scope: string): PlanKpi[] {
    const s = toScope(scope);
    return this.store.kpis().filter((k) => this.store.quarterScopes(k).includes(s));
  }

  protected openInScope(scope: string): number {
    return this.kpisOfScope(scope).filter((k) => !this.store.quarterDone(k, toScope(scope))).length;
  }

  protected toggleKpi(id: string): void {
    this.openKpis.update((s) => toggled(s, id));
  }

  protected toggleScope(id: string): void {
    this.openScopes.update((s) => toggled(s, id));
  }

  expandAll(): void {
    if (this.view() === 'kpi') {
      this.openKpis.set(new Set(this.kpiGroups().flatMap((g) => g.kpis.map((k) => k.kpiId))));
    } else {
      this.openScopes.set(new Set(this.scopes().map((s) => s.id)));
    }
  }

  collapseAll(): void {
    this.openKpis.set(new Set());
    this.openScopes.set(new Set());
  }

  openFirstPending(): void {
    const kpi = this.store.kpis().find((k) => this.store.openQuarterScopes(k).length);
    if (kpi) {
      this.openKpis.set(new Set([kpi.kpiId]));
    }
    const scope = this.scopes().find((s) => this.openInScope(s.id) > 0);
    if (scope) {
      this.openScopes.set(new Set([scope.id]));
    }
  }

  protected fillKpi(kpi: PlanKpi): void {
    const n = this.store.fillEmptyQuarters(kpi);
    this.notify.emit({
      kind: 'ok',
      text: n
        ? this.localization.targetPlan.filled.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToFill,
    });
  }

  /** Row picked in a card's grid, or null when none (or the total row) is picked. */
  private pickedRow(cardKey: string): string | null {
    const id = this.chartRow()[cardKey];
    return id === undefined || id.startsWith('total:') || id.startsWith('band:') ? null : id;
  }

  /** Suggestions of a KPI card: the picked department row only, else the whole KPI. */
  protected kpiClear(kpi: PlanKpi): ClearTarget {
    const t = this.localization.targetPlan;
    const dept = this.pickedRow(kpi.kpiId);
    const match: QuarterMatch = (k, s) => k.kpiId === kpi.kpiId && (dept === null || s === dept);
    return {
      match,
      count: this.store.suggestedQuarterCount(match),
      label:
        dept === null
          ? t.clearKpiQuarters
          : t.clearScopeQuarters.replace('{name}', this.store.departmentName(dept)),
    };
  }

  /** Suggestions of a department card: the picked KPI row only, else every KPI of the department. */
  protected scopeClear(scopeId: string, name: string): ClearTarget {
    const scope = toScope(scopeId);
    const kpi = this.store.kpis().find((k) => k.kpiId === this.pickedRow(scopeId));
    const match: QuarterMatch = (k, s) => s === scope && (!kpi || k.kpiId === kpi.kpiId);
    return {
      match,
      count: this.store.suggestedQuarterCount(match),
      label: this.localization.targetPlan.clearScopeQuarters.replace(
        '{name}',
        kpi ? `${kpi.code} · ${name}` : name,
      ),
    };
  }

  protected clear(target: ClearTarget): void {
    const n = target.count;
    this.store.clearSuggestedQuarters(target.match);
    this.notify.emit({
      kind: 'ok',
      text: n
        ? this.localization.targetPlan.cleared.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToClear,
    });
  }

  protected branchStatus(kpi: PlanKpi): { text: string; tone: string } {
    const t = this.localization.targetPlan.status;
    const open = this.store.openQuarterScopes(kpi).length;
    return open
      ? { text: t.rowsLeft.replace('{n}', `${open}`), tone: 'warn' }
      : { text: t.match, tone: 'ok' };
  }

  protected doneScopes(kpi: PlanKpi): number {
    return this.store.quarterScopes(kpi).length - this.store.openQuarterScopes(kpi).length;
  }

  // ---------------------------------------------------------------- chart

  protected chartScope(cardKey: string, fallback: Scope): Scope {
    const id = this.chartRow()[cardKey];
    return id === undefined ? fallback : id.startsWith('total:') ? null : toScope(id);
  }

  protected chartKpi(cardKey: string, fallback: PlanKpi): PlanKpi {
    const id = this.chartRow()[cardKey];
    return (id && this.store.kpis().find((k) => k.kpiId === id)) || fallback;
  }

  /** Keyboard move: the chart and the card's clear button follow the row. */
  protected pick(cardKey: string, row: GridRow): void {
    this.chartRow.update((m) => ({ ...m, [cardKey]: row.id }));
  }

  /** Click: picks the row, or unpicks it when it is already picked (the button clears the whole card again). */
  protected togglePick(cardKey: string, row: GridRow): void {
    this.chartRow.update((m) => {
      const { [cardKey]: current, ...rest } = m;
      return current === row.id ? rest : { ...rest, [cardKey]: row.id };
    });
  }

  protected pickedId(cardKey: string): string | null {
    return this.chartRow()[cardKey] ?? null;
  }

  /** Quarter targets or actuals of the two previous years, oldest first (8 values). */
  protected pastSeries(
    kpi: PlanKpi,
    scope: Scope,
    field: 'actualQuarters' | 'targetQuarters',
  ): (number | null)[] {
    const history = this.store.historyOf(kpi, scope);
    return [this.prevYear() - 1, this.prevYear()].flatMap(
      (y) => history.find((h) => h.year === y)?.[field] ?? [null, null, null, null],
    );
  }

  protected planSeries(kpi: PlanKpi, scope: Scope): (number | null)[] {
    return this.store.quartersOf(kpi, scope).map((v) => v.value);
  }

  /** Actual quarters achieved so far in the current plan year (4 values). */
  protected planActualSeries(kpi: PlanKpi, scope: Scope): (number | null)[] {
    const actuals = this.store.progressOf(kpi, scope)?.actualQuarters ?? [];
    return [0, 1, 2, 3].map((i) => actuals[i] ?? null);
  }

  protected chartHeading(kpi: PlanKpi, scope: Scope): string {
    const t = this.localization.targetPlan.chart;
    const scopeName = scope === null ? t.branch : this.store.departmentName(scope);
    return `${t.heading.replace('{scope}', scopeName)} (${this.store.unitLabel(kpi.unit)})`;
  }

  protected ticker(kpi: PlanKpi): (v: number) => string {
    return (v) => this.store.format(v, kpi.unit);
  }

  protected formatter(kpi: PlanKpi): (v: number) => string {
    return (v) => `${this.store.format(v, kpi.unit)} ${this.store.unitLabel(kpi.unit)}`;
  }

  // ---------------------------------------------------------------- grids

  protected kpiGrid(kpiId: string): QuarterGrid {
    return this.cached(`k:${kpiId}:${this.compareTwoYears()}`, () => {
      const kpi = () => this.store.kpis().find((k) => k.kpiId === kpiId)!;
      const rows = (): GridRow[] => {
        const k = kpi();
        const scopes = this.store.quarterScopes(k);
        // a KPI split by department shows the branch totals at the bottom (unified with DM)
        return [
          ...scopes.map((s) => ({ id: s ?? BRANCH })),
          ...(scopes[0] === null ? [] : [{ id: `total:${BRANCH}`, kind: 'first' as const }]),
        ];
      };
      return this.buildGrid(
        { key: 'scope', label: this.localization.targetPlan.col.scope, width: 200, frozen: true },
        rows,
        () => kpi(),
        (row) => (row.id.startsWith('total:') ? null : toScope(row.id)),
        (row) => row.id.startsWith('total:'),
        (row) =>
          row.id.startsWith('total:')
            ? this.localization.targetPlan.branchTotal
            : row.id === BRANCH
              ? this.localization.targetPlan.branch
              : this.store.departmentName(row.id),
        (row) =>
          `${kpi().code} › ${row.id === BRANCH ? this.localization.targetPlan.branch : this.store.departmentName(row.id)}`,
      );
    });
  }

  protected scopeGrid(scope: string): QuarterGrid {
    return this.cached(`s:${scope}:${this.compareTwoYears()}`, () => {
      const kpi = (row: GridRow) => this.store.kpis().find((k) => k.kpiId === row.id)!;
      const rows = (): GridRow[] => {
        const out: GridRow[] = [];
        let group = '';
        for (const k of this.kpisOfScope(scope)) {
          if (k.groupName !== group) {
            group = k.groupName;
            out.push({ id: `band:${group}`, band: group });
          }
          out.push({ id: k.kpiId });
        }
        return out;
      };
      return this.buildGrid(
        { key: 'scope', label: this.localization.targetPlan.col.kpi, width: 240, frozen: true },
        rows,
        kpi,
        () => toScope(scope),
        () => false,
        (row) => kpi(row).code,
        (row) =>
          `${scope === BRANCH ? this.localization.targetPlan.branch : this.store.departmentName(scope)} › ${kpi(row).code}`,
      );
    });
  }

  private cached(key: string, build: () => QuarterGrid): QuarterGrid {
    key += `:${this.i18n.currentLanguage()}`;
    let grid = this.grids.get(key);
    if (!grid) {
      grid = build();
      this.grids.set(key, grid);
    }
    return grid;
  }

  private buildGrid(
    first: GridColumn,
    rows: () => GridRow[],
    kpiOf: (row: GridRow) => PlanKpi,
    scopeOf: (row: GridRow) => Scope,
    isTotal: (row: GridRow) => boolean,
    labelOf: (row: GridRow) => string,
    address: (row: GridRow) => string,
  ): QuarterGrid {
    const t = this.localization.targetPlan.col;
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    const quarters = (k: PlanKpi, row: GridRow) =>
      isTotal(row) ? k.quarters : this.store.quartersOf(k, scopeOf(row));
    const yearOf = (k: PlanKpi, row: GridRow) =>
      isTotal(row) ? k.year.value : this.store.yearOf(k, scopeOf(row));
    const columns: GridColumn[] = [
      first,
      ...years.flatMap((y) =>
        [0, 1, 2, 3].map((i) => ({
          key: `a:${y}:${i}`,
          label: t.actualQuarter.replace('{q}', `${i + 1}`).replace('{yy}', `${y % 100}`),
          width: 92,
          numeric: true,
        })),
      ),
      { key: 'year', label: t.plan.replace('{year}', `${this.year()}`), width: 112, numeric: true },
      ...[0, 1, 2, 3].map((i) => ({
        key: `q:${i}`,
        label: t.quarter.replace('{q}', `${i + 1}`).replace('{yy}', `${this.year() % 100}`),
        width: 108,
        numeric: true,
        editable: true,
      })),
      { key: 'total', label: t.quarterTotal, width: 100, numeric: true },
      { key: 'diff', label: t.gap, width: 92, numeric: true },
    ];
    return {
      columns,
      rows,
      cell: (row, col) => {
        const k = kpiOf(row);
        const values = quarters(k, row);
        const year = yearOf(k, row);
        const total = values.every((v) => v.value !== null)
          ? values.reduce((s, v) => s + (v.value ?? 0), 0)
          : null;
        if (col.key === 'scope') {
          const done = isTotal(row) || this.store.quarterDone(k, scopeOf(row));
          return {
            text: labelOf(row),
            sub: isTotal(row) ? this.localization.targetPlan.readOnlyTotal : '',
            missing: !done,
          };
        }
        if (col.key === 'year') {
          return {
            text: year === null ? '—' : this.store.format(year, k.unit),
            value: year,
            unit: k.unit,
            tone: 'ro',
          };
        }
        if (col.key === 'total') {
          return {
            text: total === null ? '' : this.store.format(total, k.unit),
            value: total,
            unit: k.unit,
            tone: 'ro',
          };
        }
        if (col.key === 'diff') {
          const gap = total === null || year === null ? null : total - year;
          return {
            text:
              gap === null
                ? ''
                : gap === 0
                  ? '0'
                  : `${gap > 0 ? '+' : '−'}${this.store.format(Math.abs(gap), k.unit)}`,
            tone: 'ro',
            badge:
              gap !== null && gap !== 0
                ? {
                    text: `${gap > 0 ? '+' : '−'}${this.store.format(Math.abs(gap), k.unit)}`,
                    tone: 'err',
                  }
                : null,
          };
        }
        const [kind, a, b] = col.key.split(':');
        if (kind === 'a') {
          const h = this.store
            .historyOf(k, isTotal(row) ? null : scopeOf(row))
            .find((x) => x.year === Number(a));
          const v = h?.actualQuarters[Number(b)] ?? null;
          return {
            text: v === null ? '—' : this.store.format(v, k.unit),
            value: v,
            unit: k.unit,
            tone: 'ro',
          };
        }
        const i = Number(a);
        const locked = this.store.isQuarterLocked(i + 1);
        const v = values[i]?.value ?? null;
        const prev =
          this.store
            .historyOf(k, isTotal(row) ? null : scopeOf(row))
            .find((x) => x.year === this.prevYear())?.actualQuarters[i] ?? null;
        const p = pctOf(v, prev);
        const editable = !isTotal(row) && year !== null && this.store.isDraft() && !locked;
        const formatted = this.store.format(v, k.unit);
        const cell: GridCell = {
          text: formatted,
          edit: editable,
          locked,
          value: v,
          unit: k.unit,
          tone: !editable
            ? 'ro'
            : v === null
              ? 'empty'
              : values[i].source === 'SUGGESTED'
                ? 'sug'
                : values[i].source === 'IMPORTED'
                  ? 'imp'
                  : 'user',
          delta:
            p === null || v === null
              ? null
              : {
                  text: `${p >= 0 ? '+' : ''}${Math.round(p)}%`,
                  good: k.direction === 'LOWER_BETTER' ? p <= 0 : p >= 0,
                },
        };
        return this.store.versionCell(
          cell,
          k,
          isTotal(row) ? null : scopeOf(row),
          'QUARTER',
          i + 1,
        );
      },
      parse: (row, _col, text) => {
        const k = kpiOf(row);
        return this.store.read(text, k, scopeOf(row), { NAM: yearOf(k, row) });
      },
      address,
      commit: (changes) => {
        const quarterChanges = changes.filter((c) => c.colKey.startsWith('q:'));

        if (quarterChanges.length) {
          const byRow = new Map<string, GridChange[]>();
          for (const c of quarterChanges) {
            byRow.set(c.rowId, [...(byRow.get(c.rowId) ?? []), c]);
          }
          const inputs: PlanQuarterInput[] = [];
          for (const [rowId, list] of byRow) {
            const row = { id: rowId };
            const k = kpiOf(row);
            const scope = scopeOf(row);
            const current = quarters(k, row);
            const next = current.map((v) => v.value);
            const sources = current.map((v) => v.source) as (PlanValueSource | null)[];
            for (const c of list) {
              const i = Number(c.colKey.split(':')[1]);
              next[i] = c.value;
              sources[i] = c.value === null ? null : 'USER';
            }
            inputs.push({ kpiId: k.kpiId, departmentId: scope, quarters: next, sources });
          }
          this.store.saveQuarters(inputs);
        }
      },
    };
  }

  protected readonly branchKey = BRANCH;
}

function toggled(set: ReadonlySet<string>, id: string): ReadonlySet<string> {
  const next = new Set(set);
  if (next.has(id)) {
    next.delete(id);
  } else {
    next.add(id);
  }
  return next;
}
