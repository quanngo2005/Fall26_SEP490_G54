import { Directive, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { LegendItem } from '../adjust/adjust-sheet.component';
import { rateOf } from '../adjust/outlook';
import { SplitState } from '../adjust/split-state.component';
import { CHART_COLORS } from './plan-charts.component';
import { GridCell, GridColumn, GridNotice, GridRow } from './plan-grid.component';
import { wholeOf } from './plan-engine';
import { MoneyUnit, pctOf, percentText } from './plan-number';
import { PlanDirection } from '../../../core/target-plan.models';

/** How the tables read numbers: the stores of the branch and of the department plan. */
interface NumberFormat {
  format(value: number | null, unit: string): string;
  raw(value: number | null, unit: string): string;
  withUnit(value: number, unit: string): string;
  prefs(): { money: MoneyUnit };
}

interface Measured {
  unit: string;
  direction: PlanDirection;
}

/** A row the step draws itself; `ref` is the KPI, department or row it is about. */
export const slotRow = (slot: string, ref = ''): GridRow => ({ id: `${slot}/${ref}`, slot });
/** A slot row whose parts line up with the columns. */
export const scopeRow = (slot: string, ref: string): GridRow => ({
  ...slotRow(slot, ref),
  wide: true,
});
export const refOf = (row: GridRow) => row.id.slice(row.id.indexOf('/') + 1);

export function sourceTone(source: string | null | undefined): 'user' | 'sug' | 'imp' {
  return source === 'SUGGESTED' ? 'sug' : source === 'IMPORTED' ? 'imp' : 'user';
}

/**
 * What every plan table shares: rows that open and close, one picked row the buttons and charts follow, and the way
 * numbers read. Row ids: `kpi` for the number of a KPI, `kpi|unit` for a department or an employee under it.
 */
@Directive()
export abstract class PlanRows extends LocalizedComponent {
  protected abstract readonly store: NumberFormat;

  readonly notify = output<GridNotice>();

  /** Ids of the open rows. */
  protected readonly open = signal<ReadonlySet<string>>(new Set());
  protected readonly picked = signal<string | null>(null);
  protected readonly refOf = refOf;

  protected toggle(id: string): void {
    this.open.update((s) => {
      const next = new Set(s);
      if (!next.delete(id)) {
        next.add(id);
      }
      return next;
    });
  }

  collapseAll(): void {
    this.open.set(new Set());
  }

  /** Opens only this row and forgets the pick. */
  protected openOnly(id: string | undefined): void {
    this.picked.set(null);
    this.open.set(new Set(id ? [id] : []));
  }

  /** A click on the name of the picked row lets it go again; any other cell keeps it. */
  protected pick(event: { row: GridRow; column: GridColumn }): void {
    const again = this.picked() === event.row.id && event.column.key === 'name';
    this.picked.set(again ? null : event.row.id);
  }

  /** Department or employee of a child row; undefined for the row of the KPI itself. */
  protected unitOf(row: GridRow): string | undefined {
    return row.id.split('|')[1];
  }

  /** Department or employee picked under a KPI. */
  protected pickedUnit(kpiId: string): string | null {
    const [id, unit] = this.picked()?.split('|') ?? [];
    return id === kpiId && unit ? unit : null;
  }

  /** KPI picked under a department or an employee. */
  protected pickedKpiId(unit: string): string | null {
    const [id, of] = this.picked()?.split('|') ?? [];
    return of === unit ? id : null;
  }

  /** Rows with a title row before each KPI group. */
  protected banded<K extends { groupName: string }>(
    kpis: K[],
    rowsOf: (kpi: K) => GridRow[],
  ): GridRow[] {
    let group = '';
    return kpis.flatMap((k) => {
      const rows = rowsOf(k);
      if (k.groupName === group) {
        return rows;
      }
      group = k.groupName;
      return [{ id: `band/${group}`, band: group }, ...rows];
    });
  }

  // ---------------------------------------------------------------- numbers

  /** Width of a number column: dong and thousands of dong take more digits. */
  protected numberWidth(width: number): number {
    const money = this.store.prefs().money;
    return width + (money === 'dong' ? 48 : money === 'nghin' ? 20 : 0);
  }

  protected numberCell(value: number | null | undefined, kpi: Measured): GridCell {
    return value == null
      ? { text: '—', tone: 'na' }
      : {
          text: this.store.format(value, kpi.unit),
          raw: this.store.raw(value, kpi.unit),
          value,
          unit: kpi.unit,
        };
  }

  /** Target and result of a year that is over; `suffix` tells the years apart. */
  protected pastColumns(year: number, suffix = ''): GridColumn[] {
    const t = this.localization.targetPlan;
    const group = this.yearGroup(year);
    const width = this.numberWidth(88);
    return [
      { key: `target${suffix}`, label: t.progress.target, group, width, numeric: true },
      { key: `actual${suffix}`, label: t.progress.actual, group, width, numeric: true },
    ];
  }

  /** How well last year's target was met. */
  protected reachedColumn(year: number): GridColumn {
    const label = this.localization.targetPlan.progress.percent;
    return { key: 'reached', label, group: this.yearGroup(year), width: 80, numeric: true };
  }

  protected yearGroup(year: number): string {
    return this.localization.targetPlan.col.yearGroup.replace('{year}', `${year}`);
  }

  protected rateCell(
    kpi: Measured,
    last: { target: number | null; actual: number | null } | null | undefined,
  ): GridCell {
    const { percent, level } = rateOf(kpi, last?.target ?? 0, last?.actual ?? null);
    return percent === null
      ? { text: '—', tone: 'na' }
      : { text: percentText(Math.floor(percent * 10 + 1e-6) / 10), level };
  }

  /** The change against last year's result: bars and "+10,0%" on wide screens, only the text on narrow ones. */
  protected changeColumn(year: number): GridColumn {
    const t = this.localization.targetPlan;
    return {
      key: 'change',
      label: t.progress.gap,
      group: t.col.vsYear.replace('{year}', `${year - 1}`),
      width: 88,
      numeric: true,
      chart: {
        width: 300,
        group: t.col.compareGroup.replace('{plan}', `${year}`).replace('{past}', `${year - 1}`),
        colors: { past: CHART_COLORS.past, plan: CHART_COLORS.plan, mark: CHART_COLORS.target },
      },
    };
  }

  /** What the bars of `changeColumn` stand for. */
  protected changeLegend(year: number): LegendItem[] {
    const t = this.localization.targetPlan.col;
    return [
      { label: t.actualFull.replace('{year}', `${year - 1}`), mark: CHART_COLORS.past },
      { label: t.targetFull.replace('{year}', `${year - 1}`), mark: 'mark' },
      { label: t.planFull.replace('{year}', `${year}`), mark: CHART_COLORS.plan },
    ];
  }

  // ---------------------------------------------------------------- what was given out

  protected givenColumn(): GridColumn {
    const label = this.localization.targetPlan.split.given;
    return {
      key: 'given',
      label,
      width: this.numberWidth(this.numberWidth(176)),
      numeric: true,
      split: true,
    };
  }

  /**
   * A tick once `done`; else what `left` still has to be given, or how many of the rows below have no number yet
   * (`missing`).
   */
  protected splitState(kpi: Measured, left: number | null, done: boolean, missing = 0): SplitState {
    const t = this.localization.targetPlan.split;
    if (left !== null && Math.abs(left) > 1e-6) {
      const by = this.store.format(Math.abs(left), kpi.unit);
      return {
        done: false,
        note: (left > 0 ? t.missing : t.over).replace('{n}', by),
        over: left < 0,
      };
    }
    return { done, note: done || !missing ? '' : t.missing.replace('{n}', `${missing}`) };
  }

  /** "3/4 quý", then a tick, or what the periods (the last one of a balance) are over or short of `whole`. */
  protected partsCell(
    kpi: Measured & Parameters<typeof wholeOf>[0],
    label: string,
    parts: readonly (number | null)[],
    whole: number,
    done: boolean,
  ): GridCell {
    const filled = parts.filter((v) => v !== null).length;
    const made = wholeOf(kpi, parts);
    return {
      text: this.countText(label, filled, parts.length),
      split: this.splitState(kpi, made === null ? null : whole - made, done, parts.length - filled),
    };
  }

  /** The last period of a balance against the number it makes: taken from it, or over or short. */
  protected linkedCell(cell: GridCell, whole: number | null, hint: string): GridCell {
    if (cell.value == null || whole === null) {
      return cell;
    }
    return cell.value === whole
      ? { ...cell, linked: true, title: cell.title ?? hint }
      : { ...cell, tone: 'off' };
  }

  /** "3/4 phòng" */
  protected countText(label: string, done: number, total: number): string {
    return label.replace('{done}', `${done}`).replace('{total}', `${total}`);
  }

  /** "18/22 KPI đã chia xong" next to the title of the table. */
  protected splitSummary(done: number, total: number): string {
    return this.countText(this.localization.targetPlan.split.summary, done, total);
  }

  /** "+10,0%" against last year's result, green when it goes the right way. */
  protected changeCell(
    kpi: Measured,
    value: number | null,
    last: { target: number | null; actual: number | null } | null | undefined,
  ): GridCell {
    const base = last?.actual ?? null;
    const p = pctOf(value, base);
    const change = signedPercent(p ?? 0);
    const share = (v: number | null | undefined) => (v == null ? null : (100 * v) / base!);
    const compare = base ? { plan: share(value), target: share(last?.target) } : undefined;
    return p === null
      ? { text: '—', tone: 'na', compare }
      : {
          text: change,
          tone: change === '0%' ? 'ro' : isGood(kpi, p) ? 'ok' : 'bad',
          compare,
        };
  }

  /** What is still to split, red when more was split than there is. */
  protected leftCell(kpi: Measured, left: number | null): GridCell {
    return left !== null && Math.abs(left) > 1e-6
      ? { ...this.numberCell(left, kpi), ...(left < 0 ? { tone: 'bad' as const } : {}) }
      : this.numberCell(left === null ? null : 0, kpi);
  }

  /** A period of the plan, with its change against the same period last year. */
  protected periodCell(
    kpi: Measured,
    value: number | null,
    base: number | null,
    edit: boolean,
  ): GridCell {
    if (value === null) {
      return { text: edit ? '' : '—', value, edit, tone: edit ? 'empty' : 'na' };
    }
    const p = pctOf(value, base);
    return {
      ...this.numberCell(value, kpi),
      edit,
      tone: edit ? 'user' : 'ro',
      delta:
        p === null
          ? null
          : {
              text: `${p > 0 ? '+' : p < 0 ? '−' : ''}${Math.round(Math.abs(p))}%`,
              good: isGood(kpi, p),
            },
    };
  }

  /** Total of the selected cells, with its unit. */
  protected readonly formatTotal = (value: number, unit: string) =>
    this.store.withUnit(value, unit);

  protected notifyFilled(n: number): void {
    const t = this.localization.targetPlan;
    this.notify.emit({
      kind: 'ok',
      text: n ? t.filled.replace('{n}', `${n}`) : t.nothingToFill,
    });
  }

  // ---------------------------------------------------------------- chart

  /** "CASA tăng ròng theo quý · PGD Cổ Linh · đạt 105% năm 2025, 96% năm 2026". */
  protected chartHeading(
    title: string,
    kpi: Measured & { name: string },
    unit: string | null,
    history: { year: number; target: number | null; actual: number | null }[],
  ): string {
    const t = this.localization.targetPlan.chart;
    const reached =
      kpi.direction === 'HIGHER_BETTER'
        ? [...history]
            .sort((a, b) => a.year - b.year)
            .filter((h) => h.target && h.actual !== null)
            .slice(-2)
            .map((h) =>
              t.reachedYear
                .replace('{pct}', `${Math.round((100 * h.actual!) / h.target!)}`)
                .replace('{year}', `${h.year}`),
            )
        : [];
    return [
      title.replace('{kpi}', kpi.name),
      ...(unit === null ? [] : [unit]),
      ...(reached.length ? [t.reachedList.replace('{list}', reached.join(', '))] : []),
    ].join(' · ');
  }
}

export function signedPercent(value: number): string {
  const text = Math.abs(value).toFixed(1).replace('.', ',');
  return text === '0,0' ? '0%' : `${value > 0 ? '+' : '−'}${text}%`;
}

function isGood(kpi: Measured, change: number): boolean {
  return kpi.direction === 'LOWER_BETTER' ? change <= 0 : change >= 0;
}
