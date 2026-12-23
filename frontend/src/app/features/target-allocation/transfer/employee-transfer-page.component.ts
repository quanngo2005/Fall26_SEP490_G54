import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { ActionIconComponent } from '../../../shared/ui';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeeTransfer,
  EmployeeTransferKpi,
  EmployeeTransferReceiver,
  EmployeeTransferSecondaryMode,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { distribute, isMoneyUnit } from '../../target-setup/plan/plan-engine';
import {
  fromInput,
  periodName,
  toInput,
  toShown,
  unitName,
} from '../../target-setup/plan/plan-number';

/** One column check: what the receivers add up to and whether it matches what moves. */
/** The money rounding step of the employee plan (10 triệu), as its default preference. */
const MONEY_STEP = 1e7;

interface ColumnTotal {
  readonly sum: number;
  readonly ok: boolean;
}

/**
 * DM transfer of one employee's targets to colleagues (`/target-allocation/:year/transfer`, contract "Employee plan:
 * transfer targets"): pick the leaver, the start month, the KPIs and the receivers; per KPI and open month the leaver
 * keeps what was achieved in the running month and the rest is split over the receivers (prefilled in proportion to
 * their targets, editable); every month must add up before the transfer is saved with a reason. Money in triệu đ.
 */
@Component({
  selector: 'app-employee-transfer-page',
  imports: [HeaderComponent, SidebarComponent, ActionIconComponent],
  templateUrl: './employee-transfer-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    './employee-transfer-page.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeTransferPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  /** Why the server refused to load, when it says so. */
  protected readonly failure = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly departmentId = signal<string | null>(null);
  protected readonly data = signal<EmployeeTransfer | null>(null);
  protected readonly kpiIds = signal<ReadonlySet<string>>(new Set());
  protected readonly receiverIds = signal<readonly string[]>([]);
  protected readonly secondaryMode = signal<EmployeeTransferSecondaryMode>('MOVE');
  /** Receivers' parts by `kpiId|employeeId`, one per month (secondary: one per quarter). */
  protected readonly values = signal<Record<string, number[]>>({});
  protected readonly secondaryValues = signal<Record<string, number[]>>({});
  protected readonly reason = signal('');
  protected readonly message = signal<string | null>(null);

  protected readonly movable = computed(() =>
    (this.data()?.kpis ?? []).filter(
      (k) => k.additive && (k.transfer.some((v) => v !== 0) || k.secondary !== null),
    ),
  );
  /** The codes of the KPIs that do not add up, which stay with the employee. */
  protected readonly notMoved = computed(() =>
    (this.data()?.kpis ?? [])
      .filter((k) => !k.additive)
      .map((k) => k.code)
      .join(', '),
  );
  protected readonly chosen = computed(() =>
    this.movable().filter((k) => this.kpiIds().has(k.kpiId)),
  );
  protected readonly hasSecondary = computed(() => this.chosen().some((k) => k.secondary !== null));
  /** Colleagues who can take at least one chosen KPI. */
  protected readonly candidates = computed(() => {
    const ids = new Set(this.chosen().flatMap((k) => k.receivers.map((r) => r.employeeId)));
    return (this.data()?.employees ?? []).filter((e) => ids.has(e.id));
  });
  protected readonly totals = computed(() => {
    const result: Record<string, ColumnTotal[]> = {};
    for (const k of this.chosen()) {
      result[k.kpiId] = this.columnTotals(k, k.transfer, this.values());
      if (k.secondary && this.secondaryMode() === 'MOVE') {
        result[`${k.kpiId}*`] = this.columnTotals(k, k.secondary, this.secondaryValues());
      }
    }
    return result;
  });
  protected readonly blockers = computed(() =>
    Object.values(this.totals()).reduce((n, t) => n + t.filter((c) => !c.ok).length, 0),
  );
  protected readonly canSave = computed(
    () =>
      !this.saving() &&
      this.chosen().length > 0 &&
      this.receiverIds().length > 0 &&
      this.blockers() === 0 &&
      this.reason().trim().length > 0,
  );

  ngOnInit(): void {
    this.employeeApi
      .me()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (me) => {
          this.departmentId.set(me.departmentId);
          this.load(this.route.snapshot.queryParamMap.get('from'), null);
        },
        error: () => this.fail(),
      });
  }

  /** Loads the transfer; with `keep` (after a refused save) the KPIs and receivers stay picked and are split again. */
  protected load(fromEmployeeId: string | null, fromMonth: number | null, keep = false): void {
    const departmentId = this.departmentId();
    if (!departmentId) {
      return;
    }
    this.loading.set(true);
    this.failed.set(false);
    this.api
      .getTransfer(departmentId, this.year, fromEmployeeId, fromMonth)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          const kept = keep ? this.kpiIds() : null;
          this.data.set(data);
          this.kpiIds.set(
            new Set(
              data.kpis
                .filter((k) => k.additive && (k.transfer.some((v) => v !== 0) || k.secondary))
                .map((k) => k.kpiId)
                .filter((id) => !kept || kept.has(id)),
            ),
          );
          if (!keep) {
            this.receiverIds.set([]);
          }
          this.values.set({});
          this.secondaryValues.set({});
          this.chosen().forEach((k) => this.suggest(k));
          this.loading.set(false);
        },
        error: (error: unknown) => this.fail(error),
      });
  }

  protected pickEmployee(id: string): void {
    this.load(id || null, this.data()?.fromMonth ?? null);
  }

  protected pickMonth(month: string): void {
    this.load(this.data()?.fromEmployeeId ?? null, Number(month));
  }

  protected toggleKpi(kpiId: string): void {
    const next = new Set(this.kpiIds());
    if (!next.delete(kpiId)) {
      next.add(kpiId);
    }
    this.kpiIds.set(next);
    // only the KPI just added gets a suggestion; typed numbers elsewhere stay
    const kpi = this.chosen().find((k) => k.kpiId === kpiId);
    if (kpi) {
      this.suggest(kpi);
    }
  }

  protected toggleReceiver(id: string): void {
    const ids = this.receiverIds();
    this.receiverIds.set(ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]);
    // the KPIs this colleague can take are split again; the others keep their typed numbers
    this.chosen()
      .filter((k) => [...k.receivers, ...k.secondaryReceivers].some((r) => r.employeeId === id))
      .forEach((k) => this.suggest(k));
  }

  protected isReceiver(id: string): boolean {
    return this.receiverIds().includes(id);
  }

  /** The chosen receivers who can take the KPI. */
  protected takers(list: readonly EmployeeTransferReceiver[]): EmployeeTransferReceiver[] {
    const ids = this.receiverIds();
    return list.filter((r) => ids.includes(r.employeeId));
  }

  protected employeeName(id: string): string {
    const e = this.data()?.employees.find((x) => x.id === id);
    if (!e) {
      return id;
    }
    const name = `${e.code} · ${e.name}`;
    return e.active ? name : `${name} ${this.localization.employeePlan.transfer.left}`;
  }

  protected value(kpiId: string, employeeId: string, i: number, secondary = false): number {
    const all = secondary ? this.secondaryValues() : this.values();
    return all[`${kpiId}|${employeeId}`]?.[i] ?? 0;
  }

  protected format(value: number, unit: string): string {
    return toShown(value, unit, 'trieu');
  }

  /** The full number, as it is typed. */
  protected raw(value: number, unit: string): string {
    return toInput(value, unit, 'trieu');
  }

  protected quarterName(quarter: number): string {
    return periodName(`${this.year}-Q${quarter}`, this.localization.targetPlan.col);
  }

  protected unitLabel(unit: string): string {
    return unitName(unit, 'trieu', this.localization.targetPlan);
  }

  protected setValue(
    kpi: EmployeeTransferKpi,
    employeeId: string,
    i: number,
    input: HTMLInputElement,
    secondary = false,
  ): void {
    const parsed = fromInput(input.value, kpi.unit, 'trieu');
    if (parsed === undefined) {
      this.message.set(this.localization.employeePlan.transfer.invalid);
      input.value = this.raw(this.value(kpi.kpiId, employeeId, i, secondary), kpi.unit);
      return;
    }
    this.message.set(null);
    const target = secondary ? this.secondaryValues : this.values;
    const key = `${kpi.kpiId}|${employeeId}`;
    const length = secondary ? (kpi.secondary?.length ?? 0) : kpi.transfer.length;
    target.update((all) => {
      const row = [...(all[key] ?? Array.from({ length }, () => 0))];
      row[i] = parsed ?? 0;
      return { ...all, [key]: row };
    });
  }

  /** The receivers' parts in proportion to their targets (evenly when they have none). */
  protected suggest(kpi: EmployeeTransferKpi, mode: 'share' | 'even' = 'share'): void {
    this.values.update((all) => ({
      ...all,
      ...this.split(kpi, kpi.transfer, kpi.receivers, mode),
    }));
    if (kpi.secondary) {
      const parts = this.split(kpi, kpi.secondary, kpi.secondaryReceivers, mode);
      this.secondaryValues.update((all) => ({ ...all, ...parts }));
    }
  }

  protected save(): void {
    const data = this.data();
    const departmentId = this.departmentId();
    if (!data?.fromEmployeeId || !departmentId || !this.canSave()) {
      return;
    }
    const text = this.localization.employeePlan.transfer;
    const name = this.employeeName(data.fromEmployeeId);
    const confirmText = text.confirm
      .replace('{n}', `${this.chosen().length}`)
      .replace('{from}', name)
      .replace(
        '{to}',
        this.receiverIds()
          .map((id) => this.employeeName(id))
          .join(', '),
      )
      .replace('{month}', `${data.fromMonth}/${this.year}`);
    if (!window.confirm(confirmText)) {
      return;
    }
    const mode = this.hasSecondary() ? this.secondaryMode() : null;
    const kpis = this.chosen().map((k) => ({
      kpiId: k.kpiId,
      moves: k.transfer,
      receivers: this.takers(k.receivers).map((r) => ({
        employeeId: r.employeeId,
        values: k.transfer.map((_, i) => this.value(k.kpiId, r.employeeId, i)),
      })),
      secondary:
        k.secondary && mode === 'MOVE'
          ? this.takers(k.secondaryReceivers).map((r) => ({
              employeeId: r.employeeId,
              values: k.secondary!.map((_, i) => this.value(k.kpiId, r.employeeId, i, true)),
            }))
          : null,
    }));
    this.saving.set(true);
    this.message.set(null);
    this.api
      .saveTransfer({
        departmentId,
        year: this.year,
        fromEmployeeId: data.fromEmployeeId,
        fromMonth: data.fromMonth,
        reason: this.reason().trim(),
        secondaryMode: mode,
        kpis,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saving.set(false);
          void this.router.navigate(['/target-allocation', this.year], {
            state: { notice: text.done.replace('{name}', name) },
          });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const body =
            error instanceof HttpErrorResponse
              ? (error.error as ApiResponse<unknown> | null)
              : null;
          this.message.set(
            text.saveFailed.replace('{message}', body?.message ?? (error as Error).message ?? ''),
          );
          if (error instanceof HttpErrorResponse && error.status === 409) {
            // the numbers changed since the preview: show the new ones, keeping what was picked
            this.load(data.fromEmployeeId, data.fromMonth, true);
          }
        },
      });
  }

  protected back(): void {
    void this.router.navigate(['/target-allocation', this.year]);
  }

  private split(
    kpi: EmployeeTransferKpi,
    moves: readonly number[],
    list: readonly EmployeeTransferReceiver[],
    mode: 'share' | 'even',
  ): Record<string, number[]> {
    const takers = this.takers(list);
    const columns = moves.map((total, i) => {
      const shares = takers.map((r) => (mode === 'share' ? Math.max(r.current[i] ?? 0, 0) : 0));
      const weights = shares.some((w) => w > 0) ? shares : takers.map(() => 1);
      const step =
        isMoneyUnit(kpi.unit) && total >= MONEY_STEP * takers.length
          ? MONEY_STEP
          : Number.isInteger(total)
            ? 1
            : 0.0001;
      // exact to 4 decimals, so the parts add up on the server too
      return distribute(total, weights, step).map((v) => Math.round(v * 1e4) / 1e4);
    });
    return Object.fromEntries(
      takers.map((r, j) => [`${kpi.kpiId}|${r.employeeId}`, columns.map((c) => c[j] ?? 0)]),
    );
  }

  private columnTotals(
    kpi: EmployeeTransferKpi,
    moves: readonly number[],
    all: Record<string, number[]>,
  ): ColumnTotal[] {
    const list = moves === kpi.secondary ? kpi.secondaryReceivers : kpi.receivers;
    const takers = this.takers(list);
    return moves.map((total, i) => {
      const sum = takers.reduce((s, r) => s + (all[`${kpi.kpiId}|${r.employeeId}`]?.[i] ?? 0), 0);
      return { sum, ok: Math.abs(sum - total) < 1e-6 };
    });
  }

  private fail(error?: unknown): void {
    const body =
      error instanceof HttpErrorResponse ? (error.error as ApiResponse<unknown> | null) : null;
    this.failure.set(body?.message ?? null);
    this.failed.set(true);
    this.loading.set(false);
  }
}
