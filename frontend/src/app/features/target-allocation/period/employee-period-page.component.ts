import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { ActionIconComponent } from '../../../shared/ui';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePeriod, EmployeePeriodKpi } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { SalesKpiStatus } from '../../../core/sales-dashboard.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { toShown, unitName } from '../../target-setup/plan/plan-number';
import { zeroIsNone } from '../plan/employee-plan.store';
import { EmployeePeriodChartComponent, PeriodChartModel } from './employee-period-chart.component';
import {
  clockOf,
  onTrack,
  periodRange,
  Progress,
  progressOf,
  stateOf,
  todayPosition,
} from './period-progress';

const CONCLUDED = ['MET', 'ON_TRACK', 'SLOW', 'AT_RISK', 'NOT_MET'] as const;
/** OTHER holds every KPI without a conclusion: no target, no data, not started or unclassified. */
type Filter = 'ALL' | 'OTHER' | (typeof CONCLUDED)[number];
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
 * period that has not ended links to where its targets are adjusted.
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

  ngOnInit(): void {
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          this.loading.set(true);
          this.failed.set(false);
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
      const first =
        data.kpis.find((k) => CONCLUDED.some((s) => s === k.status) && (k.target ?? 0) > 0) ??
        data.kpis[0];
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
    return d ? clockOf(d) : { day: 0, days: 1, standard: 0, left: 0 };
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
      const progress = progressOf(k.target, k.actual, k);
      const people = k.employees.filter((c) => (c.target ?? 0) > 0);
      const ok = people.filter((c) => onTrack(c.status)).length;
      return { kpi: k, progress, ok, people: people.length };
    });
  });

  protected readonly counts = computed(() => {
    const counts: Record<Filter, number> = {
      ALL: 0,
      MET: 0,
      ON_TRACK: 0,
      SLOW: 0,
      AT_RISK: 0,
      NOT_MET: 0,
      OTHER: 0,
    };
    for (const r of this.rows()) {
      counts.ALL++;
      counts[filterOf(r.kpi.status)]++;
    }
    return counts;
  });

  protected readonly filters = computed<Filter[]>(() =>
    this.ended()
      ? ['ALL', 'MET', 'NOT_MET', 'OTHER']
      : ['ALL', 'MET', 'ON_TRACK', 'SLOW', 'AT_RISK', 'OTHER'],
  );

  protected readonly groups = computed(() => {
    const groups: { name: string; rows: KpiRow[] }[] = [];
    for (const r of this.rows()) {
      if (this.filter() !== 'ALL' && filterOf(r.kpi.status) !== this.filter()) {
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
    const rows = k.employees
      // not assigned (no target, or 0 on a SUM KPI) and nothing done: not listed
      .filter(
        (c) => (c.target !== null && (c.target !== 0 || !zeroIsNone(k))) || (c.actual ?? 0) > 0,
      )
      .map((c) => {
        const progress = progressOf(c.target, c.actual, c);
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
          children,
        };
      });
    return rows.sort((a, b) => (a.progress.pct ?? 1e9) - (b.progress.pct ?? 1e9));
  });

  protected readonly openProgress = computed(() => {
    const k = this.openKpi();
    return k ? progressOf(k.target, k.actual, k) : null;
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
        // Only a finished week or month is judged, and only against its own plan.
        const finished = i < currentIndex || (currentIndex < 0 && this.ended());
        const judged =
          finished &&
          pct !== null &&
          k.aggregationType === 'SUM' &&
          k.direction === 'HIGHER_BETTER';
        return {
          label: byWeek ? t.week.replace('{range}', p.label.replace('-', '–')) : p.label,
          target: p.target ?? 0,
          actual,
          targetText: this.show(p.target, k),
          actualText: this.show(actual, k),
          pctText: pct === null ? '—' : `${pct}%`,
          tone: !judged ? 'none' : (actual ?? 0) >= (p.target ?? 0) ? 'ok' : 'err',
          current: i === currentIndex,
          future,
        };
      }),
    };
  });

  /** Changes are made month by month on their own page, beginning with this period. */
  protected adjust(): void {
    const { year, period } = this.data()!;
    const month = Number(period.startDate.slice(5, 7));
    void this.router.navigate(['/target-allocation', year, 'adjust'], {
      queryParams: { month },
    });
  }

  // ---------------------------------------------------------------- display

  protected show(value: number | null | undefined, kpi: EmployeePeriodKpi): string {
    return value === null || value === undefined ? '—' : toShown(value, kpi.unit, 'trieu');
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

  protected max0(value: number): number {
    return Math.max(0, value);
  }

  protected tone(status: SalesKpiStatus | Filter): string {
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

function filterOf(status: SalesKpiStatus): Filter {
  return CONCLUDED.find((s) => s === status) ?? 'OTHER';
}

function toneOf(status: SalesKpiStatus | Filter): 'ok' | 'warn' | 'err' | 'none' {
  return status === 'MET' || status === 'ON_TRACK'
    ? 'ok'
    : status === 'SLOW'
      ? 'warn'
      : status === 'AT_RISK' || status === 'NOT_MET'
        ? 'err'
        : 'none';
}
