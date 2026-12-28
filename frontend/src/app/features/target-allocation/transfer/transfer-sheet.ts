import { EmployeeTransferKpi, EmployeeTransferPerson } from '../../../core/employee-plan.models';
import type { I18nService } from '../../../core/i18n/i18n.service';
import { EmployeeNumbers } from '../../../core/target-change.models';
import {
  AdjustCell,
  AdjustColumn,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { banded, barsCell, MINUS, textCell as text } from '../../target-setup/adjust/adjust-cells';
import {
  addUp,
  isMet,
  Outlook,
  outlookOf,
  paceOf,
  rateOf,
  total,
} from '../../target-setup/adjust/outlook';
import { isBalance, wholeOf } from '../../target-setup/plan/plan-engine';
import { Scope } from '../../target-setup/plan/progress/plan-forecast';
import { EmployeeTransferStore } from './employee-transfer.store';
import { PersonCard } from './transfer-people.component';

type Localization = I18nService['localization'];

/** Labels and number formats of the page. */
export interface SheetText {
  readonly text: Localization['employeePlan']['transfer'];
  readonly progress: Localization['targetPlan']['progress'];
  readonly split: Localization['targetPlan']['split'];
  readonly number: (value: number | null, unit: string) => string;
  readonly percent: (value: number | null) => string;
  readonly unit: (unit: string) => string;
  readonly month: (month: number) => string;
  readonly date: (iso: string) => string;
}

/** The transfer as it is shown: the cards of the people and the rows of the two tables. */
export class TransferSheet {
  constructor(
    private readonly store: EmployeeTransferStore,
    private readonly t: SheetText,
    private readonly scope: Scope,
  ) {}

  // ---------------------------------------------------------------- people

  cards(): { from: PersonCard; to: PersonCard[] } | null {
    const leaver = this.store.leaver();
    return leaver
      ? {
          from: this.card(leaver),
          to: this.store.receivers().map((e) => this.card(e)),
        }
      : null;
  }

  /** Hands over because HR moves them to another department. */
  private moves(e: EmployeeTransferPerson): boolean {
    return this.store.data()?.reasonType === 'DEPARTMENT_CHANGE' && !!e.movesTo;
  }

  private card(e: EmployeeTransferPerson): PersonCard {
    const { cards } = this.t.text;
    const out = e.id === this.store.leaver()?.id;
    const results = this.store.kpis().flatMap((kpi) => {
      const now = this.outlook(kpi, e.id);
      const before = rateOf(kpi, now.target, now.value);
      return before.level === null
        ? []
        : [
            {
              before,
              after: rateOf(kpi, this.newTarget(kpi, e.id, now), this.valueAfter(kpi, e.id, now)),
            },
          ];
    });
    const takes = this.store.picked().filter((k) => this.store.takes(k, e.id));
    return {
      id: e.id,
      code: e.code,
      name: e.name,
      note: e.joinedMonth ? cards.joined.replace('{n}', `${e.joinedMonth}`) : null,
      tagIcon: out && this.moves(e) ? 'department' : undefined,
      tag: out
        ? this.store.stays()
          ? cards.out
          : this.moves(e)
            ? cards.moves
                .replace('{department}', e.movesTo!)
                .replace('{date}', this.t.date(e.movesOn!))
            : cards.leaving
        : takes.length
          ? cards.receives.replace('{n}', `${takes.length}`)
          : null,
      before: results.filter((r) => isMet(r.before)).length,
      after: results.filter((r) => isMet(r.after)).length,
      count: results.length,
    };
  }

  // ---------------------------------------------------------------- primary targets

  primaryColumns(columns: readonly number[]): AdjustColumn[] {
    const { col } = this.t.text;
    const p = this.t.progress;
    const months = this.store.data()?.months ?? [];
    const year = this.scope === 0 ? p.wholeYear : p.quarter.replace('{n}', `${this.scope}`);
    return [
      { id: 'name', label: col.kpi, width: 320, start: true },
      { id: 'unit', label: col.unit, width: 108, start: true },
      ...columns.flatMap((i): AdjustColumn[] => {
        const month = months[i];
        const running = month.state === 'CURRENT';
        const group = running
          ? this.t.text.running.replace('{n}', `${month.index}`)
          : this.t.month(month.index);
        const near = { group, tint: 'near' as const };
        return [
          ...(running ? [{ id: `a${i}`, label: p.actual, width: 70, ...near }] : []),
          { id: `t${i}`, label: p.target, width: 130, ...near },
          { id: `m${i}`, label: col.moves, width: 100, group, tint: 'edit' },
        ];
      }),
      { id: 'actual', label: p.actual, width: 74, group: year },
      { id: 'forecast', label: p.forecast, width: 72, group: year },
      { id: 'target', label: p.target, width: 116, group: year },
      { id: 'bars', label: '', width: columns.length > 1 ? 130 : 190, group: year },
      { id: 'rate', label: p.percent, width: 138, group: year },
      { id: 'given', label: col.given, width: 176, split: true },
    ];
  }

  primaryRows(
    kpis: readonly EmployeeTransferKpi[],
    opened: ReadonlySet<string>,
    columns: readonly number[],
  ): AdjustRow[] {
    return banded(kpis, (kpi) => {
      const open = opened.has(kpi.kpiId);
      const people = this.peopleOf(kpi);
      return [
        this.kpiRow(kpi, open, columns),
        ...(open ? people.map((id) => this.personRow(kpi, id, people, columns)) : []),
        ...(open && this.store.isPicked(kpi)
          ? [
              {
                id: `${kpi.kpiId}|actions`,
                kind: 'actions' as const,
                code: '',
                name: '',
                cells: {},
              },
            ]
          : []),
      ];
    });
  }

  private kpiRow(kpi: EmployeeTransferKpi, open: boolean, columns: readonly number[]): AdjustRow {
    const { store, t } = this;
    const all = kpi.people.map((p) => ({ id: p.employeeId, now: this.outlook(kpi, p.employeeId) }));
    const now = addUp(all.map((p) => p.now));
    const after = addUp(all.map((p) => ({ ...p.now, value: this.valueAfter(kpi, p.id, p.now) })));
    const moves = store.moves(kpi);
    const picked = store.isPicked(kpi);
    const cells: Record<string, AdjustCell | undefined> = {
      unit: text(t.unit(kpi.unit), 'muted'),
      actual: text(t.number(now.actual, kpi.unit)),
      forecast: text(t.number(after.value, kpi.unit)),
      target: text(t.number(now.target, kpi.unit)),
      bars: barsCell({
        actual: now.actual,
        forecast: after.value,
        target: now.target,
        longest: now.target,
      }),
      rate: this.rate(kpi, now, now.target, after.value),
      given: picked ? this.givenCell(kpi, moves) : undefined,
    };
    for (const i of columns) {
      const month = (store.data()?.months[i].index ?? 1) - 1;
      cells[`t${i}`] = text(t.number(total(kpi.people.map((p) => p.months[month])), kpi.unit));
      cells[`a${i}`] = text(t.number(total(kpi.people.map((p) => p.actuals[month])), kpi.unit));
      cells[`m${i}`] = picked ? text(t.number(moves[i], kpi.unit), 'strong') : undefined;
    }
    const able = store.canGive(kpi);
    return {
      id: kpi.kpiId,
      kind: 'kpi',
      code: kpi.code,
      name: kpi.name,
      open,
      checked: picked,
      locked: !store.stays() || !able,
      tags: kpi.receivers.length ? [] : [{ text: t.text.tags.nobody, tone: 'amber' }],
      cells,
    };
  }

  private personRow(
    kpi: EmployeeTransferKpi,
    id: string,
    people: readonly string[],
    columns: readonly number[],
  ): AdjustRow {
    const { store, t } = this;
    const person = store.person(id);
    const out = id === store.leaver()?.id;
    const takes = kpi.receivers.some((r) => r.employeeId === id);
    const numbers = kpi.people.find((p) => p.employeeId === id);
    const now = this.outlook(kpi, id);
    const target = this.newTarget(kpi, id, now);
    const value = this.valueAfter(kpi, id, now);
    const longest = Math.max(
      ...people.map((p) => {
        const o = this.outlook(kpi, p);
        return Math.max(o.target, this.newTarget(kpi, p, o), o.value ?? 0);
      }),
    );
    const change = store.change(kpi, id);
    const shown = (v: number | null) => t.number(v, kpi.unit);
    const known = now.value !== null;
    const cells: Record<string, AdjustCell | undefined> = {
      actual: text(known ? shown(now.actual) : '—'),
      forecast: text(shown(value)),
      target: { kind: 'change', from: shown(now.target), to: shown(target) },
      bars: barsCell({
        actual: now.actual,
        forecast: value,
        target,
        before: target === now.target ? null : now.target,
        longest,
      }),
      rate: this.rate(kpi, now, target, value),
    };
    for (const i of columns) {
      const month = store.data()?.months[i].index ?? 1;
      const own = numbers?.months[month - 1] ?? 0;
      cells[`a${i}`] = text(shown(numbers?.actuals[month - 1] ?? 0));
      cells[`t${i}`] = { kind: 'change', from: shown(own), to: shown(own + (change[i] ?? 0)) };
      cells[`m${i}`] = out
        ? this.leaves(kpi, person?.name ?? '', i, month)
        : takes && store.isPicked(kpi) && store.canTake(id, month)
          ? {
              kind: 'input',
              value: shown(change[i] ?? 0),
              label: t.text.takeLabel
                .replace('{name}', person?.name ?? '')
                .replace('{period}', t.month(month)),
              tone: store.isTyped(kpi, id, i) ? 'typed' : 'suggested',
            }
          : undefined;
    }
    return {
      id: `${kpi.kpiId}|${id}`,
      kind: 'person',
      code: person?.code ?? '',
      name: person?.name ?? '',
      out,
      tags: out
        ? [{ text: t.text.tags.out, tone: 'amber' }]
        : person?.joinedMonth
          ? [{ text: t.text.tags.joined, tone: 'teal' }]
          : [],
      cells,
    };
  }

  /** What leaves: typed by the manager for someone who stays, given for someone who leaves. */
  private leaves(
    kpi: EmployeeTransferKpi,
    name: string,
    i: number,
    month: number,
  ): AdjustCell | undefined {
    if (!this.store.isPicked(kpi)) {
      return undefined;
    }
    const moved = this.store.moves(kpi)[i] ?? 0;
    const shown = `${moved ? MINUS : ''}${this.t.number(moved, kpi.unit)}`;
    return this.store.stays()
      ? {
          kind: 'input',
          value: shown,
          label: this.t.text.moveLabel
            .replace('{name}', name)
            .replace('{period}', this.t.month(month)),
          tone: 'out',
        }
      : text(shown, 'out');
  }

  // ---------------------------------------------------------------- secondary targets

  secondaryColumns(i: number): AdjustColumn[] {
    const { col } = this.t.text;
    const p = this.t.progress;
    const quarter = this.store.data()?.quarters[i]?.index ?? 1;
    return [
      { id: 'name', label: col.kpi, width: 350, start: true },
      { id: 'unit', label: col.unit, width: 110, start: true },
      { id: 'own', label: p.secondary, width: 130 },
      { id: 'moves', label: col.moves, width: 110, tint: 'extra' },
      { id: 'next', label: col.next, width: 100, tint: 'extra' },
      { id: 'actual', label: p.actual, width: 110 },
      { id: 'both', label: col.both.replace('{n}', `${quarter}`), width: 190 },
      { id: 'given', label: col.given, width: 176, split: true },
    ];
  }

  secondaryRows(i: number): AdjustRow[] {
    const { store, t } = this;
    const quarter = store.data()?.quarters[i]?.index ?? 1;
    const leaver = store.leaver();
    const drop = store.secondaryMode() === 'DROP';
    return store
      .picked()
      .filter((k) => store.leavesSecondary(k))
      .flatMap((kpi) => {
        const shown = (v: number) => t.number(v, kpi.unit);
        const lines = [leaver?.id ?? '', ...kpi.receivers.map((r) => r.employeeId)].map((id) => {
          const out = id === leaver?.id;
          const own = out
            ? (kpi.secondary?.[i] ?? 0)
            : (kpi.secondaryReceivers.find((r) => r.employeeId === id)?.current[i] ?? 0);
          const change = out
            ? -(kpi.secondaryMoves?.[i] ?? 0)
            : drop
              ? 0
              : (store.givenSecondary(kpi, id)[i] ?? 0);
          const now = outlookOf(
            kpi,
            kpi.people.find((p) => p.employeeId === id),
            store.data()?.year ?? 0,
            quarter as Scope,
            store.clock(),
            paceOf(kpi.people),
          );
          const primary = now.target + this.changeIn(kpi, id, quarter as Scope);
          // the actual fills the primary target first
          const done = Math.min(own, Math.max(0, now.actual - now.target));
          return {
            id,
            out,
            own,
            change,
            done,
            before: now.target + own,
            after: primary + own + change,
          };
        });
        const sum = (of: (l: (typeof lines)[number]) => number) => total(lines.map(of));
        const head: AdjustRow = {
          id: `${kpi.kpiId}*`,
          kind: 'kpi',
          code: kpi.code,
          name: kpi.name,
          cells: {
            unit: text(t.unit(kpi.unit), 'muted'),
            own: text(shown(sum((l) => l.own))),
            moves: text(shown(kpi.secondaryMoves?.[i] ?? 0), 'strong'),
            next: text(shown(sum((l) => l.own + l.change)), 'strong'),
            actual: text(shown(sum((l) => l.done))),
            given: drop ? undefined : this.givenCell(kpi, kpi.secondaryMoves ?? [], true),
          },
        };
        return [
          head,
          ...lines.map((l): AdjustRow => {
            const person = store.person(l.id);
            return {
              id: `${kpi.kpiId}|${l.id}`,
              kind: 'person',
              code: person?.code ?? '',
              name: person?.name ?? '',
              out: l.out,
              tags: l.out ? [{ text: t.text.tags.out, tone: 'amber' }] : [],
              cells: {
                own: text(shown(l.own)),
                moves: l.out
                  ? text(`${l.change ? MINUS : ''}${shown(-l.change)}`, 'out')
                  : drop
                    ? undefined
                    : {
                        kind: 'input',
                        value: shown(l.change),
                        label: t.text.takeLabel
                          .replace('{name}', person?.name ?? '')
                          .replace('{period}', t.progress.secondary),
                        tone: 'extra',
                      },
                next: text(shown(l.own + l.change), 'strong'),
                actual: text(shown(l.done)),
                both: { kind: 'change', from: shown(l.before), to: shown(l.after) },
              },
            };
          }),
        ];
      });
  }

  // ---------------------------------------------------------------- shared

  /** The leaver first, then who can take it, then whoever else holds the KPI. */
  private peopleOf(kpi: EmployeeTransferKpi): string[] {
    const ids = [
      this.store.leaver()?.id ?? '',
      ...kpi.receivers.map((r) => r.employeeId),
      ...kpi.people.map((p) => p.employeeId),
    ];
    return [...new Set(ids)];
  }

  private outlook(kpi: EmployeeTransferKpi, id: string, until = 12): Outlook {
    const person = kpi.people.find((p) => p.employeeId === id);
    return outlookOf(
      kpi,
      person && until < 12 ? withoutMonthsAfter(person, until) : person,
      this.store.data()?.year ?? 0,
      this.scope,
      this.store.clock(),
      paceOf(kpi.people, until),
    );
  }

  /** The change of a target within the year or a quarter. */
  private changeIn(kpi: EmployeeTransferKpi, id: string, scope: Scope): number {
    const change = this.store.change(kpi, id);
    const months = this.store.data()?.months ?? [];
    if (isBalance(kpi)) {
      return change[months.findIndex((m) => m.index === (scope || 4) * 3)] ?? 0;
    }
    return total(
      months.map((m, i) => (scope === 0 || Math.ceil(m.index / 3) === scope ? change[i] : 0)),
    );
  }

  private newTarget(kpi: EmployeeTransferKpi, id: string, now: Outlook): number {
    return now.target + this.changeIn(kpi, id, this.scope);
  }

  /**
   * Someone who leaves brings nothing more, someone who changes departments goes on until that day; everybody else
   * brings what they do now. A balance goes with its target, to whoever takes it.
   */
  private valueAfter(kpi: EmployeeTransferKpi, id: string, now: Outlook): number | null {
    const leaver = this.store.leaver();
    if (isBalance(kpi)) {
      const from = this.outlook(kpi, leaver?.id ?? '');
      const moved = this.changeIn(kpi, id, this.scope);
      return moved && from.value !== null && from.target > 0
        ? (now.value ?? 0) + (moved * from.value) / from.target
        : now.value;
    }
    if (this.store.stays() || id !== leaver?.id) {
      return now.value;
    }
    return this.moves(leaver)
      ? this.outlook(kpi, id, monthsBefore(leaver.movesOn!, this.store.data()?.year ?? 0)).value
      : now.actual;
  }

  private rate(
    kpi: EmployeeTransferKpi,
    now: Outlook,
    target: number,
    value: number | null,
  ): AdjustCell {
    const before = rateOf(kpi, now.target, now.value);
    const after = rateOf(kpi, target, value);
    return {
      kind: 'rate',
      from: before.percent === null ? '' : this.t.percent(before.percent),
      to: this.t.percent(after.percent),
      level: after.level,
    };
  }

  /** What is given away of what moves. */
  private givenCell(
    kpi: EmployeeTransferKpi,
    moves: readonly number[],
    secondary = false,
  ): AdjustCell | undefined {
    if (!moves.some((v) => v > 0)) {
      return undefined;
    }
    const sum = wholeOf(
      kpi,
      moves.map((_, i) => this.store.taken(kpi, i, secondary)),
    );
    const lefts = moves.map((_, i) => this.store.left(kpi, i, secondary));
    const done = lefts.every((v) => v === 0);
    // one month short and another one over can add up: the first that is wrong is named
    const left = wholeOf(kpi, lefts) || (lefts.find((v) => v !== 0) ?? 0);
    const shown = (v: number) => this.t.number(v, kpi.unit);
    return {
      kind: 'split',
      text: shown(sum ?? 0),
      state: {
        done,
        note: done
          ? ''
          : (left > 0 ? this.t.split.missing : this.t.split.over).replace(
              '{n}',
              shown(Math.abs(left)),
            ),
        over: left < 0,
      },
    };
  }
}

/** Months of the plan year (0-12) before a day. */
function monthsBefore(day: string, year: number): number {
  const [y, month] = day.split('-').map(Number);
  return y > year ? 12 : y < year ? 0 : month - 1;
}

/** The numbers of a person who works on them for the first `count` months only. */
function withoutMonthsAfter(person: EmployeeNumbers, count: number): EmployeeNumbers {
  const gone = person.months.map((v, i) => (i < count ? 0 : (v ?? 0)));
  return {
    ...person,
    year: (person.year ?? 0) - total(gone),
    quarters: person.quarters.map((v, q) => (v ?? 0) - total(gone.slice(q * 3, q * 3 + 3))),
    months: person.months.map((v, i) => (i < count ? v : 0)),
  };
}
