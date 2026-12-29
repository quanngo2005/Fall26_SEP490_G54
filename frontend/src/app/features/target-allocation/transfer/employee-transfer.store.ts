import { computed, inject, Injectable, signal } from '@angular/core';
import { BusinessDateService } from '../../../core/business-date.service';
import {
  EmployeeTransfer,
  EmployeeTransferKpi,
  EmployeeTransferKpiInput,
  EmployeeTransferPerson,
  EmployeeTransferSecondaryMode,
} from '../../../core/employee-plan.models';
import { outlookOf, paceOf, total } from '../../target-setup/adjust/outlook';
import { leftOf, settled } from '../../target-setup/adjust/rounding';
import { distribute, isBalance, isMoneyUnit, isSplit } from '../../target-setup/plan/plan-engine';
import { Clock, clockOf } from '../../target-setup/plan/progress/plan-forecast';

/** The money rounding step of the employee plan (10 triệu), as its default preference. */
const MONEY_STEP = 1e7;
const EXACT = 1e4;

type Numbers = Readonly<Record<string, readonly number[]>>;
export type SplitMode = 'speed' | 'even' | 'clear';

/** What the manager picked and typed; one step back is the state before the last change. */
interface Split {
  readonly picked: ReadonlySet<string>;
  /** What someone who stays gives away, per month of the transfer. */
  readonly moves: Numbers;
  /** What each receiver takes, by `kpiId|employeeId`: per month, and per quarter for secondary targets. */
  readonly given: Numbers;
  readonly secondary: Numbers;
  /** Cells written by hand, `kpiId|employeeId|month`: the others are suggestions. */
  readonly typed: ReadonlySet<string>;
}

const EMPTY: Split = {
  picked: new Set(),
  moves: {},
  given: {},
  secondary: {},
  typed: new Set(),
};

/** The transfer being prepared: which KPIs leave the employee, how much, and who takes what. */
@Injectable()
export class EmployeeTransferStore {
  private readonly date = inject(BusinessDateService);

  readonly data = signal<EmployeeTransfer | null>(null);
  readonly secondaryMode = signal<EmployeeTransferSecondaryMode>('MOVE');
  private readonly split = signal<Split>(EMPTY);
  private readonly past = signal<readonly Split[]>([]);

  readonly canUndo = computed(() => this.past().length > 0);
  readonly clock = computed<Clock>(() => clockOf(this.data()?.year ?? 0, this.date.today()));
  readonly leaver = computed(() => this.person(this.data()?.fromEmployeeId ?? null));
  /** Stays in the department: gives what is typed, from a month that has not started. */
  readonly stays = computed(() => this.data()?.reasonType === 'REASSIGN');
  /** The KPIs that are shared out and still have something with the employee. */
  readonly kpis = computed(() =>
    (this.data()?.kpis ?? []).filter(
      (k) => isSplit(k) && (k.current.some((v) => v > 0) || k.secondary !== null),
    ),
  );
  readonly picked = computed(() => this.kpis().filter((k) => this.split().picked.has(k.kpiId)));
  readonly unfinished = computed(() => this.picked().filter((k) => !this.isDone(k)));
  private readonly carriers = computed(
    () =>
      new Set(
        this.kpis().flatMap((k) =>
          k.receivers.filter((r) => r.current.some((v) => v > 0)).map((r) => r.employeeId),
        ),
      ),
  );
  /** Who can receive; someone without targets (the manager) only shows once they are given some. */
  readonly receivers = computed(() => {
    const ids = new Set(
      this.kpis().flatMap((k) =>
        k.receivers
          .map((r) => r.employeeId)
          .filter((id) => this.isExpected(id) || this.takes(k, id)),
      ),
    );
    return (this.data()?.employees ?? []).filter((e) => ids.has(e.id));
  });
  readonly hasSecondary = computed(() => this.picked().some((k) => this.leavesSecondary(k)));
  readonly ready = computed(() => this.picked().length > 0 && this.unfinished().length === 0);

  /** Shows a loaded transfer; with `keep` (after a refused save) the picks stay and are split again. */
  open(data: EmployeeTransfer, keep = false): void {
    const before = this.split();
    this.data.set(data);
    this.past.set([]);
    const able = this.kpis().filter((k) => this.canGive(k));
    const picked = able.filter((k) => !this.stays() || (keep && before.picked.has(k.kpiId)));
    const next: Split = {
      ...EMPTY,
      picked: new Set(picked.map((k) => k.kpiId)),
      moves: keep ? before.moves : {},
    };
    this.split.set(picked.reduce((s, k) => this.shared(s, k, 'speed'), next));
  }

  person(id: string | null): EmployeeTransferPerson | undefined {
    return this.data()?.employees.find((e) => e.id === id);
  }

  /** Something of the KPI can leave, and somebody can take it. */
  canGive(kpi: EmployeeTransferKpi): boolean {
    const numbers = this.stays() ? kpi.current : kpi.transfer;
    return kpi.receivers.length > 0 && (numbers.some((v) => v > 0) || this.leavesSecondary(kpi));
  }

  leavesSecondary(kpi: EmployeeTransferKpi): boolean {
    return (kpi.secondaryMoves ?? []).some((v) => v > 0);
  }

  isPicked(kpi: EmployeeTransferKpi): boolean {
    return this.split().picked.has(kpi.kpiId);
  }

  /** What leaves the employee per month. */
  moves(kpi: EmployeeTransferKpi): readonly number[] {
    if (!this.isPicked(kpi)) {
      return kpi.transfer.map(() => 0);
    }
    return this.stays()
      ? (this.split().moves[kpi.kpiId] ?? kpi.transfer.map(() => 0))
      : kpi.transfer;
  }

  given(kpi: EmployeeTransferKpi, employeeId: string): readonly number[] {
    const own = this.isPicked(kpi) ? this.split().given[`${kpi.kpiId}|${employeeId}`] : undefined;
    return own ?? kpi.transfer.map(() => 0);
  }

  givenSecondary(kpi: EmployeeTransferKpi, employeeId: string): readonly number[] {
    const own = this.split().secondary[`${kpi.kpiId}|${employeeId}`];
    return own ?? (kpi.secondaryMoves ?? []).map(() => 0);
  }

  isTyped(kpi: EmployeeTransferKpi, employeeId: string, month: number): boolean {
    return this.split().typed.has(`${kpi.kpiId}|${employeeId}|${month}`);
  }

  /** Given some of the KPI, primary or secondary. */
  takes(kpi: EmployeeTransferKpi, employeeId: string): boolean {
    return [...this.given(kpi, employeeId), ...this.givenSecondary(kpi, employeeId)].some(
      (v) => v > 0,
    );
  }

  /** The change of an employee's target per month: less for the leaver, more for a receiver. */
  change(kpi: EmployeeTransferKpi, employeeId: string): readonly number[] {
    return employeeId === this.data()?.fromEmployeeId
      ? this.moves(kpi).map((v) => -v)
      : this.given(kpi, employeeId);
  }

  /** What the receivers have of a month (or of a quarter of the secondary target). */
  taken(kpi: EmployeeTransferKpi, i: number, secondary = false): number {
    const of = (id: string) => (secondary ? this.givenSecondary(kpi, id) : this.given(kpi, id));
    return total(kpi.receivers.map((r) => of(r.employeeId)[i] ?? 0));
  }

  /** What of a month (or of a quarter of the secondary target) still waits for a receiver; below 0 when too much is taken. */
  left(kpi: EmployeeTransferKpi, i: number, secondary = false): number {
    const of = (id: string) => (secondary ? this.givenSecondary(kpi, id) : this.given(kpi, id));
    const moves = secondary ? (kpi.secondaryMoves ?? []) : this.moves(kpi);
    return leftOf(
      [moves[i]],
      kpi.receivers.map((r) => of(r.employeeId)[i] ?? 0),
      kpi.unit,
    );
  }

  /** Every month (and secondary quarter) that moves is given away in full. */
  isDone(kpi: EmployeeTransferKpi): boolean {
    const moves = this.moves(kpi);
    const some = moves.some((v) => v > 0) || this.leavesSecondary(kpi);
    return some && moves.every((_, i) => this.left(kpi, i) === 0) && this.isSecondaryDone(kpi);
  }

  isSecondaryDone(kpi: EmployeeTransferKpi): boolean {
    return (
      this.secondaryMode() === 'DROP' ||
      (kpi.secondaryMoves ?? []).every((_, i) => this.left(kpi, i, true) === 0)
    );
  }

  /** A receiver cannot take a month before they came. */
  canTake(employeeId: string, month: number): boolean {
    return (this.person(employeeId)?.joinedMonth ?? 1) <= month;
  }

  togglePick(kpiId: string): void {
    const kpi = this.kpis().find((k) => k.kpiId === kpiId);
    // whoever leaves hands over everything
    if (!kpi || !this.stays() || !this.canGive(kpi)) {
      return;
    }
    this.apply((s) => {
      const picked = new Set(s.picked);
      return picked.delete(kpiId)
        ? { ...s, picked }
        : this.shared({ ...s, picked: picked.add(kpiId) }, kpi, 'speed');
    });
  }

  /**
   * What leaves in a month; the receivers' parts of the KPI are suggested again. False when it is more than there is. A
   * balance that moves stays where it went, so the months after it move as much.
   */
  setMove(kpi: EmployeeTransferKpi, i: number, value: number): boolean {
    if (value < 0 || value > kpi.current[i]) {
      return false;
    }
    this.apply((s) => {
      const moves = this.moves(kpi).map((v, j) =>
        j === i ? value : isBalance(kpi) && j > i ? Math.min(value, kpi.current[j]) : v,
      );
      return this.shared({ ...s, moves: { ...s.moves, [kpi.kpiId]: moves } }, kpi, 'speed');
    });
    return true;
  }

  setGiven(kpi: EmployeeTransferKpi, employeeId: string, i: number, value: number): void {
    const key = `${kpi.kpiId}|${employeeId}`;
    this.apply((s) => ({
      ...s,
      given: {
        ...s.given,
        [key]: this.given(kpi, employeeId).map((v, j) =>
          j === i || (isBalance(kpi) && j > i) ? value : v,
        ),
      },
      typed: new Set(s.typed).add(`${key}|${i}`),
    }));
  }

  setSecondary(kpi: EmployeeTransferKpi, employeeId: string, i: number, value: number): void {
    this.apply((s) => ({
      ...s,
      secondary: {
        ...s.secondary,
        [`${kpi.kpiId}|${employeeId}`]: this.givenSecondary(kpi, employeeId).map((v, j) =>
          j === i ? value : v,
        ),
      },
    }));
  }

  /** Splits the picked KPIs (or one) again: by speed, evenly, or empties the receivers. */
  share(mode: SplitMode, kpi?: EmployeeTransferKpi): void {
    this.apply((s) =>
      (kpi ? [kpi] : this.picked()).reduce((next, k) => this.shared(next, k, mode), s),
    );
  }

  undo(): void {
    const last = this.past().at(-1);
    if (last) {
      this.past.update((list) => list.slice(0, -1));
      this.split.set(last);
    }
  }

  /** The KPIs of the save request. */
  request(): EmployeeTransferKpiInput[] {
    const some = (values: readonly number[]) => values.some((v) => v !== 0);
    return this.picked().map((kpi) => {
      const parts = (moves: readonly number[], of: (id: string) => readonly number[]) => {
        const columns = moves.map((move, i) =>
          settled(
            move,
            kpi.receivers.map((r) => of(r.employeeId)[i] ?? 0),
          ),
        );
        return kpi.receivers
          .map((r, j) => ({ employeeId: r.employeeId, values: columns.map((c) => c[j]) }))
          .filter((r) => some(r.values));
      };
      return {
        kpiId: kpi.kpiId,
        moves: [...this.moves(kpi)],
        receivers: parts(this.moves(kpi), (id) => this.given(kpi, id)),
        secondary:
          this.leavesSecondary(kpi) && this.secondaryMode() === 'MOVE'
            ? parts(kpi.secondaryMoves ?? [], (id) => this.givenSecondary(kpi, id))
            : null,
      };
    });
  }

  private apply(change: (s: Split) => Split): void {
    const before = this.split();
    this.split.set(change(before));
    this.past.update((list) => [...list, before]);
  }

  private shared(s: Split, kpi: EmployeeTransferKpi, mode: SplitMode): Split {
    const data = this.data();
    const moves = this.stays()
      ? (s.moves[kpi.kpiId] ?? kpi.transfer.map(() => 0))
      : [...kpi.transfer];
    const months = (data?.months ?? []).map((m) => m.index);
    // a secondary quarter goes to whoever is there when the transfer starts
    const first = (data?.quarters ?? []).map(() => data?.fromMonth ?? 1);
    const typed = [...s.typed].filter((key) => !key.startsWith(`${kpi.kpiId}|`));
    return {
      ...s,
      given: { ...s.given, ...this.parts(kpi, moves, months, mode) },
      secondary: { ...s.secondary, ...this.parts(kpi, kpi.secondaryMoves ?? [], first, mode) },
      typed: new Set(typed),
    };
  }

  /** Has targets that are shared out, or is new. The manager may only have averages and ratios: they receive by hand. */
  private isExpected(employeeId: string): boolean {
    const isNew = (this.person(employeeId)?.joinedMonth ?? null) !== null;
    return isNew || this.carriers().has(employeeId);
  }

  /** The receivers' parts of each month in proportion to their speed; someone new counts like the slowest. */
  private parts(
    kpi: EmployeeTransferKpi,
    moves: readonly number[],
    months: readonly number[],
    mode: SplitMode,
  ): Record<string, number[]> {
    const ids = kpi.receivers.map((r) => r.employeeId);
    const speeds = ids.map((id) => this.speed(kpi, id));
    const known = speeds.filter((v): v is number => v !== null && v > 0);
    const slowest = known.length ? Math.min(...known) : 1;
    const columns = moves.map((amount, i) => {
      const weights = ids.map((id, j) =>
        !this.canTake(id, months[i]) || !this.isExpected(id)
          ? 0
          : mode === 'even'
            ? 1
            : (speeds[j] ?? slowest),
      );
      const able = ids.map((id) => (this.canTake(id, months[i]) ? 1 : 0));
      const usable = weights.some((w) => w > 0) ? weights : able;
      if (mode === 'clear' || !usable.some((w) => w > 0)) {
        return ids.map(() => 0);
      }
      // exact to 4 decimals, so the parts add up on the server too
      return distribute(amount, usable, this.step(kpi, amount, ids.length)).map(
        (v) => Math.round(v * EXACT) / EXACT,
      );
    });
    return Object.fromEntries(
      ids.map((id, j) => [`${kpi.kpiId}|${id}`, columns.map((c) => c[j] ?? 0)]),
    );
  }

  private speed(kpi: EmployeeTransferKpi, employeeId: string): number | null {
    const person = kpi.people.find((p) => p.employeeId === employeeId);
    return outlookOf(kpi, person, this.data()?.year ?? 0, 0, this.clock(), paceOf(kpi.people))
      .speed;
  }

  private step(kpi: EmployeeTransferKpi, amount: number, people: number): number {
    if (isMoneyUnit(kpi.unit) && amount >= MONEY_STEP * people) {
      return MONEY_STEP;
    }
    return Number.isInteger(amount) ? 1 : 1 / EXACT;
  }
}
