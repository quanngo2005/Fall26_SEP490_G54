import { computed, inject, Injectable, signal } from '@angular/core';
import { BusinessDateService } from '../../../core/business-date.service';
import {
  AdjustKpi,
  AdjustPeriod,
  AdjustPerson,
  TargetAdjustment,
  TargetChangeCell,
  TargetChangeKind,
} from '../../../core/target-change.models';
import {
  ChangeLine,
  ChangeScope,
  Figures,
  figuresOf,
  leftOver,
  levelOf,
  totalOf,
} from '../../target-setup/adjust/change-figures';
import { isEasier, total } from '../../target-setup/adjust/outlook';
import { settled } from '../../target-setup/adjust/rounding';
import { distribute, isMoneyUnit, isSplit } from '../../target-setup/plan/plan-engine';
import { clockOf } from '../../target-setup/plan/progress/plan-forecast';

/** Suggested money is given in whole triệu. */
const MONEY_STEP = 1e6;

type Typed = Readonly<Record<string, number>>;
const same = (a: number, b: number): boolean => Math.abs(a - b) < 1e-6;

/** The numbers typed for a change of the year, kept per period while the manager looks at another one. */
@Injectable()
export class EmployeeChangeStore {
  private readonly date = inject(BusinessDateService);

  readonly data = signal<TargetAdjustment | null>(null);
  readonly kind = signal<TargetChangeKind>('MONTH');
  /** Month (0-11) for `MONTH`, quarter (0-3) otherwise. */
  readonly index = signal(0);
  /** New numbers by `period|kpi|employee`; one step back is the state before the last change. */
  private readonly typed = signal<Typed>({});
  private readonly past = signal<readonly Typed[]>([]);

  readonly canUndo = computed(() => this.past().length > 0);
  readonly clock = computed(() => clockOf(this.data()?.year ?? 0, this.date.today()));
  readonly persons = computed<ReadonlyMap<string, AdjustPerson>>(
    () => new Map((this.data()?.employees ?? []).map((e) => [e.id, e])),
  );
  readonly period = computed<AdjustPeriod | undefined>(
    () => (this.kind() === 'MONTH' ? this.data()?.months : this.data()?.quarters)?.[this.index()],
  );
  readonly scope = computed<ChangeScope>(() => ({
    kind: this.kind(),
    index: this.index(),
    year: this.data()?.year ?? 0,
    clock: this.clock(),
  }));

  /** The KPIs this kind of change is for, with somebody to change. */
  readonly kpis = computed(() => {
    const kind = this.kind();
    return (this.data()?.kpis ?? []).filter((k) => {
      if (kind === 'RATIO' || !isSplit(k)) {
        return kind === 'RATIO' && !isSplit(k) && k.people.some((p) => p.year !== null);
      }
      // a target that must stay low is never given on top
      return kind === 'MONTH'
        ? this.lines(k).some((l) => l.from > 0)
        : k.direction === 'HIGHER_BETTER' && k.people.some((p) => (p.year ?? 0) > 0);
    });
  });
  readonly changed = computed(() => this.kpis().filter((k) => this.isChanged(k)));
  readonly waiting = computed(() => this.kpis().filter((k) => this.isWaiting(k)));
  /** Every change adds up to what the department has. */
  readonly ready = computed(
    () => this.changed().length > 0 && this.changed().every((k) => this.isBalanced(k)),
  );
  /** Something typed is not the department's alone to decide. */
  readonly needsApproval = computed(() => {
    switch (this.kind()) {
      case 'MONTH':
        return this.period()?.state === 'CURRENT';
      case 'RATIO':
        return this.changed().some((k) =>
          this.lines(k).some(
            (l) =>
              isEasier(k.direction, l.to, levelOf(k, this.index())) &&
              isEasier(k.direction, l.to, l.from),
          ),
        );
      default:
        return true;
    }
  });

  open(data: TargetAdjustment): void {
    this.data.set(data);
    this.typed.set({});
    this.past.set([]);
  }

  pick(kind: TargetChangeKind, index: number): void {
    this.kind.set(kind);
    this.index.set(index);
  }

  /** Everyone with the KPI, and who came during the year in time for the period. */
  lines(kpi: AdjustKpi): ChangeLine[] {
    const typed = this.typed();
    return kpi.people
      .filter((p) => {
        const person = this.persons().get(p.employeeId);
        return (
          p.year !== null ||
          p.secondary.some((v) => v > 0) ||
          (this.kind() !== 'RATIO' &&
            person?.active === true &&
            person.joinedMonth !== null &&
            person.joinedMonth <= this.lastMonth())
        );
      })
      .map((p) => {
        const from =
          (this.kind() === 'MONTH'
            ? p.months[this.index()]
            : this.kind() === 'RATIO'
              ? p.quarters[this.index()]
              : p.secondary[this.index()]) ?? 0;
        return { id: p.employeeId, from, to: typed[this.key(kpi, p.employeeId)] ?? from };
      });
  }

  isWaiting(kpi: AdjustKpi): boolean {
    return kpi.waiting.includes(this.period()?.code ?? '');
  }

  isChanged(kpi: AdjustKpi): boolean {
    return this.lines(kpi).some((l) => !same(l.from, l.to));
  }

  /** Numbers that move between people keep their sum. */
  isBalanced(kpi: AdjustKpi): boolean {
    return this.kind() !== 'MONTH' || leftOver(kpi, this.lines(kpi)) === 0;
  }

  figures(kpi: AdjustKpi): Figures {
    return totalOf(
      this.scope(),
      kpi,
      this.lines(kpi).map((l) => figuresOf(this.scope(), kpi, l)),
    );
  }

  set(kpi: AdjustKpi, employeeId: string, value: number): void {
    this.apply({ [this.key(kpi, employeeId)]: value });
  }

  /** Back to the numbers in effect, for one KPI or for the whole period. */
  reset(kpi?: AdjustKpi): void {
    const start = kpi ? this.key(kpi, '') : `${this.period()?.code}|`;
    const before = this.typed();
    this.past.update((list) => [...list, before]);
    this.typed.set(
      Object.fromEntries(Object.entries(before).filter(([key]) => !key.startsWith(start))),
    );
  }

  /** Gives everyone who stays what their forecast has over what they already have to reach. */
  suggest(kpis: readonly AdjustKpi[]): void {
    this.apply(
      this.fill(kpis, (kpi, lines) =>
        lines.map((l) => {
          if (!this.persons().get(l.id)?.active) {
            return 0;
          }
          const { outlook } = figuresOf(this.scope(), kpi, l);
          const step = isMoneyUnit(kpi.unit) ? MONEY_STEP : 1;
          const over = (outlook.value ?? 0) - outlook.target - l.from;
          return Math.max(0, Math.floor(over / step + 1e-6) * step);
        }),
      ),
    );
  }

  /** What was added to the KPI again, the same for everyone. */
  even(kpi: AdjustKpi): void {
    this.apply(
      this.fill([kpi], (_, lines) => {
        const added = total(lines.map((l) => l.to - l.from));
        const step = isMoneyUnit(kpi.unit) ? MONEY_STEP : 1;
        return distribute(
          added,
          lines.map((l) => (this.persons().get(l.id)?.active ? 1 : 0)),
          Number.isInteger(added / step) ? step : 1e-4,
        );
      }),
    );
  }

  undo(): void {
    const last = this.past().at(-1);
    if (last) {
      this.past.update((list) => list.slice(0, -1));
      this.typed.set(last);
    }
  }

  cells(): TargetChangeCell[] {
    return this.changed().flatMap((k) => {
      const lines = this.lines(k).filter((l) => !same(l.from, l.to));
      const to = lines.map((l) => l.to);
      const saved = this.kind() === 'MONTH' ? settled(total(lines.map((l) => l.from)), to) : to;
      return lines.map((l, i) => ({
        kpiId: k.kpiId,
        employeeId: l.id,
        from: l.from,
        to: saved[i],
      }));
    });
  }

  private lastMonth(): number {
    return this.kind() === 'MONTH' ? this.index() + 1 : (this.index() + 1) * 3;
  }

  private fill(
    kpis: readonly AdjustKpi[],
    added: (kpi: AdjustKpi, lines: readonly ChangeLine[]) => readonly number[],
  ): Typed {
    return Object.fromEntries(
      kpis
        .filter((k) => !this.isWaiting(k))
        .flatMap((kpi) => {
          const lines = this.lines(kpi);
          const amounts = added(kpi, lines);
          return lines.map((l, i) => [this.key(kpi, l.id), l.from + amounts[i]]);
        }),
    );
  }

  private apply(change: Typed): void {
    const before = this.typed();
    this.past.update((list) => [...list, before]);
    this.typed.set({ ...before, ...change });
  }

  private key(kpi: AdjustKpi, employeeId: string): string {
    return `${this.period()?.code}|${kpi.kpiId}|${employeeId}`;
  }
}
