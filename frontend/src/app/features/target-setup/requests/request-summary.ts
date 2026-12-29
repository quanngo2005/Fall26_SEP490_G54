import { AdjustKpi, TargetChangeRequest } from '../../../core/target-change.models';
import { ActionIconName } from '../../../shared/ui';
import { ChangeSheetText } from '../adjust/change-sheet';
import {
  ChangeScope,
  coveredRate,
  Figures,
  levelOf,
  pointsBetween,
  totalOf,
} from '../adjust/change-figures';
import { isEasier, isMet, Rate } from '../adjust/outlook';
import { Level } from '../plan/progress/plan-forecast';

/** One of the four numbers a request is judged by. */
export interface SummaryItem {
  readonly icon: ActionIconName;
  readonly label: string;
  /** Shown before `value` when the request changes it. */
  readonly before?: string;
  readonly value: string;
  /** "/ 32" after the value. */
  readonly of?: string;
  readonly level?: Level | null;
  readonly rate?: string;
  readonly note?: string;
  readonly extra?: boolean;
}

type Person = Figures & { readonly id: string };

/** What the request does to the department and to whoever it helps most. */
export function summaryOf(
  request: TargetChangeRequest,
  kpi: AdjustKpi,
  scope: ChangeScope,
  figures: ReadonlyMap<string, Figures>,
  period: string,
  t: ChangeSheetText,
): SummaryItem[] {
  const d = t.words.detail;
  const people: Person[] = [...figures].map(([id, f]) => ({ ...f, id }));
  const all = totalOf(scope, kpi, people);
  const name = (id: string) => request.lines.find((l) => l.employeeId === id)?.employeeName ?? '';
  const num = (v: number | null) =>
    `${t.number(v, kpi.unit)}${kpi.unit === '%' && v !== null ? '%' : ''}`;
  const at = (text: string) => text.replace('{period}', period.toLowerCase());
  const rate = (r: Rate) => (r.percent === null ? undefined : t.percent(r.percent));

  if (request.kind === 'SECONDARY') {
    const covered = coveredRate(all);
    return [
      {
        icon: 'lock',
        label: at(d.department),
        value: num(all.outlook.target),
        note: d.kept,
      },
      {
        icon: 'chart',
        label: at(d.forecast),
        value: num(all.outlook.value),
        rate: rate(all.after),
        level: all.after.level,
        note: d.done.replace('{value}', num(all.outlook.actual)),
      },
      {
        icon: 'layers',
        label: d.secondary,
        before: num(all.from),
        value: num(all.to),
        extra: true,
        note: d.added.replace('{value}', num(all.to - all.from)),
      },
      {
        icon: 'trend',
        label: d.covered,
        value: num(all.covered),
        of: num(all.to),
        rate: covered === null ? undefined : t.percent(covered),
        level: covered === null ? null : covered >= 100 ? 'met' : covered >= 90 ? 'short' : 'far',
      },
    ];
  }

  const level = levelOf(kpi, scope.index);
  const target = request.kind === 'RATIO' ? level : all.from;
  const helped = people.reduce<Person | null>(
    (best, p) =>
      p.from !== p.to && (pointsBetween(p.before, p.after) ?? 0) > gain(best) ? p : best,
    null,
  );
  const common: SummaryItem[] = [
    { icon: 'lock', label: at(d.department), value: num(target), note: d.kept },
    {
      icon: 'kpi',
      label: at(d.actual),
      value: num(all.actual),
      of: request.kind === 'MONTH' ? num(target) : undefined,
      rate: rate(all.after),
      level: all.after.level,
    },
  ];
  return [
    ...common,
    request.kind === 'RATIO' ? easierItem(people) : metItem(people),
    ...(helped ? [helpedItem(helped)] : []),
  ];

  function gain(p: Person | null): number {
    return p ? (pointsBetween(p.before, p.after) ?? 0) : 0;
  }

  function metItem(list: readonly Person[]): SummaryItem {
    const before = list.filter((p) => isMet(p.before)).length;
    const after = list.filter((p) => isMet(p.after)).length;
    return {
      icon: 'person',
      label: at(d.met),
      before: before === after ? undefined : `${before}`,
      value: `${after}`,
      of: `${list.length}`,
      note: before === after ? d.same : undefined,
    };
  }

  function easierItem(list: readonly Person[]): SummaryItem {
    const easier = (of: (p: Person) => number) =>
      list.filter((p) => isEasier(kpi.direction, of(p), level));
    const before = easier((p) => p.from).filter((p) => !p.first);
    const after = easier((p) => p.to);
    return {
      icon: 'person',
      label: kpi.direction === 'LOWER_BETTER' ? d.higher : d.lower,
      before: `${before.length}`,
      value: `${after.length}`,
      note: after.map((p) => name(p.id)).join(', '),
    };
  }

  function helpedItem(p: Person): SummaryItem {
    return {
      icon: 'trend',
      label: d.rateOf.replace('{name}', name(p.id)),
      before: rate(p.before),
      value: rate(p.after) ?? '—',
      level: p.after.level,
      note: d.up.replace('{n}', t.number(gain(p), '%')),
    };
  }
}
