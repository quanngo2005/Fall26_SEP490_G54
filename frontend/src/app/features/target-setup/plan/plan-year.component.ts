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
import { PlanCellInput, PlanKpi } from '../../../core/target-plan.models';
import { BarGroup, PlanBarsComponent } from './plan-charts.component';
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
import { PlanGiveKpiModalComponent } from './plan-give-kpi-modal.component';
import { PlanRowPickerComponent, RowPickerOption } from './plan-row-picker.component';
import { TargetPlanStore } from './target-plan.store';

export type PlanView = 'kpi' | 'dept';
export type PlanFilter = 'all' | 'open' | 'sug';

/** One grid of a card, built once per card and reading the store on every call (stable input references). */
interface GridConfig {
  columns: GridColumn[];
  rows: () => GridRow[];
  cell: (row: GridRow, col: GridColumn) => GridCell;
  parse: (row: GridRow, col: GridColumn, text: string) => GridParse;
  address: (row: GridRow, col: GridColumn) => string;
  commit: (changes: GridChange[]) => void;
}

/** Year numbers a "clear" button of a card empties, with its label. */
interface YearClear {
  cells: PlanCellInput[];
  label: string;
}

const BRANCH = '__branch';
/** KPIs of the branch table shown before it scrolls. */
const BRANCH_ROWS = 8;
const DEPT_SUM_ROW = '__dept_sum';
const BRANCH_ROW = '__branch_target';
const BRANCH_GAP_ROW = '__branch_gap';

/**
 * Step 1 of the year plan: one collapsible card per KPI (the branch number on the card line, the departments
 * inside), or the branch table with one card per department below it. Red dots count what is still empty.
 */
@Component({
  selector: 'app-plan-year',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlanGridComponent,
    PlanBarsComponent,
    PlanRowPickerComponent,
    PlanGiveKpiModalComponent,
  ],
  templateUrl: './plan-year.component.html',
  styleUrls: ['./plan-cards.scss', './plan-year.component.scss'],
})
export class PlanYearComponent extends LocalizedComponent {
  protected readonly store = inject(TargetPlanStore);

  readonly view = input<PlanView>('kpi');
  readonly query = input('');
  readonly filter = input<PlanFilter>('all');
  readonly compareTwoYears = input(false);
  readonly notify = output<GridNotice>();
  /** The branch table asks for the head-office file, or for KPIs of the catalogue. */
  readonly importFile = output<void>();
  readonly addBranchKpi = output<void>();

  protected readonly openKpis = signal<ReadonlySet<string>>(new Set());
  /** The department KPIs are being given to (its dialog is open). */
  protected readonly giving = signal<string | null>(null);
  /** The branch table lists only the KPIs no department has yet. */
  private readonly unassignedPicked = signal(false);
  protected readonly onlyUnassigned = computed(
    () => this.unassignedPicked() && this.store.unassignedKpis().length > 0,
  );
  protected readonly branchExpanded = signal(false);
  protected readonly openScopes = signal<ReadonlySet<string>>(new Set());
  /** Row picked in each card's grid: the "clear" button of the card follows it. */
  private readonly picked = signal<Record<string, string>>({});
  private readonly grids = new Map<string, GridConfig>();

  protected readonly year = this.store.year;
  protected readonly prevYear = this.store.prevYear;

  /** KPI cards grouped by KPI group, after the search and status filters. */
  protected readonly kpiGroups = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    const groups: { name: string; kpis: PlanKpi[] }[] = [];
    for (const k of this.store.kpis()) {
      const deptHit = this.store
        .deptCells(k)
        .some((d) => this.store.departmentName(d.departmentId).toLowerCase().includes(q));
      if (q && !`${k.code} ${k.name}`.toLowerCase().includes(q) && !deptHit) {
        continue;
      }
      if (this.filter() === 'open' && this.store.yearDone(k)) {
        continue;
      }
      if (
        this.filter() === 'sug' &&
        k.year.source !== 'SUGGESTED' &&
        !k.departments.some((d) => d.year.source === 'SUGGESTED')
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

  /** Rows of the branch table: the page filters, then the "not given" button. */
  protected readonly branchKpis = computed(() => {
    const left = new Set(this.store.unassignedKpis().map((k) => k.kpiId));
    return this.kpiGroups()
      .flatMap((g) => g.kpis)
      .filter((k) => !this.onlyUnassigned() || left.has(k.kpiId));
  });
  protected readonly branchScrolls = computed(() => this.branchKpis().length > BRANCH_ROWS);

  /** Department cards, also those with no KPI yet. */
  protected readonly scopes = computed(() => {
    this.store.version();
    const q = this.query().trim().toLowerCase();
    return this.store
      .departments()
      .map((d) => ({ id: d.id, name: d.name, kpis: this.kpisOfScope(d.id) }))
      .filter(
        (s) =>
          !q ||
          s.name.toLowerCase().includes(q) ||
          s.kpis.some((k) => `${k.code} ${k.name}`.toLowerCase().includes(q)),
      )
      .filter((s) => this.filter() !== 'open' || !s.kpis.length || this.missingInScope(s.id) > 0);
  });

  /** "20 KPI · đã nhập đủ số · so với 2026: +10,0%" next to the branch title. */
  protected readonly branchSummary = computed(() => {
    this.store.version();
    const t = this.localization.targetPlan.branchPanel;
    const total = this.store.kpis().length;
    if (!total) {
      return '';
    }
    const missing = this.missingInScope(BRANCH);
    const median = this.scopeMedian(BRANCH);
    return [
      t.kpis.replace('{n}', `${total}`),
      missing ? t.missing.replace('{n}', `${missing}`) : t.allEntered,
      ...(median === null
        ? []
        : [
            t.growth
              .replace('{year}', `${this.prevYear()}`)
              .replace('{value}', signedPercent(median)),
          ]),
    ].join(' · ');
  });

  /** "4 phòng · 1 phòng đã nhập đủ số" next to the departments title. */
  protected readonly departmentSummary = computed(() => {
    this.store.version();
    const t = this.localization.targetPlan.departmentPanel;
    const ids = this.store.departments().map((d) => d.id);
    const withKpi = ids.filter((id) => this.kpisOfScope(id).length);
    const done = withKpi.filter((id) => !this.missingInScope(id)).length;
    return `${t.count.replace('{n}', `${ids.length}`)} · ${
      withKpi.length ? t.entered.replace('{n}', `${done}`) : t.none
    }`;
  });

  protected toggleUnassigned(): void {
    this.unassignedPicked.set(!this.onlyUnassigned());
  }

  private kpisOfScope(scope: string): PlanKpi[] {
    return scope === BRANCH
      ? this.store.kpis()
      : this.store
          .kpis()
          .filter((k) => this.store.deptCells(k).some((d) => d.departmentId === scope));
  }

  /** KPIs of the card still without a number. */
  protected missingInScope(scope: string): number {
    return this.kpisOfScope(scope).filter((k) => this.scopeValue(k, scope) === null).length;
  }

  /** Gives the department the KPIs of the plan it had last year. */
  protected takeLastYear(departmentId: string): void {
    this.store.setDepartments(
      this.store.lastYearKpis(departmentId).map((k) => ({ kpiId: k.kpiId, departmentId })),
    );
  }

  protected fillDepartment(departmentId: string): void {
    const n = this.store.fillDepartment(departmentId);
    this.notify.emit({
      kind: 'ok',
      text: n
        ? this.localization.targetPlan.filled.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToFill,
    });
  }

  private scopeValue(kpi: PlanKpi, scope: string): number | null {
    return scope === BRANCH
      ? kpi.year.value
      : (kpi.departments.find((d) => d.departmentId === scope)?.year.value ?? null);
  }

  // ---------------------------------------------------------------- card actions

  protected toggleKpi(id: string): void {
    this.openKpis.update((s) => toggled(s, id));
  }

  protected toggleScope(id: string): void {
    this.openScopes.update((s) => toggled(s, id));
  }

  expandAll(): void {
    if (this.view() === 'kpi') {
      this.openKpis.set(new Set(this.store.kpis().map((k) => k.kpiId)));
    } else {
      this.openScopes.set(new Set(this.scopes().map((s) => s.id)));
    }
  }

  collapseAll(): void {
    this.openKpis.set(new Set());
    this.openScopes.set(new Set());
  }

  /** Opens the first card that still has something to fill. */
  openFirstPending(): void {
    const kpi = this.store
      .kpis()
      .find((k) => !this.store.yearDone(k) && this.store.deptCells(k).length);
    if (kpi) {
      this.openKpis.set(new Set([kpi.kpiId]));
    }
    const scope = this.scopes().find((s) => this.missingInScope(s.id) > 0);
    if (scope) {
      this.openScopes.set(new Set([scope.id]));
    }
  }

  /** Branch number typed on the KPI card line (a number or a formula). */
  protected saveBranch(kpi: PlanKpi, input: HTMLInputElement): void {
    const parsed = this.store.read(input.value, kpi, null);
    if ('error' in parsed) {
      this.notify.emit({ kind: 'error', text: parsed.error });
      input.value = this.store.format(kpi.year.value, kpi.unit);
      return;
    }
    if (parsed.value !== kpi.year.value) {
      this.store.saveCells([
        { kpiId: kpi.kpiId, departmentId: null, value: parsed.value, source: 'USER' },
      ]);
    }
  }

  protected splitKpi(kpi: PlanKpi): void {
    const cells = this.store.splitChanges(kpi);
    const n = cells.length;
    this.store.saveCells(cells, this.localization.targetPlan.fillEmpty);
    this.notify.emit({
      kind: 'ok',
      text: n
        ? this.localization.targetPlan.filled.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToFill,
    });
  }

  /** Keyboard move: the card's clear button follows the row. */
  protected pick(cardKey: string, row: GridRow): void {
    this.picked.update((m) => ({ ...m, [cardKey]: row.id }));
  }

  /** Click: picks the row, or unpicks it when it is already picked (the button clears the whole card again). */
  protected togglePick(cardKey: string, row: GridRow): void {
    this.picked.update((m) => {
      const { [cardKey]: current, ...rest } = m;
      return current === row.id ? rest : { ...rest, [cardKey]: row.id };
    });
  }

  protected pickedId(cardKey: string): string | null {
    return this.picked()[cardKey] ?? null;
  }

  /** Row picked in a card's grid, or null when none (or a group band) is picked. */
  private pickedRow(cardKey: string): string | null {
    const id = this.picked()[cardKey];
    return id === undefined || id.startsWith('band:') ? null : id;
  }

  /** Numbers a KPI card clears: the picked department only, else every department of the KPI. */
  protected kpiClear(kpi: PlanKpi): YearClear {
    const t = this.localization.targetPlan;
    const dept = this.pickedRow(kpi.kpiId);
    return {
      cells: this.store
        .deptCells(kpi)
        .filter((d) => d.year.value !== null && (dept === null || d.departmentId === dept))
        .map((d) => ({
          kpiId: kpi.kpiId,
          departmentId: d.departmentId,
          value: null,
          source: null,
        })),
      label:
        dept === null
          ? t.clearDepartments
          : t.clearYearScope.replace('{name}', this.store.departmentName(dept)),
    };
  }

  /** Numbers a department card clears: the picked KPI only, else every KPI of the department (or branch). */
  protected scopeClear(scope: string, name: string): YearClear {
    const kpiId = this.pickedRow(scope);
    const kpi = this.store.kpis().find((k) => k.kpiId === kpiId);
    return {
      cells: this.kpisOfScope(scope)
        .filter((k) => (!kpi || k.kpiId === kpi.kpiId) && this.scopeValue(k, scope) !== null)
        .map((k) => ({
          kpiId: k.kpiId,
          departmentId: scope === BRANCH ? null : scope,
          value: null,
          source: null,
        })),
      label: this.localization.targetPlan.clearYearScope.replace(
        '{name}',
        kpi ? `${kpi.code} · ${name}` : name,
      ),
    };
  }

  protected clear(target: YearClear): void {
    this.store.saveCells(target.cells, target.label);
  }

  protected removeKpi(kpi: PlanKpi): void {
    this.store.updateKpis([], [kpi.kpiId]);
  }

  protected addableDeptOptions(kpi: PlanKpi): RowPickerOption[] {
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
        category: d.code.includes('PGD')
          ? this.localization.targetPlan.rowPicker.deptCatPgd
          : this.localization.targetPlan.rowPicker.deptCatOther,
      }));
  }

  protected addDept(kpi: PlanKpi, deptId: string): void {
    this.store.setDepartments([{ kpiId: kpi.kpiId, departmentId: deptId }]);
  }

  protected pickedDeptInKpi(kpi: PlanKpi): string | null {
    const id = this.pickedRow(kpi.kpiId);
    if (!id || id === DEPT_SUM_ROW || id === BRANCH_ROW || id === BRANCH_GAP_ROW) {
      return null;
    }
    return id;
  }

  protected removePickedDept(kpi: PlanKpi): void {
    const deptId = this.pickedDeptInKpi(kpi);
    if (!deptId) {
      return;
    }
    this.store.removeDepartmentFromKpi(kpi.kpiId, deptId);
    this.picked.update((m) => {
      const next = { ...m };
      delete next[kpi.kpiId];
      return next;
    });
  }

  protected pickedKpiInScope(scopeId: string): string | null {
    if (scopeId === BRANCH) {
      return null;
    }
    const id = this.pickedRow(scopeId);
    return id && !id.startsWith('band:') ? id : null;
  }

  protected removePickedKpiFromScope(scopeId: string): void {
    const kpiId = this.pickedKpiInScope(scopeId);
    if (!kpiId) {
      return;
    }
    this.store.removeDepartmentFromKpi(kpiId, scopeId);
    this.picked.update((m) => {
      const next = { ...m };
      delete next[scopeId];
      return next;
    });
  }

  // ---------------------------------------------------------------- card line helpers

  protected prev(kpi: PlanKpi) {
    return kpi.history.find((h) => h.year === this.prevYear());
  }

  protected change(
    now: number | null,
    base: number | null | undefined,
    kpi: PlanKpi,
  ): { text: string; good: boolean } | null {
    const p = pctOf(now, base ?? null);
    if (p === null) {
      return null;
    }
    const good = kpi.direction === 'LOWER_BETTER' ? p <= 0 : p >= 0;
    return { text: `${p >= 0 ? '▲ +' : '▼ '}${p.toFixed(1).replace('.', ',')}%`, good };
  }

  /** A history number, or a dash when there is none. */
  protected shown(value: number | null | undefined, kpi: PlanKpi): string {
    return value == null ? '—' : this.store.format(value, kpi.unit);
  }

  protected percent(a: number | null | undefined, b: number | null | undefined): string {
    return a == null || !b ? '—' : `${((a / b) * 100).toFixed(1).replace('.', ',')}%`;
  }

  protected inputTone(kpi: PlanKpi): string {
    return kpi.year.value === null ? 'empty' : (kpi.year.source ?? 'USER').toLowerCase();
  }

  protected kpiStatus(kpi: PlanKpi): { text: string; tone: string } {
    const t = this.localization.targetPlan.status;
    if (kpi.year.value === null) {
      return { text: t.noBranch, tone: 'err' };
    }
    const missing = this.store.missingDepts(kpi).length;
    if (missing) {
      return { text: t.departmentsLeft.replace('{n}', `${missing}`), tone: 'warn' };
    }
    if (
      this.store.deptCells(kpi).length
        ? !this.store.assignedDepts(kpi).length && kpi.year.value !== 0
        : this.store.isShared(kpi)
    ) {
      return { text: t.noneAssigned, tone: 'warn' };
    }
    const gap = this.store.deptGap(kpi);
    if (gap !== null && gap < 0) {
      return { text: t.short, tone: 'err' };
    }
    if (gap !== null && gap > 0) {
      return { text: t.over, tone: 'err' };
    }
    return {
      text: this.store.isSum(kpi) || !this.store.deptCells(kpi).length ? t.match : t.filled,
      tone: 'ok',
    };
  }

  protected scopeMedian(scope: string): number | null {
    const values = this.kpisOfScope(scope)
      .map((k) => {
        return pctOf(
          this.scopeValue(k, scope),
          this.scopeHistory(k, scope).find((h) => h.year === this.prevYear())?.actual ?? null,
        );
      })
      .filter((v): v is number => v !== null)
      .sort((a, b) => a - b);
    return values.length ? values[Math.floor(values.length / 2)] : null;
  }

  /** Departments of a KPI card; the department picked in the table is highlighted. */
  protected barGroups(kpi: PlanKpi): BarGroup[] {
    const picked = this.pickedRow(kpi.kpiId);
    return this.store.deptCells(kpi).map((d) => {
      const prev = d.history.find((h) => h.year === this.prevYear());
      return {
        label: this.store.departmentName(d.departmentId).replace(/^Phòng\s+/i, ''),
        values: [prev?.target ?? null, prev?.actual ?? null, d.year.value],
        picked: d.departmentId === picked,
      };
    });
  }

  /**
   * KPIs of a department card (target / actual of last year and the plan), each on its own scale; the note is the
   * plan against last year's actual. The KPI picked in the table is highlighted.
   */
  protected scopeBars(scope: string): BarGroup[] {
    const picked = this.pickedRow(scope);
    const t = this.localization.targetPlan;
    return this.kpisOfScope(scope).map((k) => {
      const value = this.scopeValue(k, scope);
      const prev = this.scopeHistory(k, scope).find((h) => h.year === this.prevYear());
      const pct = pctOf(value, prev?.actual ?? null);
      const good = k.direction === 'LOWER_BETTER' ? (pct ?? 0) <= 0 : (pct ?? 0) >= 0;
      return {
        label: k.code,
        values: [prev?.target ?? null, prev?.actual ?? null, value],
        note:
          value === null
            ? t.notEntered
            : pct === null
              ? '—'
              : `${pct >= 0 ? '+' : '−'}${Math.round(Math.abs(pct))}%`,
        noteTone: value === null || pct === null ? 'muted' : good ? 'up' : 'down',
        picked: k.kpiId === picked,
        format: this.formatter(k),
      };
    });
  }

  /** Entered KPIs, median growth against last year's actual and KPIs planned below it, for a department card. */
  protected scopeStats(scope: string): { entered: string; median: string; down: number } {
    const kpis = this.kpisOfScope(scope);
    const changes = kpis
      .map((k) =>
        pctOf(
          this.scopeValue(k, scope),
          this.scopeHistory(k, scope).find((h) => h.year === this.prevYear())?.actual ?? null,
        ),
      )
      .filter((v): v is number => v !== null);
    const median = this.scopeMedian(scope);
    return {
      entered: `${kpis.length - this.missingInScope(scope)}/${kpis.length}`,
      median: median === null ? '—' : signedPercent(median),
      down: changes.filter((v) => v < 0).length,
    };
  }

  private scopeHistory(kpi: PlanKpi, scope: string) {
    return scope === BRANCH
      ? kpi.history
      : (kpi.departments.find((d) => d.departmentId === scope)?.history ?? []);
  }

  protected formatter(kpi: PlanKpi): (v: number) => string {
    return (v) => `${this.store.format(v, kpi.unit)} ${this.store.unitLabel(kpi.unit)}`;
  }

  // ---------------------------------------------------------------- grids

  /** Grid of a KPI card: one row per department. */
  protected kpiGrid(kpiId: string): GridConfig {
    const key = `k:${kpiId}:${this.compareTwoYears()}:${this.i18n.currentLanguage()}`;
    const cached = this.grids.get(key);
    if (cached) {
      return cached;
    }
    const t = this.localization.targetPlan;
    const kpi = () => this.store.kpis().find((k) => k.kpiId === kpiId)!;
    const dept = (row: GridRow) => kpi().departments.find((d) => d.departmentId === row.id);
    const config: GridConfig = {
      columns: [
        { key: 'name', label: t.col.department, width: 200, frozen: true },
        ...this.historyColumns(),
        {
          key: 'plan',
          label: t.col.planFull.replace('{year}', `${this.year()}`),
          width: 124,
          numeric: true,
          editable: true,
        },
        {
          key: 'vsActual',
          label: t.col.vsYear.replace('{year}', `${this.prevYear()}`),
          width: 96,
          numeric: true,
        },
        { key: 'share', label: t.col.share, width: 140, numeric: true },
      ],
      rows: () => [
        ...this.store.deptCells(kpi()).map((d) => ({ id: d.departmentId })),
        ...this.kpiTotalRows(kpi()),
      ],
      cell: (row, col) => {
        const k = kpi();
        if (row.id === DEPT_SUM_ROW || row.id === BRANCH_ROW || row.id === BRANCH_GAP_ROW) {
          return this.kpiTotalCell(k, row.id, col);
        }
        const d = dept(row);
        const value = d?.year.value ?? null;
        const prev = d?.history.find((h) => h.year === this.prevYear());
        switch (col.key) {
          case 'name':
            return {
              text: this.store.departmentName(row.id),
              missing: false,
              sub: t.headcount.replace('{n}', `${d?.headcount ?? 0}`),
            };
          case 'plan':
            return this.store.versionCell(
              {
                text: this.store.format(value, k.unit),
                edit: true,
                value,
                unit: k.unit,
                tone: value === null ? 'empty' : sourceTone(d?.year.source),
              },
              k,
              row.id,
              'YEAR',
              1,
            );
          case 'vsActual':
            return {
              text: '',
              delta: this.change(value, prev?.actual, k) ?? { text: '—', good: true },
            };
          case 'share': {
            if (!this.store.isSum(k)) {
              return { text: '', delta: this.change(value, k.year.value, k) };
            }
            const prevShare = this.percent(
              prev?.actual,
              k.history.find((h) => h.year === this.prevYear())?.actual,
            );
            return { text: `${prevShare} → ${this.percent(value, k.year.value)}` };
          }
          default:
            return this.historyCell(k, d?.history ?? [], col);
        }
      },
      parse: (row, _col, text) => this.store.read(text, kpi(), row.id),
      address: (row) => `${kpi().code} › ${this.store.departmentName(row.id)}`,
      commit: (changes) =>
        this.store.saveCells(
          changes
            .filter(
              (c) =>
                c.rowId !== DEPT_SUM_ROW && c.rowId !== BRANCH_ROW && c.rowId !== BRANCH_GAP_ROW,
            )
            .map((c) => ({
              kpiId: kpiId,
              departmentId: c.rowId,
              value: c.value,
              source: 'USER',
            })),
        ),
    };
    this.grids.set(key, config);
    return config;
  }

  /** Bold footer rows under departments (unified with DM Step 1): total, branch target, and gap. */
  private kpiTotalRows(kpi: PlanKpi): GridRow[] {
    if (!this.store.deptCells(kpi).length) {
      return [];
    }
    const rows: GridRow[] = [
      { id: DEPT_SUM_ROW, kind: 'first' },
      { id: BRANCH_ROW, kind: 'total' },
    ];
    if (this.store.isSum(kpi)) {
      const off = (this.store.deptGap(kpi) ?? 0) !== 0;
      rows.push({ id: BRANCH_GAP_ROW, kind: off ? 'bad' : 'total' });
    }
    return rows;
  }

  private kpiTotalCell(kpi: PlanKpi, rowId: string, col: GridColumn): GridCell {
    const t = this.localization.targetPlan;
    const isSum = this.store.isSum(kpi);
    const depts = this.store.deptCells(kpi);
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
    if (rowId === BRANCH_GAP_ROW) {
      if (col.key === 'name') {
        return { text: t.branchGapRow, tone: 'ro' };
      }
      if (col.key === 'plan') {
        const gap = this.store.deptGap(kpi);
        return {
          text:
            gap === null
              ? ''
              : `${gap > 0 ? '+' : gap < 0 ? '−' : ''}${this.store.format(Math.abs(gap), kpi.unit)}`,
          tone: 'ro',
        };
      }
      return { text: '', tone: 'ro' };
    }
    if (col.key === 'name') {
      return {
        text: rowId === DEPT_SUM_ROW ? (isSum ? t.deptSumRow : t.deptAvgRow) : t.branchRow,
        tone: 'ro',
      };
    }
    if (rowId === DEPT_SUM_ROW) {
      if (col.key === 'plan') {
        return shown(agg(depts.map((d) => d.year.value)));
      }
      if (col.key === 'share' && isSum) {
        return {
          text: this.percent(agg(depts.map((d) => d.year.value)), kpi.year.value),
          tone: 'ro',
        };
      }
      return { text: '', tone: 'ro' };
    }
    if (col.key === 'plan') {
      return this.store.versionCell(shown(kpi.year.value), kpi, null, 'YEAR', 1);
    }
    if (col.key === 'share' && isSum) {
      return { text: '100,0%', tone: 'ro' };
    }
    return { text: '', tone: 'ro' };
  }

  /** What the departments have been given of a branch number, and what is left; null for an average or a ratio. */
  private given(kpi: PlanKpi): { given: number; left: number } | null {
    if (!this.store.isSum(kpi) || !this.store.isShared(kpi) || kpi.year.value === null) {
      return null;
    }
    const given = this.store.deptCells(kpi).reduce((s, d) => s + (d.year.value ?? 0), 0);
    return { given, left: kpi.year.value - given };
  }

  /** Departments of a KPI that have their number, for the last column of the branch table. */
  private enteredCell(kpi: PlanKpi): GridCell {
    const t = this.localization.targetPlan.branchPanel;
    if (!this.store.isShared(kpi)) {
      return { text: t.branchOnly, tone: 'ro' };
    }
    const total = this.store.deptCells(kpi).length;
    if (!total) {
      return { text: t.notGiven, tone: 'warn' };
    }
    const done = total - this.store.missingDepts(kpi).length;
    return {
      text: t.enteredOf.replace('{done}', `${done}`).replace('{total}', `${total}`),
      tone: done === total ? 'ok' : 'warn',
    };
  }

  /** Grid of a department card (or the branch table): one row per KPI. */
  protected scopeGrid(scope: string): GridConfig {
    const key = `s:${scope}:${this.compareTwoYears()}:${this.i18n.currentLanguage()}`;
    const cached = this.grids.get(key);
    if (cached) {
      return cached;
    }
    const t = this.localization.targetPlan;
    const isBranch = scope === BRANCH;
    const kpi = (row: GridRow) => this.store.kpis().find((k) => k.kpiId === row.id)!;
    const historyOf = (k: PlanKpi) =>
      isBranch ? k.history : (k.departments.find((d) => d.departmentId === scope)?.history ?? []);
    const valueOfRow = (k: PlanKpi) => this.scopeValue(k, scope);
    const sourceOf = (k: PlanKpi) =>
      isBranch ? k.year.source : k.departments.find((d) => d.departmentId === scope)?.year.source;
    const config: GridConfig = {
      columns: [
        { key: 'kpi', label: t.col.kpi, width: 260, frozen: true },
        { key: 'unit', label: t.col.unit, width: 76 },
        ...this.historyColumns(),
        {
          key: 'plan',
          label: t.col.planFull.replace('{year}', `${this.year()}`),
          width: 124,
          numeric: true,
          editable: true,
        },
        {
          key: 'vsActual',
          label: t.col.vsYear.replace('{year}', `${this.prevYear()}`),
          width: 96,
          numeric: true,
        },
        ...(isBranch
          ? [
              { key: 'given', label: t.branchPanel.given, width: 116, numeric: true },
              { key: 'left', label: t.branchPanel.left, width: 116, numeric: true },
              { key: 'entered', label: t.branchPanel.entered, width: 150 },
            ]
          : [{ key: 'left', label: t.departmentPanel.left, width: 160, numeric: true }]),
      ],
      rows: () => {
        const rows: GridRow[] = [];
        let group = '';
        for (const k of isBranch ? this.branchKpis() : this.kpisOfScope(scope)) {
          if (k.groupName !== group) {
            group = k.groupName;
            rows.push({ id: `band:${group}`, band: group });
          }
          rows.push({ id: k.kpiId });
        }
        return rows;
      },
      cell: (row, col) => {
        const k = kpi(row);
        const value = valueOfRow(k);
        const prev = historyOf(k).find((h) => h.year === this.prevYear());
        switch (col.key) {
          case 'kpi':
            return { text: k.code, sub: k.name };
          case 'unit':
            return { text: this.store.unitLabel(k.unit) };
          case 'plan':
            return this.store.versionCell(
              {
                text: this.store.format(value, k.unit),
                edit: true,
                value,
                unit: k.unit,
                tone: value === null ? 'empty' : sourceTone(sourceOf(k)),
              },
              k,
              isBranch ? null : scope,
              'YEAR',
              1,
            );
          case 'vsActual':
            return {
              text: '',
              delta: this.change(value, prev?.actual, k) ?? { text: '—', good: true },
            };
          case 'given': {
            const given = this.given(k)?.given ?? null;
            return { text: this.shown(given, k), value: given, unit: k.unit, tone: 'ro' };
          }
          case 'left': {
            const left = this.given(k)?.left ?? null;
            return {
              text: left === null ? '—' : `${left < 0 ? '−' : ''}${this.shown(Math.abs(left), k)}`,
              tone: isBranch && left ? 'warn' : 'ro',
            };
          }
          case 'entered':
            return this.enteredCell(k);
          default:
            return this.historyCell(k, historyOf(k), col);
        }
      },
      parse: (row, _col, text) => this.store.read(text, kpi(row), isBranch ? null : scope),
      address: (row) =>
        `${isBranch ? t.branch : this.store.departmentName(scope)} › ${kpi(row).code}`,
      commit: (changes) =>
        this.store.saveCells(
          changes.map((c) => ({
            kpiId: c.rowId,
            departmentId: isBranch ? null : scope,
            value: c.value,
            source: 'USER',
          })),
        ),
    };
    this.grids.set(key, config);
    return config;
  }

  private historyColumns(): GridColumn[] {
    const t = this.localization.targetPlan.col;
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    return [
      ...years.flatMap((y) => [
        {
          key: `mt:${y}`,
          label: t.targetFull.replace('{year}', `${y}`),
          width: 110,
          numeric: true,
        },
        {
          key: `tt:${y}`,
          label: t.actualFull.replace('{year}', `${y}`),
          width: 114,
          numeric: true,
        },
      ]),
      { key: 'ht', label: t.achievedFull, width: 70, numeric: true },
    ];
  }

  private historyCell(kpi: PlanKpi, history: PlanKpi['history'], col: GridColumn): GridCell {
    const prev = history.find((h) => h.year === this.prevYear());
    if (col.key === 'ht') {
      return { text: this.percent(prev?.actual, prev?.target), tone: 'ro' };
    }
    const [kind, year] = col.key.split(':');
    const h = history.find((x) => x.year === Number(year));
    const value = kind === 'mt' ? (h?.target ?? null) : (h?.actual ?? null);
    return {
      text: value === null ? '—' : this.store.format(value, kpi.unit),
      value,
      unit: kpi.unit,
      tone: 'ro',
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

function signedPercent(value: number): string {
  return `${value >= 0 ? '+' : '−'}${Math.abs(value).toFixed(1).replace('.', ',')}%`;
}

function sourceTone(source: string | null | undefined): 'user' | 'sug' | 'imp' {
  return source === 'SUGGESTED' ? 'sug' : source === 'IMPORTED' ? 'imp' : 'user';
}
