import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { PlanKpi, PlanMonthInput } from '../../../core/target-plan.models';
import { ActionIconComponent } from '../../../shared/ui';
import { AdjustSheetComponent } from '../adjust/adjust-sheet.component';
import { SplitStateComponent } from '../adjust/split-state.component';
import { PlanPeriodChartComponent } from './plan-charts.component';
import { PlanRowPickerComponent } from './plan-row-picker.component';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridParse,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';
import { isBalance, shares, straightLine, wholeOf } from './plan-engine';
import { PlanPeriodStep, StepAction } from './plan-period-step';
import { Scope } from './target-plan.store';

const MONTHS = [0, 1, 2];
const sum = (values: (number | null)[]) => values.reduce<number>((s, v) => s + (v ?? 0), 0);
/** A quarter shown as 3 equal months, for a year that was never split by month. */
const thirds = (value: number) => {
  const each = Math.round((value / 3) * 100) / 100;
  return [each, each, Math.round((value - each * 2) * 100) / 100];
};

/**
 * Step 3 of the year plan: the 3 months of the chosen quarter. They are saved once they make the quarter (add up to it;
 * the last month of a balance is the quarter); until then the typed numbers stay on screen. Locked months keep their
 * number.
 */
@Component({
  selector: 'app-plan-month',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AdjustSheetComponent,
    PlanGridComponent,
    PlanPeriodChartComponent,
    PlanRowPickerComponent,
    ActionIconComponent,
    SplitStateComponent,
  ],
  templateUrl: './plan-period-step.html',
  styleUrls: ['./plan-cards.scss', './plan-period-step.scss', '../plan-buttons.scss'],
})
export class PlanMonthComponent extends PlanPeriodStep {
  /** Quarter on screen (0-3). */
  readonly quarter = input(0);

  protected override rowDone(kpi: PlanKpi, scope: Scope): boolean {
    return this.store.monthRowEntered(kpi, scope);
  }

  /** Months carry no source: nothing to filter. */
  protected override rowSuggested(): boolean {
    return false;
  }

  protected override wholeOfRow(row: GridRow): number | null {
    return this.quarterOf(this.kpiOf(row), this.scopeOf(row), this.quarter());
  }

  protected override startOf(): null {
    return null;
  }

  protected override readonly partsText = computed(() => this.localization.targetPlan.split.months);

  protected override readonly linkText = computed(
    () => this.localization.targetPlan.balance.monthFollows,
  );

  private quarterOf(kpi: PlanKpi, scope: Scope, q: number): number | null {
    return this.store.quartersOf(kpi, scope)[q]?.value ?? null;
  }

  // ---------------------------------------------------------------- actions

  protected override balanceActions(kpi: PlanKpi, match: (scope: Scope) => boolean): StepAction[] {
    const t = this.localization.targetPlan.balance;
    const months = this.store.monthClearCount((k, s) => k === kpi && match(s));
    return this.store.canShape()
      ? [
          { icon: 'suggest', label: t.lineToQuarter, run: () => this.fill(kpi) },
          ...(months
            ? [
                {
                  icon: 'delete' as const,
                  label: t.clear,
                  run: () => this.store.clearMonths((k, s) => k === kpi && match(s)),
                },
              ]
            : []),
        ]
      : [];
  }

  protected override fill(kpi: PlanKpi): void {
    const n = this.store.fillEmptyMonths(kpi);
    this.notifyFilled(n);
  }

  protected override clearCount(kpis: ReadonlySet<PlanKpi>, scope?: Scope): number {
    return this.store.monthClearCount(
      (k, s) => kpis.has(k) && (scope === undefined || s === scope),
    );
  }

  protected override clearLabel(count: number, name: string | null): string {
    const t = this.localization.targetPlan.monthStep;
    return (name === null ? t.clearCount : t.clearScopeCount)
      .replace('{n}', `${count}`)
      .replace('{name}', name ?? '');
  }

  protected override clear(kpis: ReadonlySet<PlanKpi>, scope?: Scope): void {
    const n = this.clearCount(kpis, scope);
    this.store.clearMonths((k, s) => kpis.has(k) && (scope === undefined || s === scope));
    this.notify.emit({
      kind: 'ok',
      text: this.localization.targetPlan.monthStep.cleared.replace('{n}', `${n}`),
    });
  }

  // ---------------------------------------------------------------- months on screen

  /** Months for a quarter that has none of its own. */
  private evenMonths(kpi: PlanKpi, scope: Scope, q: number, quarter: number): number[] {
    return isBalance(kpi)
      ? straightLine(this.store.openingOf(kpi, scope, q), [null, null, quarter], 1)
      : thirds(quarter);
  }

  /**
   * The 3 months of a quarter: the typed ones when there are some (locked months keep their number). The last month of
   * a balance is the quarter until another number is typed.
   */
  private monthsOf(kpi: PlanKpi, scope: Scope, q: number): (number | null)[] {
    const saved = this.store.monthsOf(kpi, scope);
    let months = MONTHS.map((m) => saved[q * 3 + m]?.value ?? null);
    if (!this.store.canShape() && months.every((v) => v === null)) {
      // published before the plan had months
      const quarter = this.quarterOf(kpi, scope, q);
      months = quarter === null ? months : this.evenMonths(kpi, scope, q, quarter);
    }
    const draft = this.store.monthDraft(kpi, scope, q);
    const shown = draft
      ? months.map((v, m) => (this.store.isMonthLocked(q * 3 + m + 1) ? v : draft[m]))
      : months;
    return isBalance(kpi)
      ? [...shown.slice(0, 2), shown[2] ?? this.quarterOf(kpi, scope, q)]
      : shown;
  }

  /** Months of a row; a KPI with departments shows their total. */
  private shownMonths(kpi: PlanKpi, scope: Scope, q: number): (number | null)[] {
    const scopes = this.store.quarterScopes(kpi);
    if (scope !== null || scopes[0] === null) {
      return this.monthsOf(kpi, scope, q);
    }
    const rows = scopes.map((s) => this.monthsOf(kpi, s, q));
    return MONTHS.map((m) => {
      const values = rows.map((r) => r[m]).filter((v) => v !== null);
      return values.length ? sum(values) : null;
    });
  }

  /** Month target of a past year; a third of the quarter when that year was not split by month. */
  private pastTarget(kpi: PlanKpi, scope: Scope, year: number, month: number) {
    const h = this.store.historyOf(kpi, scope).find((x) => x.year === year);
    const q = Math.floor(month / 3);
    const months = h?.targetMonths?.slice(q * 3, q * 3 + 3) ?? [];
    const quarter = h?.targetQuarters?.[q] ?? null;
    if (isBalance(kpi)) {
      const value = months[month % 3] ?? (month % 3 === 2 ? quarter : null);
      return { value, estimated: false };
    }
    return quarter === null || months.some((v) => v !== null)
      ? { value: months[month % 3] ?? null, estimated: false }
      : { value: Math.round((quarter / 3) * 100) / 100, estimated: true };
  }

  // ---------------------------------------------------------------- chart

  protected override chartTitle(): string {
    return this.localization.targetPlan.chart.byMonth;
  }

  protected override past(kpi: PlanKpi, scope: Scope, field: 'target' | 'actual') {
    const history = this.store.historyOf(kpi, scope);
    return [this.prevYear() - 1, this.prevYear()].flatMap((y) => {
      const actual = history.find((h) => h.year === y)?.actualMonths;
      return Array.from({ length: 12 }, (_, i) =>
        field === 'target' ? this.pastTarget(kpi, scope, y, i).value : (actual?.[i] ?? null),
      );
    });
  }

  protected override planned(kpi: PlanKpi, scope: Scope): (number | null)[] {
    this.store.version();
    return [0, 1, 2, 3].flatMap((q) => {
      const months = this.shownMonths(kpi, scope, q);
      const quarter = this.quarterOf(kpi, scope, q);
      return quarter === null || months.some((v) => v !== null)
        ? months
        : this.evenMonths(kpi, scope, q, quarter);
    });
  }

  protected override plannedActual(kpi: PlanKpi, scope: Scope): (number | null)[] {
    const actuals = this.store.progressOf(kpi, scope)?.actualMonths ?? [];
    return Array.from({ length: 12 }, (_, i) => actuals[i] ?? null);
  }

  // ---------------------------------------------------------------- table

  protected override readonly columns = computed<GridColumn[]>(() => {
    const t = this.localization.targetPlan;
    const q = this.quarter();
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    const plan = t.col.planFull.replace('{year}', `${this.year()}`);
    const month = (m: number) => t.col.monthN.replace('{n}', `${q * 3 + m + 1}`);
    const past = (kind: string, label: string, year: number) =>
      MONTHS.map((m) => ({
        key: `${kind}-${year}-${m}`,
        label: month(m),
        group: label.replace('{year}', `${year}`),
        width: this.numberWidth(62),
        numeric: true,
      }));
    return [
      ...this.firstColumns(),
      ...years.flatMap((y) => [
        ...past('target', t.col.targetFull, y),
        ...past('actual', t.col.actualFull, y),
      ]),
      {
        key: 'quarter',
        label: t.col.quarterN.replace('{n}', `${q + 1}`),
        group: plan,
        width: this.numberWidth(this.store.isVersion() ? 160 : 78),
        numeric: true,
        editable: true,
      },
      ...MONTHS.map((m) => ({
        key: `plan-${q}-${m}`,
        label: month(m),
        group: plan,
        // room for the link icon of a balance
        width: this.numberWidth(m === 2 && this.hasLinks() ? 128 : 108),
        numeric: true,
        editable: true,
        deltas: true,
        locked: this.store.isMonthLocked(q * 3 + m + 1),
        hint: `${t.monthStep.formulaHint}\n${t.monthStep.formulaHelp}`,
      })),
      ...this.lastColumns(),
    ];
  });

  protected override readonly cell = (row: GridRow, col: GridColumn): GridCell => {
    if (row.kind === 'note') {
      return this.shareCell(row, col);
    }
    const t = this.localization.targetPlan;
    const kpi = this.kpiOf(row);
    const scope = this.scopeOf(row);
    const q = this.quarter();
    const months = this.shownMonths(kpi, scope, q);
    const quarter = this.quarterOf(kpi, scope, q);
    const strong = this.unitOf(row) === undefined;
    const [kind, a, b] = col.key.split('-');
    switch (kind) {
      case 'target': {
        const { value, estimated } = this.pastTarget(kpi, scope, Number(a), q * 3 + Number(b));
        return {
          ...this.numberCell(value, kpi),
          title: estimated ? t.monthStep.estimated : undefined,
        };
      }
      case 'actual':
        return this.numberCell(
          this.store.historyOf(kpi, scope).find((h) => h.year === Number(a))?.actualMonths?.[
            q * 3 + Number(b)
          ],
          kpi,
        );
      case 'quarter':
        return this.wholeCell(row, 'QUARTER', q + 1);
      case 'given':
        return this.givenCell(row, months);
      case 'plan': {
        const m = Number(b);
        const month = q * 3 + m + 1;
        const locked = this.store.isMonthLocked(month);
        const edit = !this.isTotal(row) && quarter !== null && this.store.isDraft() && !locked;
        const base = this.store.historyOf(kpi, scope).find((h) => h.year === this.prevYear())
          ?.actualMonths?.[month - 1];
        const cell: GridCell = {
          ...this.periodCell(kpi, months[m], base ?? null, edit),
          strong,
          locked,
          title: locked ? t.monthStep.lockedLegend : undefined,
        };
        return this.store.versionCell(
          m === 2 ? this.lastPeriodCell(row, cell) : cell,
          kpi,
          scope,
          'MONTH',
          month,
        );
      }
      default:
        return this.commonCell(row, col);
    }
  };

  /** The part each month has in its quarter, under the departments of a KPI. */
  protected override shareCell(row: GridRow, col: GridColumn): GridCell {
    const kpi = this.kpiOf(row);
    const q = this.quarter();
    const [kind, a, b] = col.key.split('-');
    const year = Number(a);
    const values =
      kind === 'plan'
        ? this.shownMonths(kpi, null, q)
        : kind === 'target'
          ? MONTHS.map((m) => this.pastTarget(kpi, null, year, q * 3 + m).value)
          : kind === 'actual'
            ? (kpi.history.find((h) => h.year === year)?.actualMonths?.slice(q * 3, q * 3 + 3) ??
              [])
            : [];
    const part = shares(values)[Number(b)] ?? null;
    return {
      text:
        kind === 'name' ? this.localization.targetPlan.col.share : part === null ? '' : `${part}%`,
    };
  }

  protected override readonly parse = (row: GridRow, _col: GridColumn, text: string): GridParse => {
    const kpi = this.kpiOf(row);
    const scope = this.scopeOf(row);
    return this.store.read(text, kpi, scope, {
      QUY: this.quarterOf(kpi, scope, this.quarter()),
    });
  };

  /** Saves the quarters whose 3 months make them (or are all cleared); the others stay typed on screen. */
  protected override commit(changes: GridChange[]): void {
    const text = this.localization.targetPlan.monthStep;
    // the quarter comes from the column: an undo can reach a quarter that is not on screen
    const edits = new Map<string, { row: GridRow; q: number; months: (number | null)[] }>();
    for (const c of this.ofPlan(changes)) {
      const row = { id: c.rowId };
      const [, q, m] = c.colKey.split('-').map(Number);
      const key = `${c.rowId}/${q}`;
      const edit = edits.get(key) ?? {
        row,
        q,
        months: this.monthsOf(this.kpiOf(row), this.scopeOf(row), q).slice(),
      };
      edit.months[m] = c.value;
      edits.set(key, edit);
    }
    const saved: PlanMonthInput[] = [];
    let completed = false;
    for (const { row, q, months } of edits.values()) {
      const kpi = this.kpiOf(row);
      const scope = this.scopeOf(row);
      const locked = MONTHS.map((m) => this.store.isMonthLocked(q * 3 + m + 1));
      const quarter = this.quarterOf(kpi, scope, q);
      if (isBalance(kpi) && months[0] === null && months[1] === null && months[2] === quarter) {
        // only the quarter is left in its last month
        months[2] = null;
      }
      const filled = quarter !== null && months.every((v) => v !== null);
      // on screen until the server has them
      this.store.setMonthDraft(kpi, scope, q, months);
      if (
        (filled && Math.abs(wholeOf(kpi, months)! - quarter) <= 1e-6) ||
        // a version cannot leave a month without a number: cleared months wait for new ones
        (this.store.canShape() && months.every((v, m) => locked[m] || v === null))
      ) {
        completed ||= !!this.store.monthDraft(kpi, scope, q);
        saved.push({
          kpiId: kpi.kpiId,
          departmentId: scope,
          quarter: q + 1,
          months: months.map((v, m) => (locked[m] ? null : v)),
        });
      } else if (filled) {
        this.notify.emit({
          kind: 'error',
          text: (isBalance(kpi) ? text.unsavedBalance : text.unsaved).replace(
            '{total}',
            this.store.raw(quarter, kpi.unit),
          ),
        });
      }
    }
    this.store.saveMonths(saved);
    if (completed) {
      this.notify.emit({ kind: 'ok', text: text.saved.replace('{n}', `${saved.length}`) });
    }
  }
}
