import type { I18nService } from '../../../core/i18n/i18n.service';
import { AdjustKpi, AdjustPerson } from '../../../core/target-change.models';
import { CHART_COLORS } from '../plan/plan-charts.component';
import { AdjustCell, AdjustColumn, AdjustRow } from './adjust-grid.component';
import { barsCell, MINUS, textCell as text } from './adjust-cells';
import { LegendItem } from './adjust-sheet.component';
import {
  ChangeLine,
  ChangeScope,
  Figures,
  figuresOf,
  isFirst,
  leftOver,
  levelOf,
  totalOf,
} from './change-figures';
import { isEasier, Rate, rateOf } from './outlook';

type Localization = I18nService['localization'];
type Cells = Record<string, AdjustCell | undefined>;

export interface ChangeSheetText {
  readonly words: Localization['targetChange'];
  readonly progress: Localization['targetPlan']['progress'];
  readonly split: Localization['targetPlan']['split'];
  readonly number: (value: number | null, unit: string) => string;
  readonly percent: (value: number | null) => string;
  readonly unit: (unit: string) => string;
}

export const SECONDARY_COLOR = '#8b5cf6';

/** `edit`: KPIs that open to people with a box to type in. `read`: the people of one KPI, then the department. */
export type SheetMode = 'edit' | 'read';

/** A change of targets as a table: everyone's numbers of the period, then what they mean for the year or the quarter. */
export class ChangeSheet {
  constructor(
    private readonly scope: ChangeScope,
    private readonly t: ChangeSheetText,
    private readonly mode: SheetMode,
    /** The period has begun: there is an actual to compare with. */
    private readonly begun: boolean,
    /** An answered request keeps its own numbers; the year around it has moved on. */
    private readonly answered = false,
  ) {}

  // ---------------------------------------------------------------- columns

  columns(): AdjustColumn[] {
    const { words, progress: p } = this.t;
    const edit = this.mode === 'edit';
    const pick = (wide: number, narrow: number) => (edit ? wide : narrow);
    const name: AdjustColumn[] = [
      { id: 'name', label: edit ? words.col.kpi : p.employee, width: pick(300, 200), start: true },
      ...(edit ? [{ id: 'unit', label: words.col.unit, width: 102, start: true }] : []),
    ];
    const month = p.month.replace('{n}', `${this.scope.index + 1}`);
    const quarter = p.quarter.replace('{n}', `${this.scope.index + 1}`);
    const running = (period: string) =>
      this.begun ? words.running.replace('{period}', period) : period;
    switch (this.scope.kind) {
      case 'MONTH': {
        const near = { group: running(month), tint: 'near' as const };
        const year = { group: `${p.wholeYear} ${this.scope.year}` };
        return [
          ...name,
          ...(this.begun ? [{ id: 'actual', label: p.actual, width: pick(78, 66), ...near }] : []),
          ...(edit
            ? [
                { id: 'now', label: words.col.now, width: 78, ...near },
                { id: 'next', label: words.col.next, width: 108, ...near, tint: 'edit' as const },
              ]
            : [
                { id: 'target', label: p.target, width: 92, ...near },
                { id: 'diff', label: words.col.diff, width: 72, ...near },
              ]),
          ...(this.begun ? [{ id: 'rate', label: p.percent, width: 124, ...near }] : []),
          ...(this.answered
            ? []
            : [
                { id: 'yActual', label: p.actual, width: pick(80, 72), ...year },
                { id: 'forecast', label: p.forecast, width: pick(78, 72), ...year },
                { id: 'yTarget', label: p.target, width: pick(116, 104), ...year },
                { id: 'bars', label: '', width: pick(140, 116), ...year },
                { id: 'yRate', label: p.percent, width: 124, ...year },
              ]),
          ...(edit ? [{ id: 'given', label: words.col.given, width: 176, split: true }] : []),
        ];
      }
      case 'SECONDARY': {
        const primary = { group: `${p.primary} ${quarter.toLowerCase()}` };
        const extra = {
          group: `${p.secondary} ${quarter.toLowerCase()}`,
          tint: 'extra' as const,
        };
        return [
          ...name,
          { id: 'target', label: p.target, width: pick(84, 72), ...primary },
          { id: 'actual', label: p.actual, width: pick(80, 72), ...primary },
          { id: 'forecast', label: p.forecast, width: pick(80, 72), ...primary },
          { id: 'rate', label: p.percent, width: 114, ...primary },
          { id: 'bars', label: '', width: pick(210, 122) },
          { id: 'now', label: words.col.now, width: pick(86, 76), ...extra },
          { id: 'next', label: words.col.add, width: pick(108, 84), ...extra },
          { id: 'after', label: words.col.after, width: pick(76, 64), ...extra },
          { id: 'covered', label: p.forecast, width: pick(82, 74), ...extra },
          { id: 'must', label: words.col.must, width: pick(122, 112) },
        ];
      }
      default: {
        const near = { group: running(quarter), tint: 'near' as const };
        return [
          ...name,
          ...(this.begun
            ? [{ id: 'actual', label: p.actual, width: pick(110, 100), ...near }]
            : []),
          { id: 'now', label: words.col.now, width: pick(110, 100), ...near },
          {
            id: 'next',
            label: words.col.next,
            width: pick(124, 112),
            ...near,
            tint: edit ? ('edit' as const) : near.tint,
          },
          { id: 'versus', label: words.col.versus, width: 160, ...near },
          { id: 'bars', label: '', width: pick(230, 170) },
          { id: 'rate', label: p.percent, width: 150 },
        ];
      }
    }
  }

  legend(): LegendItem[] {
    const { words, progress: p } = this.t;
    const done = { label: p.actual, mark: CHART_COLORS.actual };
    const ahead = { label: p.forecast, mark: 'ahead' };
    const changed = [
      { label: words.col.next, mark: CHART_COLORS.plan },
      { label: words.nowMark, mark: 'mark' },
    ];
    switch (this.scope.kind) {
      case 'MONTH':
        return this.answered ? [] : [done, ahead, ...changed];
      case 'SECONDARY':
        return [
          done,
          ahead,
          { label: p.primary, mark: CHART_COLORS.plan },
          { label: p.secondary, mark: SECONDARY_COLOR },
        ];
      default:
        return this.begun ? [done, ...changed] : changed;
    }
  }

  // ---------------------------------------------------------------- rows

  people(kpi: AdjustKpi, lines: readonly ChangeLine[]): Map<string, Figures> {
    return new Map(lines.map((l) => [l.id, figuresOf(this.scope, kpi, l)]));
  }

  /** One row per person; `editable` puts a box where the new number goes. */
  personRows(
    kpi: AdjustKpi,
    lines: readonly ChangeLine[],
    persons: ReadonlyMap<string, AdjustPerson>,
    editable = false,
  ): AdjustRow[] {
    const figures = this.people(kpi, lines);
    const longest = Math.max(...[...figures.values()].map((f) => this.reach(f)), 0);
    return lines.map((line) => {
      const person = persons.get(line.id);
      const f = figures.get(line.id)!;
      return {
        id: `${kpi.kpiId}|${line.id}`,
        kind: 'person',
        code: person?.code ?? '',
        name: person?.name ?? '',
        out: this.asksLess(kpi, line),
        tags: person?.joinedMonth ? [{ text: this.t.words.tags.joined, tone: 'teal' }] : [],
        cells: {
          ...this.cells(kpi, f, longest),
          // nothing is added for someone on the way out
          ...(editable && (person?.active || this.scope.kind !== 'SECONDARY')
            ? { next: this.box(kpi, line, person?.name ?? '') }
            : {}),
        },
      };
    });
  }

  /** The department: the KPI row of the edit table, the last row of a request. */
  totalRow(
    kpi: AdjustKpi,
    lines: readonly ChangeLine[],
    row: Partial<AdjustRow> & Pick<AdjustRow, 'id' | 'code' | 'name'>,
    /** The branch manager has not answered an earlier request for the period. */
    waiting = false,
  ): AdjustRow {
    const f = totalOf(this.scope, kpi, [...this.people(kpi, lines).values()]);
    // numbers moving between people leave the department where it is, also while they do not add up yet
    const shown = this.scope.kind === 'MONTH' ? { ...f, to: f.from, after: f.before } : f;
    const cells = this.cells(kpi, shown, this.reach(shown));
    if (this.mode === 'edit') {
      cells['unit'] = text(this.t.unit(kpi.unit), 'muted');
    }
    delete cells['versus'];
    if (this.scope.kind === 'MONTH') {
      const left = leftOver(kpi, lines);
      const done = left === 0;
      const { split } = this.t;
      cells['given'] = {
        kind: 'split',
        text: this.num(kpi, f.to),
        state: waiting
          ? { done: false, note: this.t.words.tags.waiting }
          : {
              done,
              note: done
                ? ''
                : (left > 0 ? split.missing : split.over).replace(
                    '{n}',
                    this.num(kpi, Math.abs(left)),
                  ),
              over: !done && left < 0,
            },
      };
    }
    return { kind: 'kpi', ...row, cells };
  }

  // ---------------------------------------------------------------- cells

  private cells(kpi: AdjustKpi, f: Figures, longest: number): Cells {
    const num = (v: number | null) => this.num(kpi, v);
    const { outlook } = f;
    switch (this.scope.kind) {
      case 'MONTH': {
        const target = outlook.target + f.to - f.from;
        const known = outlook.value !== null;
        return {
          actual: text(num(f.actual)),
          now: text(num(f.from)),
          next: text(num(f.to), 'strong'),
          target: { kind: 'change', from: num(f.from), to: num(f.to) },
          diff: this.diff(kpi, f),
          rate: this.rate(f.before, f.after),
          yActual: text(known ? num(outlook.actual) : '—'),
          forecast: text(num(outlook.value)),
          yTarget: { kind: 'change', from: num(outlook.target), to: num(target) },
          bars: barsCell({
            actual: outlook.actual,
            forecast: outlook.value,
            target,
            before: f.from === f.to ? null : outlook.target,
            longest,
          }),
          yRate: this.rate(
            rateOf(kpi, outlook.target, outlook.value),
            rateOf(kpi, target, outlook.value),
          ),
        };
      }
      case 'SECONDARY':
        return {
          target: text(num(outlook.target)),
          actual: text(outlook.value === null ? '—' : num(outlook.actual)),
          forecast: text(num(outlook.value)),
          rate: this.rate(f.after, f.after),
          bars: barsCell({
            actual: outlook.actual,
            forecast: outlook.value,
            target: outlook.target,
            extra: f.to,
            longest,
          }),
          now: text(f.from ? num(f.from) : f.to ? '0' : '—'),
          next: text(
            f.to > f.from ? `+${num(f.to - f.from)}` : '—',
            f.to > f.from ? 'extra' : 'muted',
          ),
          after: text(f.to ? num(f.to) : '', 'strong'),
          covered: text(f.to ? num(f.covered) : ''),
          must: {
            kind: 'change',
            from: num(outlook.target + f.from),
            to: num(outlook.target + f.to),
          },
        };
      default:
        return {
          actual: text(num(f.actual)),
          now: text(f.first ? '—' : num(f.from)),
          next: text(f.first && !f.to ? '—' : num(f.to), 'strong'),
          versus: f.first && !f.to ? undefined : this.versus(kpi, f.to),
          bars: barsCell({
            actual: f.actual ?? 0,
            forecast: f.actual ?? 0,
            target: f.to,
            before: f.first || f.from === f.to ? null : f.from,
            longest,
          }),
          rate: this.rate(f.before, f.after),
        };
    }
  }

  /** The new number of a person; for a secondary target what is added to it. */
  private box(kpi: AdjustKpi, line: ChangeLine, name: string): AdjustCell {
    const added = this.scope.kind === 'SECONDARY';
    const value = added ? line.to - line.from : line.to;
    return {
      kind: 'input',
      value: this.isMissing(kpi, line) ? '' : this.t.number(value, kpi.unit),
      label: (added ? this.t.words.addLabel : this.t.words.nextLabel)
        .replace('{name}', name)
        .replace('{kpi}', kpi.name),
      tone: added ? 'extra' : this.asksLess(kpi, line) ? 'out' : 'typed',
    };
  }

  private diff(kpi: AdjustKpi, f: Figures): AdjustCell {
    const by = f.to - f.from;
    const shown = this.num(kpi, Math.abs(by));
    return Math.abs(by) < 1e-6
      ? text('—', 'muted')
      : text(`${by > 0 ? '+' : MINUS}${shown}`, by > 0 ? 'more' : 'out');
  }

  private versus(kpi: AdjustKpi, value: number): AdjustCell {
    const { words } = this.t;
    const level = levelOf(kpi, this.scope.index);
    const by = Math.abs(value - level);
    if (by < 1e-6) {
      return text(words.versus.same, 'muted');
    }
    const label = (value < level ? words.versus.lower : words.versus.higher).replace(
      '{n}',
      kpi.unit === '%'
        ? words.points.replace('{n}', this.t.number(by, kpi.unit))
        : this.t.number(by, kpi.unit),
    );
    return isEasier(kpi.direction, value, level)
      ? { kind: 'rate', from: '', to: label, level: 'short' }
      : text(label, 'muted');
  }

  private rate(before: Rate, after: Rate): AdjustCell | undefined {
    return after.percent === null
      ? undefined
      : {
          kind: 'rate',
          from: before.percent === null ? '' : this.t.percent(before.percent),
          to: this.t.percent(after.percent),
          level: after.level,
        };
  }

  /** The longest bar of a row. */
  private reach(f: Figures): number {
    const { outlook } = f;
    return this.scope.kind === 'MONTH'
      ? Math.max(outlook.target, outlook.target + f.to - f.from, outlook.value ?? 0)
      : this.scope.kind === 'SECONDARY'
        ? Math.max(outlook.target + f.to, outlook.value ?? 0)
        : Math.max(f.from, f.to, f.actual ?? 0);
  }

  private asksLess(kpi: AdjustKpi, line: ChangeLine): boolean {
    return this.scope.kind === 'MONTH'
      ? line.to < line.from
      : this.scope.kind === 'RATIO' &&
          !this.isMissing(kpi, line) &&
          isEasier(kpi.direction, line.to, levelOf(kpi, this.scope.index));
  }

  /** Someone new whose level of an average or ratio is still to be typed. */
  private isMissing(kpi: AdjustKpi, line: ChangeLine): boolean {
    return this.scope.kind === 'RATIO' && line.to === 0 && isFirst(kpi, line);
  }

  /** A percentage carries its sign where there is no unit column. */
  private num(kpi: AdjustKpi, value: number | null): string {
    const shown = this.t.number(value, kpi.unit);
    return this.mode === 'read' && kpi.unit === '%' && value !== null ? `${shown}%` : shown;
  }
}
