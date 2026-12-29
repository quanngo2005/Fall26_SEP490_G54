import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  signal,
} from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';

/** Last year's target, last year's actual and the plan, in every table and chart of the plan. */
/** `past`: the result of a year that is over; `actual` is kept for the year that runs. */
export const CHART_COLORS = {
  target: '#64748b',
  actual: '#34a58a',
  plan: '#3d5f9f',
  past: '#a9b6c6',
} as const;

/** Plot area in px: it keeps its height, the width follows the table. */
const LEFT = 88;
const TOP = 18;
const BOTTOM = 146;
const HEIGHT = 186;

/** Point lists of the consecutive non-null values (a null breaks the line). */
function runs(
  values: (number | null)[],
  start: number,
  y: (v: number) => number,
  x: (i: number) => number,
): string[] {
  const out: string[][] = [[]];
  values.forEach((v, i) => {
    if (v === null) {
      out.push([]);
    } else {
      out.at(-1)!.push(`${x(start + i)},${y(v)}`);
    }
  });
  return out.filter((run) => run.length > 1).map((run) => run.join(' '));
}

/**
 * Quarters or months of the two previous years and the plan year: target and actual lines, then the plan being split
 * (dashed, on a shaded background). The title line takes the buttons of the KPI; without any number only that line
 * is shown.
 */
@Component({
  selector: 'app-plan-period-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let t = localization.targetPlan.chart;
<figure>
  <header>
    <b>{{heading()}}</b>
    @if (hasNumbers()) {
      <figcaption>
        <span><i [style.border-color]="colors.target"></i>{{t.target}}</span>
        <span><i [style.border-color]="colors.actual"></i>{{t.actual}}</span>
        <span
          ><i class="dash" [style.border-color]="colors.plan"></i
          >{{t.planYear.replace('{year}', '' + planYear())}}</span
        >
      </figcaption>
    }
    <ng-content />
  </header>
  @if (hasNumbers()) {
    @let c = chart();
    <svg
      [attr.viewBox]="'0 0 ' + width() + ' ' + height"
      [attr.height]="height"
      role="img"
      [attr.aria-label]="heading()"
    >
      <rect
        [attr.x]="c.planX"
        [attr.y]="0"
        [attr.width]="width() - 10 - c.planX"
        [attr.height]="bottom"
        class="plan-zone"
      />
      @for (g of c.grid; track $index) {
        <line
          [attr.x1]="left"
          [attr.x2]="width() - 10"
          [attr.y1]="g.y"
          [attr.y2]="g.y"
          class="grid-line"
        />
        <text [attr.x]="left - 8" [attr.y]="g.y + 4" class="tick end">{{g.text}}</text>
      }
      @for (x of c.dividers; track $index) {
        <line [attr.x1]="x" [attr.x2]="x" y1="0" [attr.y2]="height - 12" class="divider" />
      }
      @for (line of c.lines; track $index) {
        <polyline
          [attr.points]="line.points"
          [attr.stroke]="line.color"
          [attr.stroke-dasharray]="line.dash ? '5 4' : null"
        />
      }
      @for (d of c.dots; track $index) {
        <circle [attr.cx]="d.x" [attr.cy]="d.y" r="9" fill="transparent">
          <title>{{d.title}}</title>
        </circle>
        @if (d.plan) {
          <circle [attr.cx]="d.x" [attr.cy]="d.y" r="3" [attr.fill]="colors.plan" class="dot" />
        }
        @if (d.text) {
          <text [attr.x]="d.x" [attr.y]="d.y - 9" class="value">{{d.text}}</text>
        }
      }
      @for (p of c.periods; track $index) {
        <text [attr.x]="p.x" [attr.y]="bottom + 17" class="tick">{{p.text}}</text>
      }
      @for (y of c.years; track y.text) {
        <text [attr.x]="y.x" [attr.y]="bottom + 34" class="tick year">{{y.text}}</text>
      }
    </svg>
  }
</figure>
  `,
  styleUrl: './plan-charts.component.scss',
})
export class PlanPeriodChartComponent extends LocalizedComponent {
  /** Targets of the two previous years, oldest first (2 × 4 quarters or 2 × 12 months). */
  readonly target = input.required<(number | null)[]>();
  readonly actual = input.required<(number | null)[]>();
  /** The 4 quarters (or 12 months) of the plan year. */
  readonly plan = input.required<(number | null)[]>();
  /** Actuals of the plan year so far. */
  readonly planActual = input<(number | null)[]>([]);
  readonly planYear = input.required<number>();
  readonly heading = input('');
  /** Number without unit (axis, labels); `format` adds the unit (tooltips). */
  readonly tick = input<(v: number) => string>((v) => `${v}`);
  readonly format = input<(v: number) => string>((v) => `${v}`);

  protected readonly colors = CHART_COLORS;
  protected readonly left = LEFT;
  protected readonly bottom = BOTTOM;
  protected readonly height = HEIGHT;
  protected readonly width = signal(1200);

  constructor() {
    super();
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const observer = new ResizeObserver(([entry]) =>
      this.width.set(Math.max(320, Math.round(entry.contentRect.width))),
    );
    observer.observe(host);
    inject(DestroyRef).onDestroy(() => observer.disconnect());
  }

  protected readonly hasNumbers = computed(() =>
    [...this.target(), ...this.actual(), ...this.plan(), ...this.planActual()].some((v) => !!v),
  );

  protected readonly chart = computed(() => {
    const target = this.target();
    const plan = this.plan();
    const actual = [...this.actual(), ...this.planActual()];
    const per = plan.length;
    const past = 2 * per;
    const tick = this.tick();
    const t = this.localization.targetPlan.chart;
    // round axis steps (1, 2, 2.5 or 5 × 10^n) so the labels read 0 / 3 / 6 / 9, never 2,9333
    const max = Math.max(...[...target, ...actual, ...plan].map((v) => v ?? 0)) * 1.05;
    const step = niceStep(max / 4);
    const lines = Math.ceil(max / step);
    const y = (v: number) => BOTTOM - (v / (step * lines)) * (BOTTOM - TOP);
    const gap = (this.width() - 10 - LEFT) / (3 * per);
    const x = (i: number) => LEFT + gap * (i + 0.5);
    const years = [this.planYear() - 2, this.planYear() - 1, this.planYear()];
    const prefix = per === 4 ? 'Q' : 'T';
    const title = (i: number) => {
      const goal = i < past ? target[i] : plan[i - past];
      const done = actual[i] ?? null;
      return [
        `${prefix}${(i % per) + 1}/${years[Math.floor(i / per)]}`,
        ...(goal === null ? [] : [`${t.target} ${this.format()(goal)}`]),
        ...(done === null ? [] : [`${t.actual} ${this.format()(done)}`]),
        ...(goal && done !== null
          ? [t.reach.replace('{pct}', `${Math.round((100 * done) / goal)}%`)]
          : []),
      ].join(' · ');
    };
    const line = (values: (number | null)[], start: number, color: string, dash = false) =>
      runs(values, start, y, x).map((points) => ({ points, color, dash }));
    return {
      planX: LEFT + gap * past,
      dividers: [LEFT + gap * per, LEFT + gap * past],
      grid: Array.from({ length: lines + 1 }, (_, k) => ({ y: y(step * k), text: tick(step * k) })),
      lines: [
        ...line(target, 0, CHART_COLORS.target),
        // the plan starts from the last past target so the two read as one line
        ...line([target[past - 1] ?? null, ...plan], past - 1, CHART_COLORS.plan, true),
        ...line(actual, 0, CHART_COLORS.actual),
      ],
      dots: [
        ...target.map((v, i) => ({ v, i, plan: false })),
        ...actual.map((v, i) => ({ v, i, plan: false })),
        ...plan.map((v, i) => ({ v, i: past + i, plan: true })),
      ]
        .filter((d) => d.v !== null)
        .map((d) => {
          const text = d.plan ? tick(d.v!) : '';
          return {
            x: x(d.i),
            y: y(d.v!),
            plan: d.plan,
            title: title(d.i),
            // a label wider than its period would run into the next one
            text: text.length * 6 < gap ? text : '',
          };
        }),
      periods: Array.from({ length: 3 * per }, (_, i) => i)
        .filter((i) => gap > 24 || i % 3 === 0)
        .map((i) => ({ x: x(i), text: `${prefix}${(i % per) + 1}` })),
      years: years.map((year, k) => ({ x: LEFT + gap * per * (k + 0.5), text: `${year}` })),
    };
  });
}

/** Smallest of 1, 2, 2.5, 5 × 10^n that is at least `raw`. */
export function niceStep(raw: number): number {
  const power = 10 ** Math.floor(Math.log10(raw));
  return ([1, 2, 2.5, 5, 10].find((m) => m * power >= raw) ?? 10) * power;
}
