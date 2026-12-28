import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { PlanKpi, PlanQuarterInput } from '../../../core/target-plan.models';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridParse,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';
import { ActionIconComponent } from '../../../shared/ui';
import { AdjustSheetComponent } from '../adjust/adjust-sheet.component';
import { SplitStateComponent } from '../adjust/split-state.component';
import { PlanPeriodChartComponent } from './plan-charts.component';
import { PlanRowPickerComponent } from './plan-row-picker.component';
import { shares } from './plan-engine';
import { PlanPeriodStep, StepAction } from './plan-period-step';
import { sourceTone } from './plan-rows';
import { Scope } from './target-plan.store';

/** Step 2 of the year plan: the quarters of the split KPIs (the others keep the year number in every quarter). */
@Component({
  selector: 'app-plan-quarter',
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
export class PlanQuarterComponent extends PlanPeriodStep {
  protected override rowDone(kpi: PlanKpi, scope: Scope): boolean {
    return this.store.quarterDone(kpi, scope);
  }

  protected override rowSuggested(kpi: PlanKpi, scope: Scope): boolean {
    return this.store.quartersOf(kpi, scope).some((v) => v.source === 'SUGGESTED');
  }

  protected override startOf(kpi: PlanKpi, scope: Scope): number | null {
    const first = this.store.firstQuarter(kpi, scope);
    return first > 0 || this.store.isAdded(kpi, scope) ? first : null;
  }

  protected override wholeOfRow(row: GridRow): number | null {
    return this.store.yearOf(this.kpiOf(row), this.scopeOf(row));
  }

  protected override readonly partsText = computed(
    () => this.localization.targetPlan.split.quarters,
  );

  protected override readonly linkText = computed(() => {
    const t = this.localization.targetPlan.balance;
    return this.store.isVersion() ? t.yearFollows : t.quarterFollows;
  });

  // ---------------------------------------------------------------- actions

  protected override balanceActions(kpi: PlanKpi, match: (scope: Scope) => boolean): StepAction[] {
    const t = this.localization.targetPlan.balance;
    if (this.store.isVersion()) {
      const changed = this.store.replacedScopes(kpi, match);
      return changed.length
        ? [
            {
              icon: 'close',
              label: t.restore,
              run: () => this.store.restoreInEffect(kpi, changed),
            },
          ]
        : [];
    }
    return [
      { icon: 'suggest', label: t.lineToYear, run: () => this.fill(kpi) },
      { icon: 'delete', label: t.clear, run: () => this.store.clearBalance(kpi, match) },
    ];
  }

  protected override fill(kpi: PlanKpi): void {
    if (this.store.quarterScopes(kpi).some((s) => this.store.isAdded(kpi, s))) {
      this.store.suggestAdded(kpi);
      return;
    }
    this.notifyFilled(this.store.fillEmptyQuarters(kpi));
  }

  protected override clearCount(kpis: ReadonlySet<PlanKpi>, scope?: Scope): number {
    return this.store.suggestedQuarterCount(
      (k, s) => kpis.has(k) && (scope === undefined || s === scope),
    );
  }

  protected override clearLabel(count: number, name: string | null): string {
    const t = this.localization.targetPlan;
    return (name === null ? t.clearSuggestedCount : t.clearSuggestedScope)
      .replace('{n}', `${count}`)
      .replace('{name}', name ?? '');
  }

  protected override clear(kpis: ReadonlySet<PlanKpi>, scope?: Scope): void {
    const n = this.clearCount(kpis, scope);
    this.store.clearSuggestedQuarters(
      (k, s) => kpis.has(k) && (scope === undefined || s === scope),
    );
    this.notify.emit({
      kind: 'ok',
      text: this.localization.targetPlan.cleared.replace('{n}', `${n}`),
    });
  }

  // ---------------------------------------------------------------- chart

  protected override chartTitle(): string {
    return this.localization.targetPlan.chart.byQuarter;
  }

  protected override past(kpi: PlanKpi, scope: Scope, field: 'target' | 'actual') {
    const history = this.store.historyOf(kpi, scope);
    return [this.prevYear() - 1, this.prevYear()].flatMap((y) => {
      const h = history.find((x) => x.year === y);
      const values = field === 'target' ? h?.targetQuarters : h?.actualQuarters;
      return [0, 1, 2, 3].map((i) => values?.[i] ?? null);
    });
  }

  protected override planned(kpi: PlanKpi, scope: Scope): (number | null)[] {
    return this.store.quartersOf(kpi, scope).map((v) => v.value);
  }

  protected override plannedActual(kpi: PlanKpi, scope: Scope): (number | null)[] {
    const actuals = this.store.progressOf(kpi, scope)?.actualQuarters ?? [];
    return [0, 1, 2, 3].map((i) => actuals[i] ?? null);
  }

  // ---------------------------------------------------------------- table

  protected override readonly columns = computed<GridColumn[]>(() => {
    const t = this.localization.targetPlan;
    const years = this.compareTwoYears()
      ? [this.prevYear() - 1, this.prevYear()]
      : [this.prevYear()];
    const plan = t.col.planFull.replace('{year}', `${this.year()}`);
    const quarter = (i: number) => t.col.quarterN.replace('{n}', `${i + 1}`);
    return [
      ...this.firstColumns(),
      ...years.flatMap((y) =>
        [0, 1, 2, 3].map((i) => ({
          key: `actual-${y}-${i}`,
          label: quarter(i),
          group: t.col.actualFull.replace('{year}', `${y}`),
          width: this.numberWidth(66),
          numeric: true,
        })),
      ),
      {
        key: 'year',
        label: t.col.fullYear,
        group: plan,
        width: this.numberWidth(this.store.isVersion() ? 160 : 78),
        numeric: true,
        editable: true,
      },
      ...[0, 1, 2, 3].map((i) => ({
        key: `plan-${i}`,
        label: quarter(i),
        group: plan,
        // room for the link icon of a balance
        width: this.numberWidth(i === 3 && this.hasLinks() ? 128 : 108),
        numeric: true,
        editable: true,
        deltas: true,
        locked: this.store.isQuarterLocked(i + 1),
        hint: `${t.quarterFormulaHint}\n${t.quarterFormulaHelp}`,
      })),
      ...this.lastColumns(),
    ];
  });

  protected override readonly cell = (row: GridRow, col: GridColumn): GridCell => {
    if (row.kind === 'note') {
      return this.shareCell(row, col);
    }
    const kpi = this.kpiOf(row);
    const scope = this.scopeOf(row);
    const total = this.isTotal(row);
    const values = this.store.quartersOf(kpi, scope);
    const year = this.store.yearOf(kpi, scope);
    const [kind, a, b] = col.key.split('-');
    switch (kind) {
      case 'year':
        return this.wholeCell(row, 'YEAR', 1);
      case 'given':
        return this.givenCell(
          row,
          values.map((v) => v.value),
        );
      case 'actual':
        return this.numberCell(
          this.store.historyOf(kpi, scope).find((h) => h.year === Number(a))?.actualQuarters[
            Number(b)
          ],
          kpi,
        );
      case 'plan': {
        const i = Number(a);
        const value = values[i]?.value ?? null;
        const locked = this.store.isQuarterLocked(i + 1);
        const added = this.store.isAdded(kpi, scope);
        const edit = !total && (year !== null || added) && this.store.isDraft() && !locked;
        const base = this.store.historyOf(kpi, scope).find((h) => h.year === this.prevYear())
          ?.actualQuarters[i];
        const cell: GridCell = {
          ...this.periodCell(kpi, value, base ?? null, edit),
          strong: this.unitOf(row) === undefined,
          locked,
          ...(edit && value !== null ? { tone: sourceTone(values[i].source) } : {}),
        };
        return this.store.isVersion()
          ? {
              ...this.store.versionCell(cell, kpi, scope, 'QUARTER', i + 1),
              ...(added && value === null && edit
                ? {
                    // a dash once a later quarter has the first number: nothing is missing
                    text: i < this.store.firstQuarter(kpi, scope) ? '—' : '',
                    title: this.localization.targetPlan.version.added.startsIn,
                  }
                : {}),
            }
          : i === 3
            ? this.lastPeriodCell(row, cell)
            : cell;
      }
      default:
        return this.commonCell(row, col);
    }
  };

  /** The part each quarter has in its year, under the departments of a KPI. */
  protected override shareCell(row: GridRow, col: GridColumn): GridCell {
    const kpi = this.kpiOf(row);
    const [kind, a, b] = col.key.split('-');
    const parts =
      kind === 'plan'
        ? shares(kpi.quarters.map((q) => q.value))
        : kind === 'actual'
          ? shares(kpi.history.find((h) => h.year === Number(a))?.actualQuarters ?? [])
          : [];
    const part = parts[Number(kind === 'plan' ? a : b)] ?? null;
    return {
      text:
        kind === 'name' ? this.localization.targetPlan.col.share : part === null ? '' : `${part}%`,
    };
  }

  protected override readonly parse = (row: GridRow, _col: GridColumn, text: string): GridParse => {
    const kpi = this.kpiOf(row);
    const scope = this.scopeOf(row);
    return this.store.read(text, kpi, scope, { NAM: this.store.yearOf(kpi, scope) });
  };

  protected override commit(changes: GridChange[]): void {
    const rows = new Map<string, PlanQuarterInput>();
    for (const c of this.ofPlan(changes)) {
      const row = { id: c.rowId };
      const kpi = this.kpiOf(row);
      const current = this.store.quartersOf(kpi, this.scopeOf(row));
      const next = rows.get(c.rowId) ?? {
        kpiId: kpi.kpiId,
        departmentId: this.scopeOf(row),
        quarters: current.map((v) => v.value),
        sources: current.map((v) => v.source),
      };
      const i = Number(c.colKey.split('-')[1]);
      next.quarters[i] = c.value;
      next.sources![i] = c.value === null ? null : 'USER';
      rows.set(c.rowId, next);
    }
    this.store.saveQuarters([...rows.values()]);
  }
}
