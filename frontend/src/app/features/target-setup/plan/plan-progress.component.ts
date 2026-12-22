import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import {
  PlanDepartmentCell,
  PlanHistory,
  PlanKpi,
  PlanPeriod,
  PlanVersion,
  YearPlan,
} from '../../../core/target-plan.models';
import { toShown, unitName } from './plan-number';

const percentNumber = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 });

/** A column of the progress table: the year, a quarter (1-4) or a month (1-12). */
export interface ProgressColumn {
  type: 'YEAR' | 'QUARTER' | 'MONTH';
  index: number;
  period: PlanPeriod | null;
}

/** Target and actual of one row in one column, for this year and the compared years. */
export interface ProgressCell {
  target: number | null;
  actual: number | null;
  pct: number | null;
  compare: { year: number; target: number | null; actual: number | null }[];
  unit: string;
}

/** One target and actual at a column: the year, a quarter or a month of a history-shaped record. */
export function valueAt(
  history: PlanHistory | null | undefined,
  column: ProgressColumn,
): { target: number | null; actual: number | null } {
  if (!history) {
    return { target: null, actual: null };
  }
  const i = column.index - 1;
  switch (column.type) {
    case 'YEAR':
      return { target: history.target, actual: history.actual };
    case 'QUARTER':
      return {
        target: history.targetQuarters[i] ?? null,
        actual: history.actualQuarters[i] ?? null,
      };
    default:
      return {
        target: history.targetMonths?.[i] ?? null,
        actual: history.actualMonths?.[i] ?? null,
      };
  }
}

/** Actual over target in percent (one decimal); null without a positive target or an actual. */
export const progressPct = (target: number | null, actual: number | null): number | null =>
  target !== null && target > 0 && actual !== null
    ? Math.round((actual / target) * 1000) / 10
    : null;

/**
 * BM progress of a published year plan (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 8b): every KPI with its target (KH) and
 * actual (TT) at the year, drilled down to a quarter and its months, next to the same period of the 1-2 years
 * before. Locked periods are marked; the targets of the version in effect are shown.
 */
@Component({
  selector: 'app-plan-progress',
  imports: [NgTemplateOutlet],
  templateUrl: './plan-progress.component.html',
  styleUrls: ['./plan-progress.component.scss', './plan-progress.component.part2.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanProgressComponent extends LocalizedComponent {
  readonly plan = input.required<YearPlan>();
  /** "New version": the name the BM typed. */
  readonly createVersion = output<string>();
  /** Opens the version still being made or waiting for the managers. */
  readonly openVersion = output<string>();

  protected readonly versionName = signal('');
  protected readonly openOne = computed<PlanVersion | null>(
    () =>
      this.plan().versions?.find((v) => v.status === 'DRAFT' || v.status === 'PENDING_DM') ?? null,
  );

  /** null = year level (the year and its quarters); 1-4 = that quarter and its months. */
  protected readonly quarter = signal<number | null>(null);
  protected readonly compareYears = signal<0 | 1 | 2>(1);
  protected readonly byDepartment = signal(false);
  protected readonly query = signal('');
  protected readonly statusFilter = signal<'all' | 'done' | 'low'>('all');
  protected readonly expandedKpis = signal<ReadonlySet<string>>(new Set());

  protected readonly summary = computed(() => {
    const col = this.columns()[0];
    const kpis = this.plan().kpis;
    let done = 0;
    let low = 0;
    let pctSum = 0;
    let pctCount = 0;
    for (const k of kpis) {
      const p = col ? this.cell(k, col, k.unit).pct : null;
      if (p !== null) {
        pctSum += p;
        pctCount++;
        if (p >= 100) {
          done++;
        } else {
          low++;
        }
      }
    }
    return {
      total: kpis.length,
      done,
      low,
      avgPct: pctCount ? Math.round((pctSum / pctCount) * 10) / 10 : null,
    };
  });

  protected readonly kpiGroups = computed(() => {
    const q = this.query().trim().toLowerCase();
    const filter = this.statusFilter();
    const mainCol = this.columns()[0];
    const groups: { name: string; kpis: PlanKpi[] }[] = [];
    for (const k of this.plan().kpis) {
      if (q && !`${k.code} ${k.name}`.toLowerCase().includes(q)) {
        continue;
      }
      if (filter !== 'all' && mainCol) {
        const p = this.cell(k, mainCol, k.unit).pct;
        if (filter === 'done' && (p === null || p < 100)) {
          continue;
        }
        if (filter === 'low' && (p === null || p >= 100)) {
          continue;
        }
      }
      const g = groups.find((x) => x.name === k.groupName);
      if (g) {
        g.kpis.push(k);
      } else {
        groups.push({ name: k.groupName, kpis: [k] });
      }
    }
    return groups;
  });

  protected isKpiExpanded(kpiId: string): boolean {
    return this.byDepartment() || this.expandedKpis().has(kpiId);
  }

  protected toggleKpi(kpiId: string): void {
    this.expandedKpis.update((set) => {
      const next = new Set(set);
      if (next.has(kpiId)) {
        next.delete(kpiId);
      } else {
        next.add(kpiId);
      }
      return next;
    });
  }

  protected visibleRowsOf(kpi: PlanKpi): PlanDepartmentCell[] {
    return this.isKpiExpanded(kpi.kpiId)
      ? kpi.departments.filter((d) => d.eligible || d.year.value !== null)
      : [];
  }

  protected readonly applied = computed<PlanVersion | null>(
    () => this.plan().versions?.find((v) => v.status === 'APPLIED') ?? null,
  );

  protected readonly columns = computed<ProgressColumn[]>(() => {
    const periods = this.plan().periods ?? [];
    const period = (type: ProgressColumn['type'], index: number) =>
      periods.find((p) => p.type === type && p.index === index) ?? null;
    const q = this.quarter();
    if (q === null) {
      return [
        { type: 'YEAR', index: 1, period: period('YEAR', 1) },
        ...[1, 2, 3, 4].map((i) => ({
          type: 'QUARTER' as const,
          index: i,
          period: period('QUARTER', i),
        })),
      ];
    }
    return [
      { type: 'QUARTER', index: q, period: period('QUARTER', q) },
      ...[1, 2, 3].map((m) => {
        const month = (q - 1) * 3 + m;
        return { type: 'MONTH' as const, index: month, period: period('MONTH', month) };
      }),
    ];
  });

  protected readonly departmentNames = computed(
    () => new Map(this.plan().departments.map((d) => [d.id, d.name])),
  );

  protected cell(
    row: PlanKpi | PlanDepartmentCell,
    column: ProgressColumn,
    unit: string,
  ): ProgressCell {
    const { target, actual } = valueAt(row.progress, column);
    const shownTarget = target ?? this.planned(row, column);
    const years = [...row.history].sort((a, b) => b.year - a.year).slice(0, this.compareYears());
    return {
      target: shownTarget,
      actual,
      pct: progressPct(shownTarget, actual),
      compare: years.map((h) => ({ year: h.year, ...valueAt(h, column) })),
      unit,
    };
  }

  /** The targets of the plan itself when no progress record is loaded yet. */
  private planned(row: PlanKpi | PlanDepartmentCell, column: ProgressColumn): number | null {
    const i = column.index - 1;
    switch (column.type) {
      case 'YEAR':
        return row.year.value;
      case 'QUARTER':
        return row.quarters[i]?.value ?? null;
      default:
        return row.months?.[i]?.value ?? null;
    }
  }

  protected unitLabel(unit: string): string {
    return unitName(unit, 'trieu', this.localization.targetPlan);
  }

  protected show(value: number | null, unit: string): string {
    return value === null ? '—' : toShown(value, unit, 'trieu');
  }

  protected percent(value: number): string {
    return `${percentNumber.format(value)}%`;
  }

  protected columnLabel(column: ProgressColumn): string {
    const text = this.localization.targetPlan.progress;
    switch (column.type) {
      case 'YEAR':
        return text.yearCol.replace('{year}', '' + this.plan().year);
      case 'QUARTER':
        return text.quarterCol.replace('{n}', '' + column.index);
      default:
        return text.monthCol.replace('{n}', '' + column.index);
    }
  }

  protected openQuarter(column: ProgressColumn): void {
    if (column.type === 'QUARTER' && this.quarter() === null) {
      this.quarter.set(column.index);
    }
  }

  protected setCompare(value: string): void {
    this.compareYears.set(value === '2' ? 2 : value === '0' ? 0 : 1);
  }

  protected create(): void {
    const name = this.versionName().trim();
    if (name) {
      this.createVersion.emit(name);
    }
  }

  protected rowsOf(kpi: PlanKpi): PlanDepartmentCell[] {
    return this.byDepartment() ? kpi.departments.filter((d) => d.deptYearId !== null) : [];
  }
}
