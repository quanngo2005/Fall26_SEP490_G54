import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ApiResponse } from '../../../core/api-response.model';
import {
  EmployeePeriod,
  EmployeePeriodCellInput,
  EmployeePeriodKpi,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { isMoneyUnit } from '../../target-setup/plan/plan-engine';
import { fromInput, toInput } from '../../target-setup/plan/plan-number';

const CHART_W = 640;
const CHART_H = 170;
const CHART_TOP = 14;
const CHART_BOTTOM = 146;

/**
 * One level of the drill-down of a sent year (year, quarter or month): progress tiles, a target / actual chart, the
 * child periods (open the next drawer) and the employees of the chosen KPI. Every drawer loads its own period. A period
 * that has not ended can be changed: "Edit" opens the target cells, the total must stay the same and a reason is required.
 */
@Component({
  selector: 'app-employee-period-drawer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './employee-period-drawer.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../target-setup/list/target-plan-list-drawer.scss',
    './employee-period-drawer.component.scss',
    './employee-period-drawer.part2.scss',
  ],
})
export class EmployeePeriodDrawerComponent extends LocalizedComponent {
  private readonly api = inject(EmployeePlanService);
  private readonly destroyRef = inject(DestroyRef);

  readonly departmentId = input.required<string>();
  readonly year = input.required<number>();
  readonly period = input.required<string>();
  /** Position in the stack (0 = year): deeper drawers sit on top. */
  readonly depth = input(0);
  /** Bumped by the page after a save in another drawer of the stack, so this one reloads. */
  readonly reload = input(0);
  readonly closed = output<void>();
  readonly openChild = output<string>();
  readonly saved = output<void>();

  protected readonly data = signal<EmployeePeriod | null>(null);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly kpiId = signal<string | null>(null);
  protected readonly editing = signal(false);
  protected readonly draft = signal<Record<string, string>>({});
  protected readonly reason = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly saving = signal(false);

  protected readonly chartW = CHART_W;
  protected readonly chartH = CHART_H;
  protected readonly chartBottom = CHART_BOTTOM;

  constructor() {
    super();
    effect(() => {
      const departmentId = this.departmentId();
      const year = this.year();
      const period = this.period();
      this.reload();
      untracked(() => this.load(departmentId, year, period));
    });
  }

  private load(departmentId: string, year: number, period: string): void {
    this.loading.set(true);
    this.failed.set(false);
    this.api
      .getPeriod(departmentId, year, period)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.data.set(data);
          const keep = data.kpis.some((k) => k.kpiId === this.kpiId());
          if (!keep) {
            const first =
              data.kpis.find((k) => k.aggregationType === 'SUM' && (k.target ?? 0) > 0) ??
              data.kpis[0];
            this.kpiId.set(first?.kpiId ?? null);
          }
          this.loading.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  protected readonly kpi = computed<EmployeePeriodKpi | null>(
    () => this.data()?.kpis.find((k) => k.kpiId === this.kpiId()) ?? null,
  );

  protected readonly groups = computed(() => {
    const groups: { name: string; kpis: EmployeePeriodKpi[] }[] = [];
    for (const k of this.data()?.kpis ?? []) {
      const last = groups.at(-1);
      if (last?.name === k.groupName) {
        last.kpis.push(k);
      } else {
        groups.push({ name: k.groupName, kpis: [k] });
      }
    }
    return groups;
  });

  /** Plan, actual, reached (actual / plan) and pace (actual / what was due by today) of the chosen KPI. */
  protected readonly tiles = computed(() => {
    const k = this.kpi();
    return {
      target: k?.target ?? null,
      actual: k?.actual ?? null,
      reached: ratio(k?.actual, k?.target),
      pace: ratio(k?.actual, k?.expected),
    };
  });

  protected readonly rows = computed(() => {
    const k = this.kpi();
    const people = new Map((this.data()?.employees ?? []).map((e) => [e.id, e]));
    return (k?.employees ?? []).map((c) => ({
      ...c,
      person: people.get(c.employeeId),
      reached: ratio(c.actual, c.target),
      pace: ratio(c.actual, c.expected),
    }));
  });

  protected readonly children = computed(() => {
    const k = this.kpi();
    return (this.data()?.children ?? []).map((info) => {
      const point = k?.children.find((p) => p.label === info.code);
      return {
        ...info,
        target: point?.target ?? null,
        actual: point?.actual ?? null,
        reached: ratio(point?.actual, point?.target),
      };
    });
  });

  /** Bars of the chosen KPI by month (year, quarter) or by week (month); the point of today is marked. */
  protected readonly chart = computed(() => {
    const k = this.kpi();
    const data = this.data();
    const points = k?.series ?? [];
    if (!k || !data || !points.length) {
      return null;
    }
    const values = points.flatMap((p) => [p.target ?? 0, p.actual ?? 0]);
    const max = Math.max(1, ...values) * 1.1;
    const slot = (CHART_W - 20) / points.length;
    const bar = Math.min(22, slot / 2 - 3);
    const y = (v: number) => CHART_BOTTOM - ((CHART_BOTTOM - CHART_TOP) * v) / max;
    const today = todayIndex(data, points.length);
    return {
      bars: points.map((p, i) => {
        const x = 10 + i * slot + slot / 2;
        return {
          label: p.label,
          x,
          tx: x - bar - 1,
          ax: x + 1,
          w: bar,
          ty: y(p.target ?? 0),
          th: CHART_BOTTOM - y(p.target ?? 0),
          ay: y(p.actual ?? 0),
          ah: p.actual === null ? 0 : CHART_BOTTOM - y(p.actual),
          title: `${p.label}: ${this.show(p.target, k)} / ${this.show(p.actual, k)}`,
          future: today !== null && i > today,
        };
      }),
      todayX: today === null ? null : 10 + today * slot + slot / 2,
    };
  });

  // ---------------------------------------------------------------- editing

  protected readonly draftTotal = computed(() => {
    const k = this.kpi();
    if (!k) {
      return null;
    }
    const values = Object.values(this.draft()).map((t) => fromInput(t, k.unit, 'trieu'));
    return values.some((v) => v === undefined)
      ? null
      : values.reduce<number>((s, v) => s + (v ?? 0), 0);
  });

  protected readonly gap = computed(() => {
    const k = this.kpi();
    const total = this.draftTotal();
    return k?.aggregationType !== 'SUM' || total === null ? null : round4(total - (k.target ?? 0));
  });

  protected startEdit(): void {
    const k = this.kpi();
    if (!k) {
      return;
    }
    this.draft.set(
      Object.fromEntries(k.employees.map((c) => [c.employeeId, this.input(c.target, k)])),
    );
    this.reason.set('');
    this.error.set(null);
    this.notice.set(null);
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    this.editing.set(false);
    this.error.set(null);
  }

  protected setDraft(employeeId: string, text: string): void {
    this.draft.update((d) => ({ ...d, [employeeId]: text }));
    this.error.set(null);
  }

  protected selectKpi(kpiId: string): void {
    this.kpiId.set(kpiId);
    this.editing.set(false);
  }

  protected save(): void {
    const k = this.kpi();
    const data = this.data();
    const t = this.localization.employeePlan.period;
    if (!k || !data) {
      return;
    }
    const cells: EmployeePeriodCellInput[] = [];
    for (const c of k.employees) {
      const value = fromInput(this.draft()[c.employeeId] ?? '', k.unit, 'trieu');
      if (value === null && c.target === null) {
        continue;
      }
      if (value === undefined || value === null) {
        this.error.set(t.invalidNumber);
        return;
      }
      if (value !== (c.target ?? 0)) {
        cells.push({ kpiId: k.kpiId, employeeId: c.employeeId, value });
      }
    }
    if (this.gap() !== null && this.gap() !== 0) {
      this.error.set(t.mustMatch.replace('{total}', this.show(k.target, k)));
      return;
    }
    if (!this.reason().trim()) {
      this.error.set(t.reasonRequired);
      return;
    }
    if (!cells.length) {
      this.editing.set(false);
      return;
    }
    this.saving.set(true);
    this.api
      .savePeriod(data.departmentId, data.year, data.period.code, this.reason().trim(), cells)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.data.set(result);
          this.saving.set(false);
          this.editing.set(false);
          this.notice.set(t.saved.replace('{n}', `${cells.length}`));
          this.saved.emit();
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          const body = error.error as ApiResponse<unknown> | undefined;
          this.error.set([body?.message ?? t.saveFailed, ...(body?.errors ?? [])].join(' '));
        },
      });
  }

  // ---------------------------------------------------------------- display

  protected show(value: number | null | undefined, kpi: EmployeePeriodKpi): string {
    if (value === null || value === undefined) {
      return '—';
    }
    return isMoneyUnit(kpi.unit)
      ? toInput(value, kpi.unit, 'trieu')
      : toInput(Math.round(value * 100) / 100, kpi.unit, 'dong');
  }

  protected input(value: number | null, kpi: EmployeePeriodKpi): string {
    return value === null ? '' : toInput(value, kpi.unit, 'trieu');
  }

  protected unitLabel(kpi: EmployeePeriodKpi): string {
    return isMoneyUnit(kpi.unit) ? this.localization.targetPlan.money.trieu : kpi.unit;
  }

  protected percent(value: number | null): string {
    return value === null ? '—' : `${Math.round(value * 100)}%`;
  }

  /** ok at or above 100%, warn from 90%, err below; none when there is nothing to compare yet. */
  protected tone(value: number | null): string {
    return value === null ? 'none' : value >= 1 ? 'ok' : value >= 0.9 ? 'warn' : 'err';
  }
}

function ratio(a: number | null | undefined, b: number | null | undefined): number | null {
  return a === null || a === undefined || !b ? null : a / b;
}

function round4(v: number): number {
  return Math.round(v * 1e4) / 1e4;
}

/** Index of the chart point that holds today (months for a year or quarter, weeks for a month), or null. */
function todayIndex(data: EmployeePeriod, count: number): number | null {
  const today = new Date(`${data.today}T00:00:00`);
  const start = new Date(`${data.period.startDate}T00:00:00`);
  const end = new Date(`${data.period.endDate}T00:00:00`);
  if (today < start || today > end) {
    return null;
  }
  if (data.period.code.startsWith('M')) {
    return Math.min(count - 1, Math.floor((today.getDate() - 1) / 7));
  }
  return today.getMonth() - start.getMonth();
}
