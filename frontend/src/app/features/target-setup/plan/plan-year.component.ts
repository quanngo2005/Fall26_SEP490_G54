import { ChangeDetectionStrategy, Component, computed, output, signal } from '@angular/core';
import { PlanCellInput, PlanHistory, PlanKpi } from '../../../core/target-plan.models';
import { ActionIconComponent } from '../../../shared/ui';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridParse,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';
import { CHART_COLORS } from './plan-charts.component';
import { pctOf } from './plan-number';
import { signedPercent, scopeRow, slotRow, sourceTone } from './plan-rows';
import { PlanGiveKpiModalComponent } from './plan-give-kpi-modal.component';
import { PlanRowPickerComponent, RowPickerOption } from './plan-row-picker.component';
import { BRANCH, childId, PlanStep } from './plan-step';

/** Year numbers a "clear" button empties, with its label. */
interface YearClear {
  cells: PlanCellInput[];
  label: string;
}

/** KPIs of the branch shown above the departments before "show all". */
const BRANCH_ROWS = 12;

/**
 * Step 1 of the year plan: the year numbers of the branch and of every department. By KPI, the departments open under
 * each KPI; by department, the branch comes first and each department opens its KPIs.
 */
@Component({
  selector: 'app-plan-year',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlanGridComponent,
    PlanRowPickerComponent,
    PlanGiveKpiModalComponent,
    ActionIconComponent,
  ],
  templateUrl: './plan-year.component.html',
  styleUrls: ['./plan-cards.scss', './plan-year.component.scss', '../plan-buttons.scss'],
})
export class PlanYearComponent extends PlanStep {
  /** The branch part asks for KPIs of the catalogue. */
  readonly addBranchKpi = output<void>();

  /** The department KPIs are being given to (its dialog is open). */
  protected readonly giving = signal<string | null>(null);
  /** The branch lists only the KPIs no department has yet. */
  private readonly unassignedPicked = signal(false);
  protected readonly onlyUnassigned = computed(
    () => this.unassignedPicked() && this.store.unassignedKpis().length > 0,
  );
  protected readonly allBranchKpis = signal(false);
  protected readonly branchKey = BRANCH;

  protected override kpisOfStep(): PlanKpi[] {
    return this.store.kpis();
  }

  protected override isOpen(kpi: PlanKpi, department?: string): boolean {
    return department === undefined
      ? !this.store.yearDone(kpi)
      : this.yearValue(kpi, department) === null;
  }

  protected override hasSuggested(kpi: PlanKpi, department?: string): boolean {
    return department === undefined
      ? kpi.year.source === 'SUGGESTED' ||
          kpi.departments.some((d) => d.year.source === 'SUGGESTED')
      : this.sourceOf(kpi, department) === 'SUGGESTED';
  }

  protected override scopeIds(): string[] {
    return this.store.departments().map((d) => d.id);
  }

  protected override kpisOfScope(department: string): PlanKpi[] {
    return department === BRANCH
      ? this.store.kpis()
      : this.store
          .kpis()
          .filter((k) => this.store.deptCells(k).some((d) => d.departmentId === department));
  }

  /** KPIs of the branch part: the page filters, then the "not given" button. */
  protected readonly branchKpis = computed(() => {
    const left = new Set(this.store.unassignedKpis().map((k) => k.kpiId));
    return this.shownKpis().filter((k) => !this.onlyUnassigned() || left.has(k.kpiId));
  });

  // ---------------------------------------------------------------- rows

  protected readonly rows = computed<GridRow[]>(() =>
    this.view() === 'kpi' ? this.rowsByKpi() : this.rowsByDepartment(),
  );

  private rowsByKpi(): GridRow[] {
    const kpis = this.shownKpis();
    return [
      ...this.banded(kpis, (k) => {
        const shared = this.store.isShared(k);
        const open = shared && this.open().has(k.kpiId);
        return [
          { id: k.kpiId, level: 1, open: shared ? open : undefined },
          ...(open
            ? [
                ...this.store
                  .deptCells(k)
                  .map((d) => ({ id: childId(k, d.departmentId), level: 2 as const })),
                ...(this.store.canShape() ? [slotRow('actions', k.kpiId)] : []),
              ]
            : []),
        ];
      }),
      ...(kpis.length ? [] : [slotRow('empty')]),
      ...(this.store.canShape() ? [slotRow('add')] : []),
    ];
  }

  private rowsByDepartment(): GridRow[] {
    const kpis = this.branchKpis();
    const cut = kpis.length > BRANCH_ROWS;
    const scopes = this.scopes();
    return [
      slotRow('branch'),
      ...this.banded(cut && !this.allBranchKpis() ? kpis.slice(0, BRANCH_ROWS) : kpis, (k) => [
        { id: k.kpiId },
      ]),
      ...(kpis.length ? [] : [slotRow('empty')]),
      ...(cut ? [slotRow('more')] : []),
      slotRow('departments'),
      ...scopes.flatMap((s) => [
        scopeRow('department', s.id),
        ...(this.open().has(s.id)
          ? s.kpis.map((k) => ({ id: childId(k, s.id), level: 2 as const }))
          : []),
      ]),
      ...(scopes.length ? [] : [slotRow('empty', 'departments')]),
    ];
  }

  // ---------------------------------------------------------------- section titles

  /** "20 KPI · đã nhập đủ số · so với 2026: +10,0%" next to the branch title. */
  protected readonly branchSummary = computed(() => {
    const t = this.localization.targetPlan.branchPanel;
    const total = this.store.kpis().length;
    if (!total) {
      return '';
    }
    const missing = this.missingIn(BRANCH);
    const growth = this.growthOf(BRANCH);
    return [
      t.kpis.replace('{n}', `${total}`),
      missing ? t.missing.replace('{n}', `${missing}`) : t.allEntered,
      ...(growth === null
        ? []
        : [
            t.growth
              .replace('{year}', `${this.prevYear()}`)
              .replace('{value}', signedPercent(growth)),
          ]),
    ].join(' · ');
  });

  /** "4 phòng · 1 phòng đã nhập đủ số" next to the departments title. */
  protected readonly departmentSummary = computed(() => {
    const t = this.localization.targetPlan.departmentPanel;
    const ids = this.scopeIds();
    const withKpi = ids.filter((id) => this.kpisOfScope(id).length);
    const done = withKpi.filter((id) => !this.missingIn(id)).length;
    return `${t.count.replace('{n}', `${ids.length}`)} · ${
      withKpi.length ? t.entered.replace('{n}', `${done}`) : t.none
    }`;
  });

  protected toggleUnassigned(): void {
    this.unassignedPicked.set(!this.onlyUnassigned());
  }

  protected missingIn(department: string): number {
    return this.kpisOfScope(department).filter((k) => this.yearValue(k, department) === null)
      .length;
  }

  /** Median change of the KPIs of a department against last year's actual. */
  protected growthOf(department: string): number | null {
    const values = this.kpisOfScope(department)
      .map((k) =>
        pctOf(this.yearValue(k, department), this.lastYear(k, department)?.actual ?? null),
      )
      .filter((v): v is number => v !== null)
      .sort((a, b) => a - b);
    return values.length ? values[Math.floor(values.length / 2)] : null;
  }

  protected readonly signedPercent = signedPercent;

  // ---------------------------------------------------------------- actions

  /** Gives the department the KPIs of the plan it had last year. */
  protected takeLastYear(departmentId: string): void {
    this.store.setDepartments(
      this.store.lastYearKpis(departmentId).map((k) => ({ kpiId: k.kpiId, departmentId })),
    );
  }

  protected fillDepartment(departmentId: string): void {
    this.notifyFilled(this.store.fillDepartment(departmentId));
  }

  protected splitKpi(kpi: PlanKpi): void {
    const cells = this.store.splitChanges(kpi);
    this.store.saveCells(cells, this.localization.targetPlan.fillEmpty);
    this.notifyFilled(cells.length);
  }

  /** Numbers the button of a KPI clears: the picked department only, else every department. */
  protected kpiClear(kpi: PlanKpi): YearClear {
    const t = this.localization.targetPlan;
    const department = this.pickedUnit(kpi.kpiId);
    return {
      cells: this.store
        .deptCells(kpi)
        .filter((d) => d.year.value !== null && (!department || d.departmentId === department))
        .map((d) => clearing(kpi, d.departmentId)),
      label: department
        ? t.clearYearScope.replace('{name}', this.store.departmentName(department))
        : t.clearDepartments,
    };
  }

  /** Numbers the button of a department (or the branch) clears: the picked KPI only, else every KPI. */
  protected scopeClear(department: string): YearClear {
    const t = this.localization.targetPlan;
    const branch = department === BRANCH;
    const picked = branch
      ? this.store.kpis().find((k) => k.kpiId === this.picked())
      : this.store.kpis().find((k) => k.kpiId === this.pickedKpiId(department));
    return {
      cells: this.kpisOfScope(department)
        .filter((k) => (!picked || k === picked) && this.yearValue(k, department) !== null)
        .map((k) => clearing(k, branch ? null : department)),
      label: picked ? t.clearYearScope.replace('{name}', picked.code) : t.clearNumbers,
    };
  }

  protected clear(target: YearClear): void {
    this.store.saveCells(target.cells, target.label);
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

  // ---------------------------------------------------------------- numbers

  private cellOf(kpi: PlanKpi, department: string) {
    return kpi.departments.find((d) => d.departmentId === department);
  }

  private yearValue(kpi: PlanKpi, department: string): number | null {
    return department === BRANCH
      ? kpi.year.value
      : (this.cellOf(kpi, department)?.year.value ?? null);
  }

  private sourceOf(kpi: PlanKpi, department: string) {
    return department === BRANCH ? kpi.year.source : this.cellOf(kpi, department)?.year.source;
  }

  private pastOf(kpi: PlanKpi, department: string): PlanHistory[] {
    return department === BRANCH ? kpi.history : (this.cellOf(kpi, department)?.history ?? []);
  }

  private lastYear(kpi: PlanKpi, department: string) {
    return this.pastOf(kpi, department).find((h) => h.year === this.prevYear());
  }

  /** What the departments have been given of a branch number, and what is left; null for an average or a ratio. */
  private given(kpi: PlanKpi): { given: number; left: number } | null {
    if (!this.store.isSum(kpi) || !this.store.isShared(kpi) || kpi.year.value === null) {
      return null;
    }
    const given = this.store.deptCells(kpi).reduce((s, d) => s + (d.year.value ?? 0), 0);
    return { given, left: kpi.year.value - given };
  }

  // ---------------------------------------------------------------- table

  protected readonly columns = computed<GridColumn[]>(() => {
    const t = this.localization.targetPlan;
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    const inYear = (label: string, year: number) => label.replace('{year}', `${year}`);
    return [
      {
        key: 'name',
        label: this.view() === 'kpi' ? t.col.kpiDept : t.col.kpi,
        width: 208,
        frozen: true,
      },
      { key: 'unit', label: t.col.unit, width: 110 },
      ...years.flatMap((y) => [
        {
          key: `target-${y}`,
          label: inYear(t.col.targetFull, y),
          width: this.numberWidth(96),
          numeric: true,
        },
        {
          key: `actual-${y}`,
          label: inYear(t.col.actualFull, y),
          width: this.numberWidth(96),
          numeric: true,
        },
      ]),
      { key: 'reached', label: t.col.achievedFull, width: 62, numeric: true },
      {
        key: 'plan',
        label: inYear(t.col.planFull, this.year()),
        width: this.numberWidth(106),
        numeric: true,
        editable: true,
        hint: `${t.formulaHint}\n${t.formulaHelp}`,
      },
      { key: 'change', label: inYear(t.col.vsYear, this.prevYear()), width: 84, numeric: true },
      { key: 'given', label: t.branchPanel.given, width: this.numberWidth(96), numeric: true },
      { key: 'left', label: t.branchPanel.left, width: this.numberWidth(94), numeric: true },
      { key: 'entered', label: t.branchPanel.entered, width: 152, numeric: true },
      {
        key: 'bars',
        label: '',
        width: 208,
        wideOnly: true,
        legend: [
          { label: t.chart.target, color: CHART_COLORS.target },
          { label: t.chart.actual, color: CHART_COLORS.actual },
          { label: t.chart.plan, color: CHART_COLORS.plan },
        ],
      },
      { key: 'remove', label: '', width: 28 },
    ];
  });

  protected readonly cell = (row: GridRow, col: GridColumn): GridCell => {
    const kpi = this.kpiOf(row);
    const department = this.unitOf(row) ?? BRANCH;
    const child = department !== BRANCH;
    const value = this.yearValue(kpi, department);
    const previous = this.lastYear(kpi, department);
    switch (col.key) {
      case 'name':
        return child && this.view() === 'kpi'
          ? {
              text: this.store.departmentName(department),
              sub: this.localization.targetPlan.headcount.replace(
                '{n}',
                `${this.cellOf(kpi, department)?.headcount ?? 0}`,
              ),
            }
          : { text: kpi.code, sub: kpi.name };
      case 'unit':
        return { text: this.store.unitLabel(kpi.unit) };
      case 'reached':
        return { text: this.percent(previous?.actual, previous?.target) };
      case 'plan':
        return this.planCell(kpi, department, value);
      case 'change':
        return this.changeCell(kpi, value, previous?.actual ?? null);
      case 'given':
        return child ? { text: '' } : this.numberCell(this.given(kpi)?.given, kpi);
      case 'left': {
        // by department, what the branch still has to give stands next to each of its KPIs
        if (child && this.view() === 'kpi') {
          return { text: '' };
        }
        const left = this.given(kpi)?.left ?? null;
        return {
          ...this.numberCell(left, kpi),
          ...(left && left < 0 ? { tone: 'bad' as const } : {}),
        };
      }
      case 'entered':
        return child ? { text: '' } : this.enteredCell(kpi);
      case 'bars':
        return { text: '', bars: [previous?.target ?? null, previous?.actual ?? null, value] };
      case 'remove':
        return this.removeCell(row);
      default: {
        const [kind, year] = col.key.split('-');
        const h = this.pastOf(kpi, department).find((x) => x.year === Number(year));
        return this.numberCell(kind === 'target' ? h?.target : h?.actual, kpi);
      }
    }
  };

  private planCell(kpi: PlanKpi, department: string, value: number | null): GridCell {
    const child = department !== BRANCH;
    const edit = this.store.isDraft() && (child || this.store.branchEditable(kpi));
    return this.store.versionCell(
      {
        ...(value === null ? { text: '', value } : this.numberCell(value, kpi)),
        edit,
        strong: !child,
        tone: value === null ? (edit ? 'empty' : 'na') : sourceTone(this.sourceOf(kpi, department)),
      },
      kpi,
      child ? department : null,
      'YEAR',
      1,
    );
  }

  /** How many departments of a KPI have their number. */
  private enteredCell(kpi: PlanKpi): GridCell {
    const t = this.localization.targetPlan.branchPanel;
    if (!this.store.isShared(kpi)) {
      return { text: t.branchOnly, tone: 'na' };
    }
    const total = this.store.deptCells(kpi).length;
    if (!total) {
      return { text: t.notGiven };
    }
    const done = total - this.store.missingDepts(kpi).length;
    return {
      text: t.enteredOf.replace('{done}', `${done}`).replace('{total}', `${total}`),
      tone: done === total ? 'ok' : 'ro',
    };
  }

  protected readonly parse = (row: GridRow, _col: GridColumn, text: string): GridParse =>
    this.store.read(text, this.kpiOf(row), this.scopeOf(row));

  protected commit(changes: GridChange[]): void {
    this.store.saveCells(
      this.ofPlan(changes).map((c) => ({
        kpiId: this.kpiOf({ id: c.rowId }).kpiId,
        departmentId: this.scopeOf({ id: c.rowId }),
        value: c.value,
        source: 'USER',
      })),
    );
  }
}

function clearing(kpi: PlanKpi, departmentId: string | null): PlanCellInput {
  return { kpiId: kpi.kpiId, departmentId, value: null, source: null };
}
