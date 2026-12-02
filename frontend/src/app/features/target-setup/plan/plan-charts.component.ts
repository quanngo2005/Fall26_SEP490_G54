import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';

/** One group of horizontal bars: last-year target, last-year actual, plan. */
export interface BarGroup {
  label: string;
  values: (number | null)[];
}

const COLORS = ['#2a78d6', '#eb6834', '#1baf7a'];

/** Department comparison of one KPI (target / actual of last year and the plan), drawn as plain SVG. */
@Component({
  selector: 'app-plan-bars',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="chart">
  <svg [attr.viewBox]="'0 0 300 ' + height()" role="img" [attr.aria-label]="label()">
    @for (group of layout(); track group.label) {
      <text x="0" [attr.y]="group.y + 14" class="lbl">{{group.label}}</text>
      @for (bar of group.bars; track $index) {
        <rect
          x="110"
          [attr.y]="bar.y"
          [attr.width]="bar.w"
          height="8"
          rx="2"
          [attr.fill]="bar.color"
        >
          <title>{{bar.title}}</title>
        </rect>
      }
    }
  </svg>
  <figcaption class="legend">
    @for (name of legend(); track $index) {
      <span><i [style.background]="colors[$index]"></i>{{name}}</span>
    }
  </figcaption>
</figure>
  `,
  styleUrl: './plan-charts.component.scss',
})
export class PlanBarsComponent extends LocalizedComponent {
  readonly groups = input.required<BarGroup[]>();
  readonly legend = input.required<string[]>();
  readonly label = input('');
  readonly format = input<(v: number) => string>((v) => `${v}`);
  protected readonly colors = COLORS;
  protected readonly height = computed(() => Math.max(40, this.groups().length * 44));
  protected readonly layout = computed(() => {
    const max = Math.max(1, ...this.groups().flatMap((g) => g.values.map((v) => v ?? 0)));
    return this.groups().map((g, i) => ({
      label: g.label,
      y: i * 44,
      bars: g.values.map((v, j) => ({
        y: i * 44 + 4 + j * 11,
        w: Math.max(1, (180 * (v ?? 0)) / max),
        color: COLORS[j],
        title: `${this.legend()[j]}: ${v === null ? '—' : this.format()(v)}`,
      })),
    }));
  });
}

/** Quarters of the two previous years (actual) and the plan, drawn as two polylines. */
@Component({
  selector: 'app-plan-quarter-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="chart">
  <svg viewBox="0 0 480 150" role="img" [attr.aria-label]="label()">
    @for (g of [0, 1, 2]; track g) {
      <line x1="30" x2="470" [attr.y1]="20 + g * 50" [attr.y2]="20 + g * 50" class="grid-line" />
    }
    <polyline [attr.points]="lines().actual" fill="none" stroke="#eb6834" stroke-width="2" />
    <polyline
      [attr.points]="lines().plan"
      fill="none"
      stroke="#1baf7a"
      stroke-width="2"
      stroke-dasharray="5 4"
    />
    @for (p of lines().dots; track $index) {
      <circle [attr.cx]="p.x" [attr.cy]="p.y" r="3" [attr.fill]="p.color">
        <title>{{p.title}}</title>
      </circle>
    }
    @for (t of lines().ticks; track $index) {
      <text [attr.x]="t.x" y="146" class="tick">{{t.text}}</text>
    }
  </svg>
  <figcaption class="legend">
    <span><i style="background: #eb6834"></i>{{localization.targetPlan.chart.actual}}</span>
    <span><i style="background: #1baf7a"></i>{{localization.targetPlan.chart.plan}}</span>
  </figcaption>
</figure>
  `,
  styleUrl: './plan-charts.component.scss',
})
export class PlanQuarterChartComponent extends LocalizedComponent {
  /** 8 actual quarters (two years, oldest first) then the 4 plan quarters. */
  readonly actual = input.required<(number | null)[]>();
  readonly plan = input.required<(number | null)[]>();
  readonly years = input.required<number[]>();
  readonly label = input('');
  readonly format = input<(v: number) => string>((v) => `${v}`);

  protected readonly lines = computed(() => {
    const all = [...this.actual(), ...this.plan()].filter((v): v is number => v !== null);
    const max = Math.max(1, ...all);
    const x = (i: number) => 30 + (i * 440) / 11;
    const y = (v: number) => 120 - (v / max) * 100;
    const point = (v: number | null, i: number) => (v === null ? null : `${x(i)},${y(v)}`);
    const actualPts = this.actual()
      .map(point)
      .filter((p): p is string => p !== null);
    const last = this.actual()[7] ?? null;
    const planPts = [
      last === null ? null : point(last, 7),
      ...this.plan().map((v, i) => point(v, 8 + i)),
    ].filter((p): p is string => p !== null);
    const years = [...this.years(), (this.years().at(-1) ?? 0) + 1];
    return {
      actual: actualPts.join(' '),
      plan: planPts.join(' '),
      dots: [
        ...this.actual().map((v, i) => ({ v, i, color: '#eb6834' })),
        ...this.plan().map((v, i) => ({ v, i: 8 + i, color: '#1baf7a' })),
      ]
        .filter((d) => d.v !== null)
        .map((d) => ({ x: x(d.i), y: y(d.v!), color: d.color, title: this.format()(d.v!) })),
      ticks: Array.from({ length: 12 }, (_, i) => ({
        x: x(i) - 12,
        text: `Q${(i % 4) + 1}/${String(years[Math.floor(i / 4)] ?? '').slice(2)}`,
      })),
    };
  });
}
