import { AdjustKpi } from '../../../core/target-change.models';
import { EmployeeRevisionChange, EmployeeRevisionKpi } from '../../../core/employee-plan.models';
import {
  AdjustCell,
  AdjustColumn,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { barsCell, textCell as text } from '../../target-setup/adjust/adjust-cells';
import { LegendItem } from '../../target-setup/adjust/adjust-sheet.component';
import { ChangeSheetText } from '../../target-setup/adjust/change-sheet';
import {
  addUp,
  Outlook,
  outlookOf,
  paceOf,
  rateOf,
  total,
} from '../../target-setup/adjust/outlook';
import { CHART_COLORS } from '../../target-setup/plan/plan-charts.component';
import { isSplit } from '../../target-setup/plan/plan-engine';
import { Clock } from '../../target-setup/plan/progress/plan-forecast';
import { EmployeeRevisionStore, RevisionLine } from './employee-revision.store';

type Cells = Record<string, AdjustCell | undefined>;

/** The numbers of an employee or of the department in the changed quarter, then in the year. */
interface Figures {
  readonly actual: number | null;
  readonly from: number;
  readonly to: number | null;
  readonly year: { readonly from: number; readonly to: number };
  readonly outlook: Outlook;
}

/** The changed numbers of the department in one quarter (1-4), given out to its employees. */
export class RevisionSheet {
  constructor(
    private readonly store: EmployeeRevisionStore,
    readonly quarter: number,
    private readonly year: number,
    private readonly clock: Clock,
    private readonly t: ChangeSheetText & {
      readonly upcoming: string;
      /** The mark of a KPI the department gets with the version. */
      readonly newKpi: string;
      readonly newKpiShort: string;
    },
  ) {}

  /** The quarter has begun: there is an actual to compare with. */
  private get begun(): boolean {
    return this.clock.done + (this.clock.share > 0 ? 1 : 0) >= this.quarter * 3 - 2;
  }

  columns(): AdjustColumn[] {
    const { words, progress: p, upcoming } = this.t;
    const near = {
      group: (this.begun ? words.running : upcoming).replace(
        '{period}',
        p.quarter.replace('{n}', `${this.quarter}`),
      ),
      tint: 'near' as const,
    };
    const year = { group: `${p.wholeYear} ${this.year}` };
    return [
      { id: 'name', label: words.col.kpi, width: 300, start: true },
      { id: 'unit', label: words.col.unit, width: 102, start: true },
      { id: 'actual', label: p.actual, width: 84, ...near },
      { id: 'now', label: words.col.now, width: 84, ...near },
      { id: 'next', label: words.col.next, width: 108, ...near, tint: 'edit' },
      { id: 'yActual', label: p.actual, width: 84, ...year },
      { id: 'forecast', label: p.forecast, width: 84, ...year },
      { id: 'yTarget', label: p.target, width: 128, ...year },
      { id: 'bars', label: '', width: 190, ...year },
      { id: 'yRate', label: p.percent, width: 128, ...year },
      { id: 'given', label: words.col.given, width: 190, split: true },
    ];
  }

  legend(): LegendItem[] {
    const { words, progress: p } = this.t;
    return [
      { label: p.actual, mark: CHART_COLORS.actual },
      { label: p.forecast, mark: 'ahead' },
      { label: words.col.next, mark: CHART_COLORS.plan },
      { label: words.nowMark, mark: 'mark' },
    ];
  }

  /** A KPI with its employees once `open`; `editable` puts a box where the new numbers go. */
  rows(kpi: EmployeeRevisionKpi, open: boolean, editable: boolean): AdjustRow[] {
    const people = this.store
      .lines(kpi, this.quarter)
      .map((line) => ({ line, f: this.figures(kpi, line) }));
    const whole = this.department(
      kpi,
      people.map((p) => p.f),
    );
    const head: AdjustRow = {
      id: kpi.kpiId,
      kind: 'kpi',
      code: kpi.code,
      name: kpi.name,
      open,
      tags: this.tags(kpi.isNew),
      cells: {
        ...this.cells(kpi, whole, this.reach(whole)),
        unit: text(this.t.unit(kpi.unit), 'muted'),
        given: this.given(kpi),
      },
    };
    if (!open) {
      return [head];
    }
    const longest = Math.max(...people.map((p) => this.reach(p.f)));
    return [
      head,
      ...people.map(({ line, f }): AdjustRow => {
        const cells = this.cells(kpi, f, longest);
        return {
          id: `${kpi.kpiId}|${line.employee.employeeId}`,
          kind: 'person',
          code: line.employee.code,
          name: line.employee.name,
          out: this.store.isEasy(kpi, this.quarter, line),
          cells: editable ? { ...cells, next: this.box(kpi, line) } : cells,
        };
      }),
      ...(editable
        ? [{ id: `${kpi.kpiId}|actions`, kind: 'actions' as const, code: '', name: '', cells: {} }]
        : []),
    ];
  }

  /** A number of the department that no employee has a part of. */
  changeRow(change: EmployeeRevisionChange): AdjustRow {
    const num = (v: number) => this.t.number(v, change.unit);
    return {
      id: change.kpiId,
      kind: 'kpi',
      code: change.kpiCode,
      name: change.kpiName,
      open: null,
      tags: this.tags(change.isNew),
      cells: {
        unit: text(this.t.unit(change.unit), 'muted'),
        now: text(change.isNew ? '—' : num(change.oldValue)),
        next: text(num(change.newValue), 'strong'),
      },
    };
  }

  private tags(isNew: boolean | undefined): AdjustRow['tags'] {
    return isNew ? [{ text: this.t.newKpi, short: this.t.newKpiShort, tone: 'teal' }] : [];
  }

  // ---------------------------------------------------------------- numbers

  private numbersOf(kpi: EmployeeRevisionKpi): AdjustKpi | undefined {
    return this.store.numbers()?.kpis.find((k) => k.kpiId === kpi.kpiId);
  }

  private figures(kpi: EmployeeRevisionKpi, line: RevisionLine): Figures {
    const { employee } = line;
    const people = this.numbersOf(kpi)?.people ?? [];
    const person = people.find((p) => p.employeeId === employee.employeeId);
    return {
      actual: person?.quarterActuals[this.quarter - 1] ?? null,
      from: line.from,
      to: line.to,
      year: { from: employee.year, to: this.store.yearOf(kpi, employee) },
      outlook: outlookOf(kpi, person, this.year, 0, this.clock, paceOf(people)),
    };
  }

  /** The employees together: added up, or on average for an average or ratio. */
  private department(kpi: EmployeeRevisionKpi, people: readonly Figures[]): Figures {
    const { oldValue, newValue } = kpi.quarters.find((q) => q.index === this.quarter)!;
    const together = (values: number[]) =>
      !values.length ? null : isSplit(kpi) ? total(values) : total(values) / values.length;
    const known = people.map((p) => p.outlook).filter((o) => o.value !== null);
    return {
      actual: together(people.flatMap((p) => (p.actual === null ? [] : [p.actual]))),
      from: oldValue,
      to: newValue,
      year: { from: kpi.oldYear, to: kpi.newYear },
      outlook: isSplit(kpi)
        ? addUp(people.map((p) => p.outlook))
        : {
            target: kpi.oldYear,
            actual: together(known.map((o) => o.actual)) ?? 0,
            value: together(known.map((o) => o.value!)),
            speed: null,
          },
    };
  }

  // ---------------------------------------------------------------- cells

  private cells(kpi: EmployeeRevisionKpi, f: Figures, longest: number): Cells {
    const num = (v: number | null) => this.t.number(v, kpi.unit);
    const { year, outlook } = f;
    const before = rateOf(kpi, year.from, outlook.value);
    const after = rateOf(kpi, year.to, outlook.value);
    // an average has no result yet where a total has 0
    const hasActual = outlook.value !== null || kpi.aggregationType === 'SUM';
    return {
      actual: text(this.begun ? num(f.actual) : '—'),
      now: text(kpi.isNew ? '—' : num(f.from)),
      next: text(f.to === null ? '—' : num(f.to), 'strong'),
      yActual: text(hasActual ? num(outlook.actual) : '—'),
      forecast: text(num(outlook.value)),
      yTarget: { kind: 'change', from: kpi.isNew ? '—' : num(year.from), to: num(year.to) },
      bars: barsCell({
        actual: outlook.actual,
        forecast: outlook.value ?? outlook.actual,
        target: year.to,
        before: kpi.isNew || year.from === year.to ? null : year.from,
        longest,
      }),
      yRate:
        after.percent === null
          ? text('—', 'muted')
          : {
              kind: 'rate',
              from: before.percent === null ? '' : this.t.percent(before.percent),
              to: this.t.percent(after.percent),
              level: after.level,
            },
    };
  }

  private box(kpi: EmployeeRevisionKpi, line: RevisionLine): AdjustCell {
    return {
      kind: 'input',
      value: line.to === null ? '' : this.t.number(line.to, kpi.unit),
      label: this.t.words.nextLabel
        .replace('{name}', line.employee.name)
        .replace('{kpi}', kpi.name),
      tone: this.store.isEasy(kpi, this.quarter, line)
        ? 'out'
        : line.typed || line.to === null
          ? 'typed'
          : 'suggested',
    };
  }

  /** What was given out of the department's number; for an average or ratio, how many have theirs. */
  private given(kpi: EmployeeRevisionKpi): AdjustCell {
    const { split } = this.t;
    const lines = this.store.lines(kpi, this.quarter);
    const done = this.store.isDone(kpi, this.quarter);
    if (isSplit(kpi)) {
      const sum = total(lines.map((l) => l.to));
      const left = this.store.left(kpi, this.quarter);
      const over = left < 0;
      return {
        kind: 'split',
        text: this.t.number(sum, kpi.unit),
        state: {
          done,
          note: (over ? split.over : split.missing).replace(
            '{n}',
            this.t.number(Math.abs(left), kpi.unit),
          ),
          over,
        },
      };
    }
    const has = lines.filter((l) => l.to !== null).length;
    return {
      kind: 'split',
      text: split.people.replace('{done}', `${has}`).replace('{total}', `${lines.length}`),
      state: {
        done,
        note:
          has < lines.length ? split.missing.replace('{n}', `${lines.length - has}`) : split.easier,
      },
    };
  }

  /** The longest bar of a row. */
  private reach({ year, outlook }: Figures): number {
    return Math.max(year.from, year.to, outlook.value ?? outlook.actual);
  }
}
