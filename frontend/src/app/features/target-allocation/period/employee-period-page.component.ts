import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { ActionIconComponent } from '../../../shared/ui';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeePeriod,
  EmployeePeriodCellInput,
  EmployeePeriodKpi,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { fromInput, toInput, toShown, unitName } from '../../target-setup/plan/plan-number';
import { zeroIsNone } from '../plan/employee-plan.store';
import { EmployeePeriodChartComponent, PeriodChartModel } from './employee-period-chart.component';
import {
  clockOf,
  onTrack,
  PeriodStatus,
  periodRange,
  Progress,
  progressOf,
  stateOf,
  todayPosition,
  tracked,
} from './period-progress';

type Filter = 'ALL' | PeriodStatus;
interface KpiRow {
  readonly kpi: EmployeePeriodKpi;
  readonly progress: Progress;
  readonly ok: number;
  readonly people: number;
}
type Level = 'YEAR' | 'Q' | 'M';

/**
 * Tracking page of a sent year (`/target-allocation/:year/:period`, period YEAR, Q1..Q4 or M1..M12): the status of every
 * KPI against the standard progress of the period, and for the opened KPI a plan / actual chart and the employees. A
 * period that has not ended can be reassigned: "Reassign targets" opens the new-plan cells; every changed KPI must still
 * add up to the department plan and a reason is required.
 */
@Component({
  selector: 'app-employee-period-page',
  imports: [HeaderComponent, SidebarComponent, EmployeePeriodChartComponent, ActionIconComponent],
  templateUrl: './employee-period-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../../shared/target/target-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    '../../target-setup/plan/target-plan-page.component.part2.scss',
    './employee-period-page.component.scss',
    './employee-period-page.part2.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeePeriodPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly data = signal<EmployeePeriod | null>(null);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly openKpiId = signal<string | null>(null);
  protected readonly filter = signal<Filter>('ALL');
  protected readonly editing = signal(false);
  /** New-plan texts by KPI, then by employee. */
  protected readonly drafts = signal<Record<string, Record<string, string>>>({});
  protected readonly reason = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly saving = signal(false);

  ngOnInit(): void {
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          this.loading.set(true);
          this.failed.set(false);
          this.editing.set(false);
          this.notice.set(null);
          this.filter.set('ALL');
          const year = Number(params.get('year'));
          const period = (params.get('period') ?? 'YEAR').toUpperCase();
          return this.employeeApi
            .me()
            .pipe(switchMap((me) => this.api.getPeriod(me.departmentId, year, period)));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (data) => this.apply(data),
        error: (error: unknown) => {
          this.noAccess.set(
            error instanceof HttpErrorResponse && (error.status === 403 || error.status === 404),
          );
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  private apply(data: EmployeePeriod): void {
    this.data.set(data);
    if (!data.kpis.some((k) => k.kpiId === this.openKpiId())) {
      const first = data.kpis.find((k) => tracked(k) && (k.target ?? 0) > 0) ?? data.kpis[0];
      this.openKpiId.set(first?.kpiId ?? null);
    }
    this.loading.set(false);
  }

  // ---------------------------------------------------------------- period

  protected readonly level = computed<Level>(() => {
    const code = this.data()?.period.code ?? 'YEAR';
    return code === 'YEAR' ? 'YEAR' : code.startsWith('Q') ? 'Q' : 'M';
  });

  protected readonly clock = computed(() => {
    const d = this.data();
    return d ? clockOf(d.period, d.today) : { day: 0, days: 1, standard: 0, left: 0 };
  });

  protected readonly ended = computed(() => this.data()?.period.state === 'ENDED');

  /** "năm 2026", "quý 4/2026", "tháng 12/2026". */
  protected periodName(code: string): string {
    const t = this.localization.employeePlan.period.periodName;
    const year = `${this.data()?.year ?? ''}`;
    if (code === 'YEAR') {
      return t.YEAR.replace('{year}', year);
    }
    return (code.startsWith('Q') ? t.Q : t.M).replace('{n}', code.slice(1)).replace('{year}', year);
  }

  protected shortName(code: string): string {
    const t = this.localization.employeePlan.period;
    if (code === 'YEAR') {
      return t.fullYear.replace('{year}', `${this.data()?.year ?? ''}`);
    }
    return (code.startsWith('Q') ? t.quarter : t.month).replace('{n}', code.slice(1));
  }

  /** Full year and the four quarters; on a quarter or month page also the months of that quarter. */
  protected readonly nav = computed(() => {
    const d = this.data();
    if (!d) {
      return [];
    }
    const code = d.period.code;
    const quarter = code.startsWith('Q')
      ? Number(code.slice(1))
      : code.startsWith('M')
        ? Math.ceil(Number(code.slice(1)) / 3)
        : 0;
    const item = (c: string) => {
      const range =
        c === 'YEAR'
          ? { start: `${d.year}-01-01`, end: `${d.year}-12-31` }
          : periodRange(d.year, c);
      return { code: c, state: stateOf(range.start, range.end, d.today), current: c === code };
    };
    const items = ['YEAR', 'Q1', 'Q2', 'Q3', 'Q4'].map(item);
    const months = quarter ? [1, 2, 3].map((i) => item(`M${(quarter - 1) * 3 + i}`)) : [];
    return [...items, ...months];
  });

  protected go(code: string): void {
    const d = this.data();
    if (d && code !== d.period.code) {
      void this.router.navigate(['/target-allocation', d.year, code]);
    }
  }

  /** Quarter (Q1..Q4) that holds a month code (M1..M12). */
  protected quarterOf(month: string): string {
    return `Q${Math.ceil(Number(month.slice(1)) / 3)}`;
  }

  protected backToList(): void {
    void this.router.navigate(['/target-allocation']);
  }

  /** The running period of the same year, offered from an ended page. */
  protected readonly runningCode = computed(() => {
    const d = this.data();
    if (!d || d.today.slice(0, 4) !== `${d.year}`) {
      return null;
    }
    return `M${Number(d.today.slice(5, 7))}`;
  });

  // ---------------------------------------------------------------- KPI rows

  protected readonly rows = computed<KpiRow[]>(() => {
    const d = this.data();
    if (!d) {
      return [];
    }
    return d.kpis.map((k) => {
      const progress = progressOf(k.target, k.actual, this.clock(), d.period.state, tracked(k));
      const people = k.employees.filter((c) => (c.target ?? 0) > 0);
      const ok = people.filter((c) =>
        onTrack(progressOf(c.target, c.actual, this.clock(), d.period.state, tracked(k)).status),
      ).length;
      return { kpi: k, progress, ok, people: people.length };
    });
  });

  protected readonly counts = computed(() => {
    const counts: Record<Filter, number> = {
      ALL: 0,
      DONE: 0,
      ON_TRACK: 0,
      SLOW: 0,
      AT_RISK: 0,
      MISSED: 0,
      NONE: 0,
    };
    for (const r of this.rows()) {
      counts.ALL++;
      counts[r.progress.status]++;
    }
    return counts;
  });

  protected readonly filters = computed<Filter[]>(() =>
    this.ended() ? ['ALL', 'DONE', 'MISSED'] : ['ALL', 'DONE', 'ON_TRACK', 'SLOW', 'AT_RISK'],
  );

  protected readonly groups = computed(() => {
    const groups: { name: string; rows: KpiRow[] }[] = [];
    for (const r of this.rows()) {
      if (this.filter() !== 'ALL' && r.progress.status !== this.filter()) {
        continue;
      }
      const last = groups.at(-1);
      if (last?.name === r.kpi.groupName) {
        last.rows.push(r);
      } else {
        groups.push({ name: r.kpi.groupName, rows: [r] });
      }
    }
    return groups;
  });

  protected toggle(kpiId: string): void {
    this.openKpiId.set(this.openKpiId() === kpiId ? null : kpiId);
  }

  // ---------------------------------------------------------------- opened KPI

  protected readonly openKpi = computed(
    () => this.data()?.kpis.find((k) => k.kpiId === this.openKpiId()) ?? null,
  );

  /** Child columns of the employee grid: quarters of a year (months summed) or months of a quarter. */
  protected readonly childColumns = computed(() => {
    const d = this.data();
    if (!d || this.level() === 'M') {
      return [];
    }
    if (this.level() === 'YEAR') {
      return ['Q1', 'Q2', 'Q3', 'Q4'].map((code, i) => ({
        code,
        months: [i * 3, i * 3 + 1, i * 3 + 2],
        running: this.nav().find((n) => n.code === code)?.state === 'CURRENT',
      }));
    }
    const first = (Number(d.period.code.slice(1)) - 1) * 3;
    return [0, 1, 2].map((i) => {
      const code = `M${first + i + 1}`;
      const range = periodRange(d.year, code);
      return { code, months: [i], running: stateOf(range.start, range.end, d.today) === 'CURRENT' };
    });
  });

  protected readonly people = computed(() => {
    const d = this.data();
    const k = this.openKpi();
    if (!d || !k) {
      return [];
    }
    const names = new Map(d.employees.map((e) => [e.id, e]));
    const drafts = this.drafts()[k.kpiId] ?? {};
    const rows = k.employees
      // not assigned (no target, or 0 on a SUM KPI) and nothing done: not listed
      .filter(
        (c) => (c.target !== null && (c.target !== 0 || !zeroIsNone(k))) || (c.actual ?? 0) > 0,
      )
      .map((c) => {
        const text = drafts[c.employeeId];
        const typed = text === undefined ? c.target : fromInput(text, k.unit, 'trieu');
        const next = typed ?? null;
        const progress = progressOf(c.target, c.actual, this.clock(), d.period.state, tracked(k));
        const nextProgress = progressOf(next, c.actual, this.clock(), d.period.state, tracked(k));
        const children = this.childColumns().map((col) => {
          const points = col.months.map((i) => c.series[i]).filter((p) => p !== undefined);
          return {
            code: col.code,
            running: col.running,
            target: sumOf(points.map((p) => p.target)),
            actual: sumOf(points.map((p) => p.actual)),
          };
        });
        return {
          cell: c,
          person: names.get(c.employeeId),
          progress,
          next,
          nextProgress,
          invalid: typed === undefined,
          changed: next !== c.target,
          children,
        };
      });
    return rows.sort((a, b) => (a.progress.pct ?? 1e9) - (b.progress.pct ?? 1e9));
  });

  protected readonly openProgress = computed(() => {
    const d = this.data();
    const k = this.openKpi();
    return d && k ? progressOf(k.target, k.actual, this.clock(), d.period.state, tracked(k)) : null;
  });

  protected readonly chart = computed<PeriodChartModel | null>(() => {
    const d = this.data();
    const k = this.openKpi();
    if (!d || !k || !k.series.length) {
      return null;
    }
    const t = this.localization.employeePlan.period.chart;
    const byWeek = this.level() === 'M';
    const today = todayPosition(d.period, d.today, k.series.length);
    const currentIndex = today === null ? -1 : Math.min(k.series.length - 1, Math.floor(today));
    return {
      title: t.title.replace('{kpi}', k.code).replace('{by}', byWeek ? t.byWeek : t.byMonth),
      sub: (byWeek ? t.subWeek : t.sub).replace('{unit}', this.unitLabel(k)),
      hint: t.hint,
      legend: { target: t.target, actual: t.actual, future: t.future },
      aria: t.aria.replace('{kpi}', k.code),
      today,
      todayLabel: t.today.replace('{date}', this.date(d.today, true)),
      bars: k.series.map((p, i) => {
        const future = currentIndex >= 0 && i > currentIndex;
        const actual = future ? null : p.actual;
        const pct = p.target && actual !== null ? Math.round((actual / p.target) * 100) : null;
        const pointState = i < currentIndex || currentIndex < 0 ? 'ENDED' : 'CURRENT';
        const share = i === currentIndex && today !== null ? today - i : 1;
        const status = progressOf(
          p.target,
          actual,
          { day: 0, days: 1, standard: Math.round(share * 100), left: 0 },
          pointState,
          tracked(k),
        ).status;
        return {
          label: byWeek ? t.week.replace('{range}', p.label.replace('-', '–')) : p.label,
          target: p.target ?? 0,
          actual,
          targetText: this.show(p.target, k),
          actualText: this.show(actual, k),
          pctText: pct === null ? '—' : `${pct}%`,
          tone: toneOf(status),
          current: i === currentIndex,
          future,
        };
      }),
    };
  });

  // ---------------------------------------------------------------- reassigning

  protected startEdit(): void {
    this.drafts.set({});
    this.reason.set('');
    this.error.set(null);
    this.notice.set(null);
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    this.editing.set(false);
    this.drafts.set({});
    this.error.set(null);
  }

  protected setDraft(kpi: EmployeePeriodKpi, employeeId: string, text: string): void {
    this.drafts.update((d) => ({
      ...d,
      [kpi.kpiId]: { ...(d[kpi.kpiId] ?? {}), [employeeId]: text },
    }));
    this.error.set(null);
  }

  protected draftText(kpi: EmployeePeriodKpi, employeeId: string, target: number | null): string {
    return this.drafts()[kpi.kpiId]?.[employeeId] ?? this.input(target, kpi);
  }

  /** Per KPI with edits: the new total and whether it still matches the department plan. */
  protected readonly balance = computed(() => {
    const d = this.data();
    const result = new Map<string, { total: number | null; ok: boolean; changed: number }>();
    for (const [kpiId, texts] of Object.entries(this.drafts())) {
      const k = d?.kpis.find((x) => x.kpiId === kpiId);
      if (!k) {
        continue;
      }
      let total: number | null = 0;
      let changed = 0;
      for (const c of k.employees) {
        const text = texts[c.employeeId];
        const value = text === undefined ? c.target : fromInput(text, k.unit, 'trieu');
        if (value === undefined) {
          total = null;
          break;
        }
        if (value !== c.target) {
          changed++;
        }
        total = (total ?? 0) + (value ?? 0);
      }
      const ok =
        total !== null && (k.aggregationType !== 'SUM' || Math.abs(total - (k.target ?? 0)) < 1e-6);
      result.set(kpiId, { total, ok, changed });
    }
    return result;
  });

  protected readonly editSummary = computed(() => {
    const changed = [...this.balance().values()].filter((b) => b.changed > 0);
    const people = new Set<string>();
    for (const [kpiId, texts] of Object.entries(this.drafts())) {
      const k = this.data()?.kpis.find((x) => x.kpiId === kpiId);
      for (const c of k?.employees ?? []) {
        const text = texts[c.employeeId];
        if (text !== undefined && fromInput(text, k!.unit, 'trieu') !== c.target) {
          people.add(c.employeeId);
        }
      }
    }
    const editable = this.data()?.kpis.filter((k) => k.editable).length ?? 0;
    const unbalanced = [...this.balance().values()].filter((b) => !b.ok).length;
    return {
      changed: changed.length,
      people: people.size,
      editable,
      balanced: editable - unbalanced,
    };
  });

  protected save(): void {
    const d = this.data();
    const t = this.localization.employeePlan.period;
    if (!d) {
      return;
    }
    const cells: EmployeePeriodCellInput[] = [];
    for (const [kpiId, texts] of Object.entries(this.drafts())) {
      const k = d.kpis.find((x) => x.kpiId === kpiId)!;
      for (const c of k.employees) {
        const text = texts[c.employeeId];
        if (text === undefined) {
          continue;
        }
        const value = fromInput(text, k.unit, 'trieu');
        if (value === undefined || (value === null && c.target !== null)) {
          this.error.set(t.invalidNumber);
          return;
        }
        if (value !== null && value !== c.target) {
          cells.push({ kpiId, employeeId: c.employeeId, value });
        }
      }
      if (!this.balance().get(kpiId)?.ok) {
        this.error.set(
          t.mustMatch.replace('{kpi}', k.code).replace('{total}', this.exact(k.target, k)),
        );
        return;
      }
    }
    if (!cells.length) {
      this.error.set(t.nothingChanged);
      return;
    }
    if (!this.reason().trim()) {
      this.error.set(t.reasonRequired);
      return;
    }
    this.saving.set(true);
    this.api
      .savePeriod(d.departmentId, d.year, d.period.code, this.reason().trim(), cells)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.saving.set(false);
          this.editing.set(false);
          this.drafts.set({});
          this.apply(result);
          this.notice.set(t.saved.replace('{n}', `${cells.length}`));
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          const body = error.error as ApiResponse<unknown> | undefined;
          this.error.set([body?.message ?? t.saveFailed, ...(body?.errors ?? [])].join(' '));
        },
      });
  }

  // ---------------------------------------------------------------- display

  /** Totals that have to match: the full number, rounded only once they do. */
  protected exact(value: number | null, kpi: EmployeePeriodKpi): string {
    return this.balance().get(kpi.kpiId)?.ok === false
      ? toInput(value, kpi.unit, 'trieu')
      : this.show(value, kpi);
  }

  protected show(value: number | null | undefined, kpi: EmployeePeriodKpi): string {
    return value === null || value === undefined ? '—' : toShown(value, kpi.unit, 'trieu');
  }

  /** The new total of the KPI; no number while a cell cannot be read. */
  protected newTotal(kpi: EmployeePeriodKpi): string {
    const balance = this.balance().get(kpi.kpiId);
    return balance?.total === null ? '—' : this.exact(balance?.total ?? kpi.target, kpi);
  }

  protected input(value: number | null, kpi: EmployeePeriodKpi): string {
    return value === null ? '' : toInput(value, kpi.unit, 'trieu');
  }

  protected unitLabel(kpi: EmployeePeriodKpi): string {
    return unitName(kpi.unit, 'trieu', this.localization.targetPlan);
  }

  protected pct(value: number | null): string {
    return value === null ? '—' : `${value}%`;
  }

  protected gapText(gap: number | null): string {
    if (gap === null) {
      return '—';
    }
    const sign = gap > 0 ? '+' : gap < 0 ? '−' : '';
    return `${sign}${Math.abs(gap)}%`;
  }

  protected delta(next: number | null, now: number | null, kpi: EmployeePeriodKpi): string {
    const d = (next ?? 0) - (now ?? 0);
    return d === 0 ? '0' : `${d > 0 ? '+' : '−'}${this.show(Math.abs(d), kpi)}`;
  }

  protected max0(value: number): number {
    return Math.max(0, value);
  }

  protected tone(status: PeriodStatus): string {
    return toneOf(status);
  }

  /** dd/MM/yyyy, or dd/MM when short. */
  protected date(iso: string, short = false): string {
    const [y, m, d] = iso.split('-');
    return short ? `${d}/${m}` : `${d}/${m}/${y}`;
  }
}

function sumOf(values: (number | null)[]): number | null {
  return values.every((v) => v === null) ? null : values.reduce<number>((s, v) => s + (v ?? 0), 0);
}

function toneOf(status: PeriodStatus): 'ok' | 'warn' | 'err' | 'none' {
  return status === 'DONE' || status === 'ON_TRACK'
    ? 'ok'
    : status === 'SLOW'
      ? 'warn'
      : status === 'AT_RISK' || status === 'MISSED'
        ? 'err'
        : 'none';
}
