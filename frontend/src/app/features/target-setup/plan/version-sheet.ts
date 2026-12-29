import type { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanDepartmentCell,
  PlanKpi,
  PlanVersionDetail,
  VersionDepartment,
  VersionKpi,
  VersionRow,
  VersionValue,
} from '../../../core/target-plan.models';
import { barsCell, MINUS, textCell as text } from '../adjust/adjust-cells';
import { AdjustCell, AdjustColumn, AdjustRow } from '../adjust/adjust-grid.component';
import { LegendItem } from '../adjust/adjust-sheet.component';
import { Rate, rateOf } from '../adjust/outlook';
import { CHART_COLORS } from './plan-charts.component';
import { Clock, forecast, Forecast } from './progress/plan-forecast';

type Localization = I18nService['localization'];

export interface VersionSheetText {
  readonly plan: Localization['targetPlan'];
  readonly change: Localization['targetChange'];
  readonly number: (value: number | null, unit: string) => string;
  readonly percent: (value: number | null) => string;
  readonly unit: (unit: string) => string;
}

/** A period whose numbers a version changes; `index` counts from 1. */
export interface ChangedPeriod {
  readonly type: 'YEAR' | 'QUARTER' | 'MONTH';
  readonly index: number;
}

export const periodCode = (p: ChangedPeriod): string =>
  p.type === 'YEAR' ? 'YEAR' : `${p.type === 'QUARTER' ? 'Q' : 'M'}${p.index}`;

const NONE: VersionValue = { value: null, applied: null, editable: false };

const valueOf = (row: VersionRow, p: ChangedPeriod): VersionValue =>
  (p.type === 'YEAR'
    ? row.year
    : (p.type === 'QUARTER' ? row.quarters : row.months)[p.index - 1]) ?? NONE;

const isChanged = (v: VersionValue): boolean => v.value !== v.applied;

/** The quarters a KPI changes; its months where they move inside a quarter; its year when nothing below moves. */
function periodsOf(kpi: VersionKpi): ChangedPeriod[] {
  const moves = (p: ChangedPeriod) =>
    [kpi.branch, ...kpi.departments].some((row) => isChanged(valueOf(row, p)));
  const below = [1, 2, 3, 4].flatMap((q): ChangedPeriod[] => {
    const quarter: ChangedPeriod = { type: 'QUARTER', index: q };
    return moves(quarter)
      ? [quarter]
      : [1, 2, 3]
          .map((m): ChangedPeriod => ({ type: 'MONTH', index: (q - 1) * 3 + m }))
          .filter(moves);
  });
  const year: ChangedPeriod = { type: 'YEAR', index: 1 };
  return below.length || !moves(year) ? below : [year];
}

const place = (p: ChangedPeriod): number =>
  p.type === 'YEAR' ? 0 : p.type === 'QUARTER' ? p.index * 10 : Math.ceil(p.index / 3) * 10 + 1;

/** Every changed period, in the order of the year. */
export function changedPeriods(version: PlanVersionDetail): ChangedPeriod[] {
  const byCode = new Map(version.kpis.flatMap(periodsOf).map((p) => [periodCode(p), p]));
  return [...byCode.values()].sort((a, b) => place(a) - place(b) || a.index - b.index);
}

export const changedKpis = (version: PlanVersionDetail): VersionKpi[] =>
  version.kpis.filter((k) => periodsOf(k).length > 0);

/** One owner of a number (the branch or a department) in the period and over the year. */
export interface VersionFigures {
  /** Nothing is in effect in the period: the KPI, the department or the quarter comes with the version. */
  readonly isNew: boolean;
  readonly from: number;
  readonly to: number;
  readonly actual: number | null;
  readonly year: { readonly from: number; readonly to: number };
  /** With the targets in effect: a new target does not change what is going to be reached. */
  readonly forecast: Forecast;
  readonly before: Rate;
  readonly after: Rate;
}

/** The changes of a version for one period: each changed KPI with its departments, then what they mean for the year. */
export class VersionSheet {
  constructor(
    private readonly version: PlanVersionDetail,
    /** The KPIs of the plan in effect. */
    private readonly plan: readonly PlanKpi[],
    readonly period: ChangedPeriod,
    private readonly clock: Clock,
    private readonly t: VersionSheetText,
  ) {}

  /** The period has begun: there is an actual to compare with. */
  get begun(): boolean {
    const { type, index } = this.period;
    const first = type === 'YEAR' ? 1 : type === 'QUARTER' ? index * 3 - 2 : index;
    return this.clock.done + (this.clock.share > 0 ? 1 : 0) >= first;
  }

  /** The KPIs with a change in the period. */
  kpis(): VersionKpi[] {
    const code = periodCode(this.period);
    const known = new Set(this.plan.map((k) => k.kpiId));
    return this.version.kpis.filter(
      (k) => known.has(k.kpiId) && periodsOf(k).some((p) => periodCode(p) === code),
    );
  }

  figures(kpi: VersionKpi, row: VersionRow): VersionFigures {
    const planned = this.plan.find((k) => k.kpiId === kpi.kpiId)!;
    const owner: PlanKpi | PlanDepartmentCell =
      planned.departments.find((d) => d.departmentId === row.departmentId) ?? planned;
    const progress = owner.progress;
    const { type, index } = this.period;
    const { value, applied } = valueOf(row, this.period);
    const actual = !this.begun
      ? null
      : type === 'YEAR'
        ? progress?.actual
        : (type === 'QUARTER' ? progress?.actualQuarters : progress?.actualMonths)?.[index - 1];
    const year = {
      from: row.year.applied ?? 0,
      to: row.year.value ?? 0,
    };
    const outlook = forecast(owner, planned, this.version.year, 0, this.clock);
    return {
      isNew: applied === null,
      from: applied ?? 0,
      to: value ?? 0,
      actual: actual ?? null,
      year,
      forecast: outlook,
      before: rateOf(planned, year.from, outlook.value),
      after: rateOf(planned, year.to, outlook.value),
    };
  }

  /** `narrow` fits a laptop, where the managers would otherwise be out of sight. */
  columns(periodName: string, narrow = false): AdjustColumn[] {
    const { version: words, progress: p } = this.t.plan;
    const { col, running } = this.t.change;
    const near = {
      group: this.begun ? running.replace('{period}', periodName) : periodName,
      tint: 'near' as const,
    };
    const year = { group: `${p.wholeYear} ${this.version.year}` };
    const pick = (wide: number, small: number) => (narrow ? small : wide);
    const number = pick(84, 62);
    return [
      { id: 'name', label: words.colKpi, width: pick(330, 236), start: true },
      { id: 'unit', label: col.unit, width: pick(104, 78), start: true },
      ...(this.begun ? [{ id: 'actual', label: p.actual, width: number, ...near }] : []),
      { id: 'now', label: col.now, width: number, ...near },
      { id: 'next', label: words.colNew, width: number, ...near, tint: 'edit' as const },
      { id: 'diff', label: col.diff, width: pick(80, 60), ...near },
      { id: 'yActual', label: p.actual, width: number, ...year },
      { id: 'forecast', label: p.forecast, width: number, ...year },
      { id: 'yTarget', label: p.target, width: pick(132, 114), ...year },
      { id: 'bars', label: '', width: pick(170, 56), ...year },
      { id: 'rate', label: p.percent, width: pick(138, 132), ...year },
      { id: 'manager', label: words.manager, width: 164, start: true },
    ];
  }

  legend(): LegendItem[] {
    const { progress: p } = this.t.plan;
    return [
      { label: p.actual, mark: CHART_COLORS.actual },
      { label: p.forecast, mark: 'ahead' },
      { label: this.t.change.col.next, mark: CHART_COLORS.plan },
      { label: this.t.change.nowMark, mark: 'mark' },
    ];
  }

  rows(open: ReadonlySet<string>): AdjustRow[] {
    return this.kpis().flatMap((kpi): AdjustRow[] => {
      const isOpen = open.has(kpi.kpiId);
      const branch = this.figures(kpi, kpi.branch);
      const head: AdjustRow = {
        id: kpi.kpiId,
        kind: 'kpi',
        code: kpi.code,
        name: kpi.name,
        open: kpi.departments.length ? isOpen : undefined,
        tags: this.tags(kpi, kpi.branch),
        cells: {
          ...this.cells(kpi, branch, this.reach(branch)),
          unit: text(this.t.unit(kpi.unit), 'muted'),
        },
      };
      if (!isOpen) {
        return [head];
      }
      const departments = kpi.departments.map((row) => ({ row, f: this.figures(kpi, row) }));
      const longest = Math.max(...departments.map((d) => this.reach(d.f)), 0);
      return [head, ...departments.map(({ row, f }) => this.departmentRow(kpi, row, f, longest))];
    });
  }

  private departmentRow(
    kpi: VersionKpi,
    row: VersionRow,
    f: VersionFigures,
    longest: number,
  ): AdjustRow {
    const department = this.version.departments.find((d) => d.departmentId === row.departmentId);
    const headcount = this.plan
      .find((k) => k.kpiId === kpi.kpiId)
      ?.departments.find((d) => d.departmentId === row.departmentId)?.headcount;
    const changed = f.from !== f.to || f.year.from !== f.year.to;
    return {
      id: `${kpi.kpiId}|${row.departmentId}`,
      kind: 'person',
      icon: 'department',
      name: department?.name ?? '',
      code: headcount ? this.t.plan.version.headcount.replace('{n}', `${headcount}`) : '',
      out: f.to < f.from,
      tags: this.tags(kpi, row),
      cells: {
        ...this.cells(kpi, f, longest),
        manager: changed && department ? this.manager(department) : text('—', 'muted'),
      },
    };
  }

  private tags(kpi: VersionKpi, row: VersionRow): AdjustRow['tags'] {
    const { newKpi, newDepartment, short } = this.t.plan.version.added;
    const added = kpi.branch.year.applied === null;
    const text =
      row === kpi.branch
        ? added && newKpi
        : !added && row.year.applied === null && row.year.value !== null && newDepartment;
    return text ? [{ text, short, tone: 'teal' }] : [];
  }

  private manager(department: VersionDepartment): AdjustCell {
    const { version: words } = this.t.plan;
    if (this.version.status === 'DRAFT') {
      return { kind: 'state', text: words.state.due, tone: 'due' };
    }
    return department.status === 'WAITING_DM'
      ? { kind: 'state', text: words.state.waiting, tone: 'wait', action: words.remind }
      : { kind: 'state', text: words.state.confirmed, tone: 'done' };
  }

  private cells(
    kpi: VersionKpi,
    f: VersionFigures,
    longest: number,
  ): Record<string, AdjustCell | undefined> {
    const num = (value: number | null) => this.t.number(value, kpi.unit);
    const by = f.to - f.from;
    return {
      actual: text(num(f.actual)),
      now: text(f.isNew ? '—' : num(f.from)),
      next: text(num(f.to), 'strong'),
      diff:
        Math.abs(by) < 1e-6
          ? text('—', 'muted')
          : text(`${by > 0 ? '+' : MINUS}${num(Math.abs(by))}`, by > 0 ? 'more' : 'out'),
      yActual: text(num(f.forecast.actual)),
      forecast: text(num(f.forecast.value)),
      yTarget: { kind: 'change', from: f.year.from ? num(f.year.from) : '—', to: num(f.year.to) },
      bars: barsCell({
        actual: f.forecast.actual ?? 0,
        forecast: f.forecast.value,
        target: f.year.to,
        before: f.year.from && f.year.from !== f.year.to ? f.year.from : null,
        longest,
      }),
      rate:
        f.after.percent === null
          ? undefined
          : {
              kind: 'rate',
              from: f.before.percent === null ? '' : this.t.percent(f.before.percent),
              to: this.t.percent(f.after.percent),
              level: f.after.level,
            },
    };
  }

  private reach(f: VersionFigures): number {
    return Math.max(f.year.from, f.year.to, f.forecast.value ?? 0);
  }
}
