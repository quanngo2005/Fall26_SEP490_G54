import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanCompletion } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { SelectOption, UiSelectComponent } from '../../../shared/ui/ui-select.component';
import { ringPaths, smoothPath, TREND, trendX, trendY } from './completion-chart';

const MONTHS = 12;
const MONTHS_PER_QUARTER = 3;
const QUARTERS = [1, 2, 3, 4] as const;
/** The dropdown value of the whole year; 1-4 are its quarters. */
const WHOLE_YEAR = 0;
const TIP = { width: 156, height: 70, gap: 14 } as const;

/**
 * How far a published year, or the picked quarter of it, is met: KPIs by result (ring), the running total against the
 * target (area) and the KPI groups. Shown under an open year of the plan lists, for a branch (BM) or a department (DM).
 */
@Component({
  selector: 'app-plan-completion',
  imports: [UiSelectComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-completion.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    './plan-completion.component.scss',
    './plan-completion-trend.scss',
  ],
})
export class PlanCompletionComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(TargetPlanService);
  private readonly destroyRef = inject(DestroyRef);

  /** The branch or the department the plan belongs to. */
  readonly unitId = input.required<string>();
  readonly year = input.required<number>();

  protected readonly data = signal<PlanCompletion | null>(null);
  protected readonly failed = signal(false);
  /** The picked period; the charts follow it once its numbers have arrived. */
  protected readonly period = signal<number>(WHOLE_YEAR);
  /** The month under the pointer or picked with the arrow keys, counted from the start of the period. */
  protected readonly month = signal<number | null>(null);
  private request?: Subscription;

  protected readonly trend = TREND;
  protected readonly tip = TIP;
  protected readonly gridLines = [0, 50, 100].map((value) => ({ value, y: trendY(value) }));

  /** Every label below is of the numbers on screen, not of a period still loading. */
  protected readonly quarter = computed(() => this.data()?.quarter ?? null);
  private readonly monthCount = computed(() =>
    this.quarter() === null ? MONTHS : MONTHS_PER_QUARTER,
  );
  private readonly firstMonth = computed(
    () => ((this.quarter() ?? 1) - 1) * MONTHS_PER_QUARTER + 1,
  );
  protected readonly months = computed(() =>
    Array.from({ length: this.monthCount() }, (_, i) => ({
      number: this.firstMonth() + i,
      x: trendX(i + 1, this.monthCount()),
    })),
  );

  protected readonly periods = computed<SelectOption<number>[]>(() => {
    const text = this.localization.targetPlan.completion;
    const range = (from: number, to: number): string =>
      text.monthRange.replace('{from}', `${from}`).replace('{to}', `${to}`);
    const started = this.data()?.startedMonths ?? 0;
    return [
      { value: WHOLE_YEAR, label: text.year, sublabel: range(1, MONTHS) },
      ...QUARTERS.map((n) => {
        const to = n * MONTHS_PER_QUARTER;
        const from = to - MONTHS_PER_QUARTER + 1;
        return {
          value: n,
          label: text.quarter.replace('{n}', `${n}`),
          sublabel: range(from, to),
          disabled: started < from,
        };
      }),
    ];
  });

  protected readonly slices = computed(() => {
    const d = this.data();
    if (!d) {
      return [];
    }
    const paths = ringPaths([d.met, d.near, d.low, d.noData]);
    return (['met', 'near', 'low', 'noData'] as const)
      .map((id, i) => ({ id, count: d[id], path: paths[i] }))
      .filter((slice) => slice.count > 0);
  });

  /** The running total of the last started month, and what is missing to 100%. */
  protected readonly reached = computed(() => {
    const value = this.data()?.trend.actual.at(-1);
    return value === undefined ? null : { value, missing: Math.round((100 - value) * 10) / 10 };
  });

  protected readonly lines = computed(() => {
    const trend = this.data()?.trend;
    const x = (month: number): number => trendX(month, this.monthCount());
    const origin = { x: x(0), y: trendY(0) };
    const points = (trend?.actual ?? []).map((v, i) => ({ x: x(i + 1), y: trendY(v), value: v }));
    const actual = smoothPath([origin, ...points]);
    const lastX = x(points.length);
    return {
      actual,
      points,
      area: actual ? `${actual}L${lastX} ${origin.y}L${origin.x} ${origin.y}Z` : '',
      plan: smoothPath([
        origin,
        ...(trend?.plan ?? []).map((v, i) => ({
          x: x((i + 1) * this.monthsPerPlanStep()),
          y: trendY(v),
        })),
      ]),
    };
  });

  /** The marked month with its numbers; the plan of a year is only set at quarter ends. */
  protected readonly marked = computed(() => {
    const month = this.month();
    const trend = this.data()?.trend;
    const actual = month === null ? undefined : trend?.actual[month - 1];
    if (month === null || !trend || actual === undefined) {
      return null;
    }
    const plan = trend.plan[month / this.monthsPerPlanStep() - 1] ?? null;
    const x = trendX(month, this.monthCount());
    const fitsRight = x + TIP.gap + TIP.width <= TREND.width;
    return {
      month: this.firstMonth() + month - 1,
      actual,
      plan,
      x,
      y: trendY(actual),
      planY: plan === null ? null : trendY(plan),
      tipX: fitsRight ? x + TIP.gap : x - TIP.gap - TIP.width,
      tipY: Math.min(trendY(actual) + TIP.gap, TREND.bottom - TIP.height - 4),
    };
  });

  ngOnInit(): void {
    this.load();
  }

  protected pick(period: number): void {
    this.period.set(period);
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.request?.unsubscribe();
    this.request = this.api
      .completion(this.unitId(), this.year(), this.period() || null)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.month.set(null);
          this.data.set(data);
        },
        error: () => this.failed.set(true),
      });
  }

  /** A label of the year, or its quarter version with the number filled in. */
  protected label(ofYear: string, ofQuarter: string): string {
    const quarter = this.quarter();
    return quarter === null ? ofYear : ofQuarter.replace('{n}', `${quarter}`);
  }

  protected percent(value: number): string {
    const locale = this.i18n.currentLanguage() === 'en' ? 'en-GB' : 'vi-VN';
    return `${value.toLocaleString(locale, { maximumFractionDigits: 1 })}%`;
  }

  protected point(event: PointerEvent): void {
    const box = (event.currentTarget as SVGElement).getBoundingClientRect();
    const x = ((event.clientX - box.left) / box.width) * TREND.width;
    this.mark(Math.round(((x - TREND.left) / (TREND.right - TREND.left)) * this.monthCount()));
  }

  protected step(event: Event, by: number): void {
    event.preventDefault();
    this.mark((this.month() ?? (this.data()?.trend.actual.length ?? 0) - by) + by);
  }

  private monthsPerPlanStep(): number {
    return this.quarter() === null ? MONTHS_PER_QUARTER : 1;
  }

  private mark(month: number): void {
    const last = this.data()?.trend.actual.length ?? 0;
    this.month.set(last === 0 ? null : Math.min(Math.max(month, 1), last));
  }
}
