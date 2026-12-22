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
import { PlanKpi, PlanMonthInput } from '../../../core/target-plan.models';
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

interface MonthGrid {
  columns: GridColumn[];
  rows: () => GridRow[];
  cell: (row: GridRow, col: GridColumn) => GridCell;
  parse: (row: GridRow, col: GridColumn, text: string) => GridParse;
  address: (row: GridRow, col: GridColumn) => string;
  commit: (changes: GridChange[]) => void;
}

/** Rows a "clear months" button of a card applies to, with its label and how many quarters it clears. */
interface ClearTarget {
  match: QuarterMatch;
  count: number;
  label: string;
}

const BRANCH = '__branch';
const toScope = (id: string): Scope => (id === BRANCH ? null : id);
const QUARTERS = [0, 1, 2, 3];
const sum = (values: (number | null)[]) => values.reduce<number>((s, v) => s + (v ?? 0), 0);

/**
 * Step 3 of the year plan: the 12 months of the SUM KPIs, laid out like the quarter step. One card per KPI (its
 * departments inside) or per department (its KPIs inside); the grid shows each quarter followed by its 3 months
 * (a quarter header folds its months). The 3 months of a quarter are saved once they add up to the quarter; locked
 * months keep their number. Average / ratio KPIs need no split: every month keeps the quarter value.
 */
@Component({
  selector: 'app-plan-month',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlanGridComponent, PlanQuarterChartComponent, PlanQuarterSummaryComponent],
  templateUrl: './plan-month.component.html',
  styleUrls: ['./plan-cards.scss', './plan-month.component.scss'],
})
export class PlanMonthComponent extends LocalizedComponent {
  protected readonly store = inject(TargetPlanStore);

  readonly view = input<PlanView>('kpi');
  readonly query = input('');
  readonly filter = input<PlanFilter>('all');
  readonly compareTwoYears = input(false);
  readonly notify = output<GridNotice>();

  protected readonly openKpis = signal<ReadonlySet<string>>(new Set());
  protected readonly openScopes = signal<ReadonlySet<string>>(new Set());
  /** Selected quarter (0-3) whose 3 months are shown in the table. */
  protected readonly selectedQuarter = signal(0);
  /** Months typed in a quarter that does not add up yet (`kpiId:scope:quarter`): kept on screen, not saved. */
  private readonly drafts = signal<Record<string, (number | null)[]>>({});
  protected readonly draftVersion = signal(0);
  /** Row shown in the chart of each card. */
  protected readonly chartRow = signal<Record<string, string>>({});
  private readonly grids = new Map<string, MonthGrid>();

  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;
  protected readonly branchKey = BRANCH;

  protected readonly quarterTabs = computed(() => {
    this.store.version();
    this.draftVersion();
    const kpis = this.store.kpis().filter((k) => this.store.quarterScopes(k).length);
    return QUARTERS.map((q) => {
      let missing = 0;
      let total = 0;
      for (const k of kpis) {
        for (const s of this.store.quarterScopes(k)) {
          total++;
          if (!this.store.monthQuarterEntered(k, s, q)) {
            missing++;
          }
        }
      }
      const mStart = q * 3 + 1;
      const locked =
        this.store.isQuarterLocked(q + 1) ||
        [0, 1, 2].every((m) => this.store.isMonthLocked(mStart + m));
      return { q, label: q + 1, mStart, mEnd: mStart + 2, missing, total, locked };
    });
  });

  protected readonly hasLockedInQuarter = computed(() => {
    const start = this.selectedQuarter() * 3 + 1;
    return [0, 1, 2].some((i) => this.store.isMonthLocked(start + i));
  });

  /** SUM KPIs split by month, after the filters. */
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
      if (this.filter() === 'open' && !this.store.unenteredMonthScopes(k).length) {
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

  /** Average / ratio KPIs: shown as a count, their months follow the quarter value. */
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
    return this.kpisOfScope(scope).filter((k) => !this.store.monthRowEntered(k, toScope(scope)))
      .length;
  }

  protected doneScopes(kpi: PlanKpi): number {
    return this.store.quarterScopes(kpi).length - this.store.unenteredMonthScopes(kpi).length;
  }

  protected status(kpi: PlanKpi): { text: string; tone: string } {
    const t = this.localization.targetPlan.status;
    const open = this.store.unenteredMonthScopes(kpi).length;
    return open
      ? { text: t.rowsLeft.replace('{n}', `${open}`), tone: 'warn' }
      : { text: t.match, tone: 'ok' };
  }

  protected toggleKpi(id: string): void {
    this.openKpis.update((s) => toggled(s, id));
  }

  protected toggleScope(id: string): void {
    this.openScopes.update((s) => toggled(s, id));
  }

  protected selectQuarter(q: number): void {
    this.selectedQuarter.set(q);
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
    const kpi = this.store.kpis().find((k) => this.store.unenteredMonthScopes(k).length);
    if (kpi) {
      this.openKpis.set(new Set([kpi.kpiId]));
    }
    const scope = this.scopes().find((s) => this.openInScope(s.id) > 0);
    if (scope) {
      this.openScopes.set(new Set([scope.id]));
    }
  }

  // ---------------------------------------------------------------- months on screen

  private draftKey(kpiId: string, scope: Scope, q: number): string {
    return `${kpiId}:${scope ?? BRANCH}:${q}`;
  }

  /**
   * The 3 months of a quarter: the typed draft when there is one (locked months keep their number). For a published
   * plan / version whose quarters have targets but no legacy month rows in DB (e.g. 2026), derives 3 months summing
   * to the quarter target so the cells never render blank.
   */
  private monthsOf(k: PlanKpi, scope: Scope, q: number): (number | null)[] {
    const saved = this.store
      .monthsOf(k, scope)
      .slice(q * 3, q * 3 + 3)
      .map((v) => v.value);
    let server = [0, 1, 2].map((m) => saved[m] ?? null);
    if (!this.store.canShape() && server.every((v) => v === null)) {
      const qVal = this.store.quartersOf(k, scope)[q]?.value ?? null;
      if (qVal !== null) {
        if (!this.store.isSum(k)) {
          server = [qVal, qVal, qVal];
        } else {
          const base = Math.round((qVal / 3) * 100) / 100;
          const last = Math.round((qVal - base * 2) * 100) / 100;
          server = [base, base, last];
        }
      }
    }
    const draft = this.drafts()[this.draftKey(k.kpiId, scope, q)];
    return draft
      ? server.map((v, m) => (this.store.isMonthLocked(q * 3 + m + 1) ? v : draft[m]))
      : server;
  }

  /** Months of a row; the total row adds the departments up. */
  private rowMonths(k: PlanKpi, scope: Scope, total: boolean, q: number): (number | null)[] {
    if (!total) {
      return this.monthsOf(k, scope, q);
    }
    const scopes = this.store.quarterScopes(k);
    return [0, 1, 2].map((m) => {
      const values = scopes.map((s) => this.monthsOf(k, s, q)[m]).filter((v) => v !== null);
      return values.length ? sum(values) : null;
    });
  }

  // ---------------------------------------------------------------- card buttons

  protected fillKpi(kpi: PlanKpi): void {
    const n = this.store.fillEmptyMonths(kpi);
    this.drafts.set({});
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

  /** Months of a KPI card: the picked department row only, else the whole KPI. */
  protected kpiClear(kpi: PlanKpi): ClearTarget {
    const t = this.localization.targetPlan.monthStep;
    const picked = this.pickedRow(kpi.kpiId);
    const dept = picked === null ? undefined : toScope(picked);
    const match: QuarterMatch = (k, s) =>
      k.kpiId === kpi.kpiId && (dept === undefined || s === dept);
    return {
      match,
      count: this.store.monthClearCount(match),
      label:
        dept === undefined
          ? t.clearKpi
          : t.clearScope.replace(
              '{name}',
              dept === null ? this.localization.targetPlan.branch : this.store.departmentName(dept),
            ),
    };
  }

  /** Months of a department card: the picked KPI row only, else every KPI of the department. */
  protected scopeClear(scopeId: string, name: string): ClearTarget {
    const scope = toScope(scopeId);
    const kpi = this.store.kpis().find((k) => k.kpiId === this.pickedRow(scopeId));
    const match: QuarterMatch = (k, s) => s === scope && (!kpi || k.kpiId === kpi.kpiId);
    return {
      match,
      count: this.store.monthClearCount(match),
      label: this.localization.targetPlan.monthStep.clearScope.replace(
        '{name}',
        kpi ? `${kpi.code} · ${name}` : name,
      ),
    };
  }

  protected clear(target: ClearTarget): void {
    const n = this.store.clearMonths(target.match);
    this.drafts.set({});
    this.notify.emit({
      kind: 'ok',
      text: n
        ? this.localization.targetPlan.monthStep.cleared.replace('{n}', `${n * 3}`)
        : this.localization.targetPlan.nothingToClear,
    });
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

  protected pick(cardKey: string, row: GridRow): void {
    this.chartRow.update((m) => ({ ...m, [cardKey]: row.id }));
  }

  protected togglePick(cardKey: string, row: GridRow): void {
    this.chartRow.update((m) => {
      const { [cardKey]: current, ...rest } = m;
      return current === row.id ? rest : { ...rest, [cardKey]: row.id };
    });
  }

  protected pickedId(cardKey: string): string | null {
    return this.chartRow()[cardKey] ?? null;
  }

  /** Month target of a past year: uses real month targets, falling back to quarterTarget/3 for legacy quarter-only years. */
  private pastMonthTarget(
    kpi: PlanKpi,
    scope: Scope,
    year: number,
    monthIndex: number,
  ): { value: number | null; estimated: boolean } {
    const h = this.store.historyOf(kpi, scope).find((x) => x.year === year);
    const exact = h?.targetMonths?.[monthIndex] ?? null;
    if (exact !== null) {
      return { value: exact, estimated: false };
    }
    const q = Math.floor(monthIndex / 3);
    const qTarget = h?.targetQuarters?.[q] ?? null;
    if (qTarget === null) {
      return { value: null, estimated: false };
    }
    const qMonths = h?.targetMonths?.slice(q * 3, q * 3 + 3) ?? [];
    if (qMonths.some((v) => v !== null)) {
      return { value: null, estimated: false };
    }
    return {
      value: this.store.isSum(kpi) ? Math.round((qTarget / 3) * 100) / 100 : qTarget,
      estimated: true,
    };
  }

  /** Month targets or actuals of the two previous years, oldest first (24 values). */
  protected pastSeries(
    kpi: PlanKpi,
    scope: Scope,
    field: 'actualMonths' | 'targetMonths',
  ): (number | null)[] {
    const history = this.store.historyOf(kpi, scope);
    return [this.prevYear() - 1, this.prevYear()].flatMap((y) => {
      if (field === 'targetMonths') {
        return Array.from({ length: 12 }, (_, i) => this.pastMonthTarget(kpi, scope, y, i).value);
      }
      const values = history.find((h) => h.year === y)?.actualMonths ?? [];
      return Array.from({ length: 12 }, (_, i) => values[i] ?? null);
    });
  }

  /**
   * The 12 months of the plan year as shown (typed drafts included). When a quarter has a target but no explicit
   * month rows yet (e.g. a legacy published year like 2026 with quarter-only version lines), falls back to Q/3 so
   * the plan line for the current year always appears on the chart.
   */
  protected planSeries(kpi: PlanKpi, scope: Scope): (number | null)[] {
    this.draftVersion();
    const isBranchTotal = scope === null && this.store.quarterScopes(kpi)[0] !== null;
    const quarters = isBranchTotal ? kpi.quarters : this.store.quartersOf(kpi, scope);
    return QUARTERS.flatMap((q) => {
      const months = this.rowMonths(kpi, scope, isBranchTotal, q);
      if (months.some((v) => v !== null)) {
        return months;
      }
      const qVal = quarters[q]?.value ?? null;
      if (qVal === null) {
        return months;
      }
      const each = this.store.isSum(kpi) ? Math.round((qVal / 3) * 100) / 100 : qVal;
      return [each, each, each];
    });
  }

  /** Actual months achieved so far in the current plan year (12 values). */
  protected planActualSeries(kpi: PlanKpi, scope: Scope): (number | null)[] {
    const actuals = this.store.progressOf(kpi, scope)?.actualMonths ?? [];
    return Array.from({ length: 12 }, (_, i) => actuals[i] ?? null);
  }

  protected chartHeading(kpi: PlanKpi, scope: Scope): string {
    const t = this.localization.targetPlan.chart;
    const scopeName = scope === null ? t.branch : this.store.departmentName(scope);
    return `${t.monthHeading.replace('{scope}', scopeName)} (${this.store.unitLabel(kpi.unit)})`;
  }

  protected ticker(kpi: PlanKpi): (v: number) => string {
    return (v) => this.store.format(v, kpi.unit);
  }

  protected formatter(kpi: PlanKpi): (v: number) => string {
    return (v) => `${this.store.format(v, kpi.unit)} ${this.store.unitLabel(kpi.unit)}`;
  }

  // ---------------------------------------------------------------- grids

  protected kpiGrid(kpiId: string): MonthGrid {
    return this.cached(`k:${kpiId}:${this.selectedQuarter()}:${this.compareTwoYears()}`, () => {
      const kpi = () => this.store.kpis().find((k) => k.kpiId === kpiId)!;
      const rows = (): GridRow[] => {
        const scopes = this.store.quarterScopes(kpi());
        return [
          ...scopes.map((s) => ({ id: s ?? BRANCH })),
          ...(scopes[0] === null ? [] : [{ id: `total:${BRANCH}`, kind: 'first' as const }]),
        ];
      };
      const t = this.localization.targetPlan;
      return this.buildGrid(
        { key: 'scope', label: t.col.scope, width: 200, frozen: true },
        rows,
        () => kpi(),
        (row) => (row.id.startsWith('total:') ? null : toScope(row.id)),
        (row) => row.id.startsWith('total:'),
        (row) =>
          row.id.startsWith('total:')
            ? t.branchTotal
            : row.id === BRANCH
              ? t.branch
              : this.store.departmentName(row.id),
        (row) =>
          `${kpi().code} › ${row.id === BRANCH ? t.branch : this.store.departmentName(row.id)}`,
      );
    });
  }

  protected scopeGrid(scope: string): MonthGrid {
    return this.cached(`s:${scope}:${this.selectedQuarter()}:${this.compareTwoYears()}`, () => {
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
      const t = this.localization.targetPlan;
      return this.buildGrid(
        { key: 'scope', label: t.col.kpi, width: 240, frozen: true },
        rows,
        kpi,
        () => toScope(scope),
        () => false,
        (row) => kpi(row).code,
        (row) =>
          `${scope === BRANCH ? t.branch : this.store.departmentName(scope)} › ${kpi(row).code}`,
      );
    });
  }

  private cached(key: string, build: () => MonthGrid): MonthGrid {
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
  ): MonthGrid {
    const t = this.localization.targetPlan;
    const yy = this.year() % 100;
    const q = this.selectedQuarter();
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    const quarters = (k: PlanKpi, row: GridRow) =>
      isTotal(row) ? k.quarters : this.store.quartersOf(k, scopeOf(row));
    const qLabel = t.col.quarter.replace('{q}', `${q + 1}`).replace('{yy}', `${yy}`);
    const columns: GridColumn[] = [
      first,
      ...years.flatMap((y): GridColumn[] => [
        ...[0, 1, 2].map((m) => ({
          key: `mt:${y}:${m}`,
          label: `MT T${q * 3 + m + 1}/${y % 100}`,
          width: 92,
          numeric: true,
        })),
        ...[0, 1, 2].map((m) => ({
          key: `at:${y}:${m}`,
          label: `TT T${q * 3 + m + 1}/${y % 100}`,
          width: 92,
          numeric: true,
        })),
      ]),
      {
        key: `q:${q}`,
        label: qLabel,
        width: 108,
        numeric: true,
      },
      ...[0, 1, 2].map((m): GridColumn => {
        const month = q * 3 + m + 1;
        const locked = this.store.isMonthLocked(month);
        return {
          key: `m:${q}:${m}`,
          label: `${t.col.month.replace('{m}', `${month}`)}/${yy}${locked ? ' 🔒' : ''}`,
          width: 112,
          numeric: true,
          editable: !locked,
          subCol: true,
          locked,
        };
      }),
      { key: 'total', label: t.monthStep.total, width: 104, numeric: true },
      { key: 'diff', label: t.col.gap, width: 92, numeric: true },
    ];
    return {
      columns,
      rows,
      cell: (row, col) => {
        this.draftVersion();
        const k = kpiOf(row);
        const scope = scopeOf(row);
        const total = isTotal(row);
        const qValues = quarters(k, row);
        const qValue = qValues[q]?.value ?? null;
        const months = this.rowMonths(k, scope, total, q);
        const at = total ? null : scope;
        const hasAnyMonth = months.some((v) => v !== null);
        const monthSum = hasAnyMonth ? sum(months) : null;

        if (col.key === 'scope') {
          return {
            text: labelOf(row),
            sub: total ? t.readOnlyTotal : '',
            missing: !total && !this.store.monthQuarterEntered(k, scope, q),
          };
        }
        if (col.key === 'total') {
          return {
            text: monthSum === null ? '—' : this.store.format(monthSum, k.unit),
            value: monthSum,
            unit: k.unit,
            tone: 'ro',
          };
        }
        if (col.key === 'diff') {
          const gap =
            monthSum === null || qValue === null
              ? null
              : Math.round((monthSum - qValue) * 10000) / 10000;
          return {
            text: gap === null ? '' : Math.abs(gap) <= 1e-6 ? '0' : this.signed(gap, k.unit),
            tone: 'ro',
            badge:
              gap !== null && Math.abs(gap) > 1e-6
                ? { text: this.signed(gap, k.unit), tone: 'err' }
                : null,
          };
        }
        const [kind, a, b] = col.key.split(':');
        if (kind === 'mt') {
          const y = Number(a);
          const m = Number(b);
          const { value: v, estimated } = this.pastMonthTarget(k, at, y, q * 3 + m);
          return {
            text: v === null ? '—' : this.store.format(v, k.unit),
            value: v,
            unit: k.unit,
            tone: 'ro',
            title: estimated
              ? 'Quy đổi từ mục tiêu quý / 3 (năm trước chưa chia tháng)'
              : undefined,
          };
        }
        if (kind === 'at') {
          const y = Number(a);
          const m = Number(b);
          const h = this.store.historyOf(k, at).find((x) => x.year === y);
          const v = h?.actualMonths?.[q * 3 + m] ?? null;
          return {
            text: v === null ? '—' : this.store.format(v, k.unit),
            value: v,
            unit: k.unit,
            tone: 'ro',
          };
        }
        if (kind === 'q') {
          const off = qValue !== null && hasAnyMonth && !this.balanced(months, qValue);
          return this.store.versionCell(
            {
              text: qValue === null ? '—' : this.store.format(qValue, k.unit),
              value: qValue,
              unit: k.unit,
              tone: 'ro',
              delta: off
                ? { text: `Σ ${this.store.format(sum(months), k.unit)}`, good: false }
                : null,
            },
            k,
            at,
            'QUARTER',
            q + 1,
          );
        }
        const m = Number(b);
        const month = q * 3 + m + 1;
        const locked = this.store.isMonthLocked(month);
        const v = months[m];
        const editable = !total && qValue !== null && this.store.isDraft() && !locked;
        const drafted = !total && !!this.drafts()[this.draftKey(k.kpiId, scope, q)];
        const prev =
          this.store.historyOf(k, at).find((h) => h.year === this.prevYear())?.actualMonths?.[
            month - 1
          ] ?? null;
        const p = pctOf(v, prev);
        const formatted = v === null ? (editable ? '' : '—') : this.store.format(v, k.unit);
        const cell: GridCell = {
          text: formatted,
          edit: editable,
          locked,
          value: v,
          unit: k.unit,
          tone: !editable ? 'ro' : v === null ? 'empty' : drafted ? 'imp' : 'user',
          title: locked ? t.monthStep.lockedLegend : undefined,
          delta:
            p === null || v === null
              ? null
              : {
                  text: `${p >= 0 ? '+' : ''}${Math.round(p)}%`,
                  good: k.direction === 'LOWER_BETTER' ? p <= 0 : p >= 0,
                },
          sub:
            drafted && m === 2 && qValue !== null && !this.balanced(months, qValue)
              ? t.monthStep.left.replace('{value}', this.signed(qValue - sum(months), k.unit))
              : '',
        };
        return this.store.versionCell(cell, k, at, 'MONTH', month);
      },
      parse: (row, col, text) => {
        const k = kpiOf(row);
        const q = Number(col.key.split(':')[1]);
        return this.store.read(text, k, scopeOf(row), {
          QUY: quarters(k, row)[q]?.value ?? null,
        });
      },
      address,
      commit: (changes) => this.commit(changes, kpiOf, scopeOf, quarters),
    };
  }

  private balanced(months: (number | null)[], quarter: number): boolean {
    return months.every((v) => v !== null) && Math.abs(sum(months) - quarter) <= 1e-6;
  }

  private signed(value: number, unit: string): string {
    return `${value > 0 ? '+' : '−'}${this.store.format(Math.abs(value), unit)}`;
  }

  /** Saves the quarters whose 3 months add up (or are all cleared); the others stay as drafts on screen. */
  private commit(
    changes: GridChange[],
    kpiOf: (row: GridRow) => PlanKpi,
    scopeOf: (row: GridRow) => Scope,
    quarters: (k: PlanKpi, row: GridRow) => { value: number | null }[],
  ): void {
    const byQuarter = new Map<string, { row: GridRow; q: number; list: GridChange[] }>();
    for (const c of changes.filter((x) => x.colKey.startsWith('m:'))) {
      const q = Number(c.colKey.split(':')[1]);
      const key = `${c.rowId}:${q}`;
      const entry = byQuarter.get(key) ?? { row: { id: c.rowId }, q, list: [] };
      entry.list.push(c);
      byQuarter.set(key, entry);
    }
    const toSave: PlanMonthInput[] = [];
    const drafts = { ...this.drafts() };
    for (const { row, q, list } of byQuarter.values()) {
      const k = kpiOf(row);
      const scope = scopeOf(row);
      const qValue = quarters(k, row)[q]?.value ?? null;
      if (qValue === null) {
        continue;
      }
      const locked = [0, 1, 2].map((m) => this.store.isMonthLocked(q * 3 + m + 1));
      const next = [...this.monthsOf(k, scope, q)];
      for (const c of list) {
        const m = Number(c.colKey.split(':')[2]);
        if (!locked[m]) {
          next[m] = c.value;
        }
      }
      const key = this.draftKey(k.kpiId, scope, q);
      if (next.every((v, m) => locked[m] || v === null) || this.balanced(next, qValue)) {
        delete drafts[key];
        toSave.push({
          kpiId: k.kpiId,
          departmentId: scope,
          quarter: q + 1,
          months: next.map((v, m) => (locked[m] ? null : v)),
        });
      } else {
        drafts[key] = next;
      }
    }
    this.drafts.set(drafts);
    this.draftVersion.update((v) => v + 1);
    const t = this.localization.targetPlan.monthStep;
    if (toSave.length) {
      this.store.saveMonths(toSave);
      this.notify.emit({ kind: 'ok', text: t.saved.replace('{n}', `${toSave.length}`) });
    } else if (byQuarter.size) {
      this.notify.emit({ kind: 'ok', text: t.draftHint });
    }
  }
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
