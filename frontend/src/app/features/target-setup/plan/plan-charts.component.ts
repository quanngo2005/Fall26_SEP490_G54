import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';

/** One group of horizontal bars: last-year target, last-year actual, plan (or any 3 series of the legend). */
export interface BarGroup {
  label: string;
  values: (number | null)[];
  /** Short text at the end of the group, e.g. the plan against last year's actual. */
  note?: string;
  noteTone?: 'up' | 'down' | 'muted';
  /** The row picked in the card's table: the group gets a highlight. */
  picked?: boolean;
  /** Formats this group's values when they have their own unit (else the chart's `format`). */
  format?: (v: number) => string;
}

const COLORS = ['#2a78d6', '#eb6834', '#1baf7a'];
const GROUP_H = 44;

/**
 * Horizontal bar groups drawn as plain SVG: departments of a KPI, KPIs of a department or quarter shares. With
 * `scale="group"` each group is scaled to its own largest value (groups of different units); the picked group is
 * highlighted so the chart follows the row selected in the table.
 */
@Component({
  selector: 'app-plan-bars',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="chart">
  @if (heading()) {
    <b class="bars-head">{{heading()}}</b>
  }
  <svg [attr.viewBox]="'0 0 300 ' + height()" role="img" [attr.aria-label]="label()">
    @for (group of layout(); track group.label) {
      @if (group.picked) {
        <rect
          x="0"
          [attr.y]="group.y"
          width="300"
          [attr.height]="groupHeight - 6"
          rx="4"
          class="picked"
        />
      }
      <text x="4" [attr.y]="group.y + 14" class="lbl" [class.on]="group.picked">
        {{group.label}}
      </text>
      @for (bar of group.bars; track $index) {
        <rect
          [attr.x]="barX"
          [attr.y]="bar.y"
          [attr.width]="bar.w"
          height="8"
          rx="2"
          [attr.fill]="bar.color"
        >
          <title>{{bar.title}}</title>
        </rect>
        @if (bar.text) {
          <text [attr.x]="barX + bar.w + 3" [attr.y]="bar.y + 7" class="bar-val">
            {{bar.text}}
          </text>
        }
      }
      @if (group.note) {
        <text x="296" [attr.y]="group.y + 18" [attr.class]="'note ' + (group.noteTone ?? '')">
          {{group.note}}
        </text>
      }
    }
  </svg>
  <figcaption class="legend">
    @for (name of legend(); track $index) {
      <span><i [style.background]="colors()[$index]"></i>{{name}}</span>
    }
  </figcaption>
</figure>
  `,
  styleUrl: './plan-charts.component.scss',
})
export class PlanBarsComponent extends LocalizedComponent {
  readonly groups = input.required<BarGroup[]>();
  readonly legend = input.required<string[]>();
  readonly heading = input('');
  readonly label = input('');
  readonly format = input<(v: number) => string>((v) => `${v}`);
  /** `shared`: one scale for every group; `group`: each group scaled to its own largest value. */
  readonly scale = input<'shared' | 'group'>('shared');
  /** Writes each value at the end of its bar (short values such as shares). */
  readonly showValues = input(false);
  readonly palette = input<string[]>(COLORS);

  protected readonly colors = this.palette;
  protected readonly groupHeight = GROUP_H;
  protected readonly barX = 110;
  protected readonly height = computed(() => Math.max(40, this.groups().length * GROUP_H));
  protected readonly layout = computed(() => {
    const all = Math.max(1, ...this.groups().flatMap((g) => g.values.map((v) => v ?? 0)));
    const withNotes = this.groups().some((g) => g.note);
    const room = (withNotes ? 130 : 180) - (this.showValues() ? 26 : 0);
    return this.groups().map((g, i) => {
      const max = this.scale() === 'group' ? Math.max(1, ...g.values.map((v) => v ?? 0)) : all;
      const format = g.format ?? this.format();
      return {
        label: g.label,
        picked: !!g.picked,
        note: g.note ?? null,
        noteTone: g.noteTone,
        y: i * GROUP_H,
        bars: g.values.map((v, j) => ({
          y: i * GROUP_H + 4 + j * 11,
          w: Math.max(1, (room * (v ?? 0)) / max),
          color: this.palette()[j],
          title: `${g.label} · ${this.legend()[j]}: ${v === null ? '—' : format(v)}`,
          text: this.showValues() && v !== null ? format(v) : '',
        })),
      };
    });
  });
}

const TARGET = '#2a78d6';
const ACTUAL = '#eb6834';
/** Chart frame (viewBox 640 × 300): plot area and the x of each period. */
const PLOT_TOP = 34;
const PLOT_BOTTOM = 246;
const xAt = (i: number, points: number) => 64 + (i * 560) / (points - 1);

/** Polyline point lists of the consecutive non-null values (a null breaks the line). */
function runs(
  values: (number | null)[],
  start: number,
  y: (v: number) => number,
  qx: (i: number) => number,
): string[] {
  const out: string[] = [];
  let run: string[] = [];
  values.forEach((v, i) => {
    if (v === null) {
      if (run.length) out.push(run.join(' '));
      run = [];
    } else {
      run.push(`${qx(start + i)},${y(v)}`);
    }
  });
  if (run.length) out.push(run.join(' '));
  return out;
}

/**
 * Quarters of the two previous years and the plan year as two lines: target (past quarter targets, then the plan
 * quarters being split, dashed) and actual (past quarters). The plan year is shaded; each point has a tooltip.
 */
@Component({
  selector: 'app-plan-quarter-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let t = localization.targetPlan.chart;
<figure class="chart">
  <header class="chart-head">
    <div>
      <b>{{heading()}}</b>
      <small>{{t.subtitle.replace('{year}', '' + planYear())}}</small>
    </div>
    <figcaption class="legend">
      <span><i class="ln" [style.border-color]="colors.target"></i>{{t.target}}</span>
      <span><i class="ln" [style.border-color]="colors.actual"></i>{{t.actual}}</span>
      <span
        ><i class="ln dash" [style.border-color]="colors.target"></i
        >{{t.planYear.replace('{year}', '' + planYear())}}</span
      >
    </figcaption>
  </header>
  <svg viewBox="0 0 640 300" role="img" [attr.aria-label]="label()">
    <rect
      [attr.x]="chart().planX"
      [attr.y]="top - 14"
      [attr.width]="636 - chart().planX"
      [attr.height]="bottom - top + 14"
      class="plan-zone"
    />
    <text [attr.x]="(chart().planX + 636) / 2" [attr.y]="top - 2" class="zone-lbl">
      {{t.planYear.replace('{year}', '' + planYear())}}
    </text>
    @for (g of chart().grid; track $index) {
      <line x1="56" x2="636" [attr.y1]="g.y" [attr.y2]="g.y" class="grid-line" />
      <text x="50" [attr.y]="g.y + 4" class="tick end">{{g.text}}</text>
    }
    @for (b of chart().dividers; track $index) {
      <line [attr.x1]="b" [attr.x2]="b" [attr.y1]="top - 14" y2="286" class="divider" />
    }
    @for (p of chart().target; track $index) {
      <polyline [attr.points]="p" fill="none" [attr.stroke]="colors.target" stroke-width="2.5" />
    }
    @for (p of chart().plan; track $index) {
      <polyline
        [attr.points]="p"
        fill="none"
        [attr.stroke]="colors.target"
        stroke-width="2.5"
        stroke-dasharray="6 4"
      />
    }
    @for (p of chart().actual; track $index) {
      <polyline [attr.points]="p" fill="none" [attr.stroke]="colors.actual" stroke-width="2.5" />
    }
    @for (d of chart().dots; track $index) {
      <circle
        [attr.cx]="d.x"
        [attr.cy]="d.y"
        r="4"
        fill="#fff"
        [attr.stroke]="d.color"
        stroke-width="2"
      >
        <title>{{d.title}}</title>
      </circle>
    }
    @for (v of chart().values; track $index) {
      <text [attr.x]="v.x" [attr.y]="v.y" class="val">{{v.text}}</text>
    }
    @for (q of chart().periods; track $index) {
      <text [attr.x]="q.x" y="264" class="tick mid">{{q.text}}</text>
    }
    @for (y of chart().years; track $index) {
      <text [attr.x]="y.x" y="282" class="year">{{y.text}}</text>
    }
  </svg>
</figure>
  `,
  styleUrl: './plan-charts.component.scss',
})
export class PlanQuarterChartComponent extends LocalizedComponent {
  /** Quarter targets of the two previous years, oldest first (8 values). */
  readonly target = input.required<(number | null)[]>();
  /** Quarter actuals of the two previous years, oldest first (8 values). */
  readonly actual = input.required<(number | null)[]>();
  /** The 4 quarters (or 12 months) of the plan year. */
  readonly plan = input.required<(number | null)[]>();
  /** Actuals achieved so far in the plan year (4 quarters or 12 months, optional). */
  readonly planActual = input<(number | null)[]>([]);
  /** The two previous years, oldest first. */
  readonly years = input.required<number[]>();
  readonly heading = input('');
  readonly label = input('');
  /** Number without unit (axis, labels); `format` adds the unit (tooltips). */
  readonly tick = input<(v: number) => string>((v) => `${v}`);
  readonly format = input<(v: number) => string>((v) => `${v}`);
  /** Periods per year: 4 quarters (the series above have 8 / 4 values) or 12 months (24 / 12). */
  readonly per = input<4 | 12>(4);

  protected readonly colors = { target: TARGET, actual: ACTUAL };
  protected readonly top = PLOT_TOP;
  protected readonly bottom = PLOT_BOTTOM;
  protected readonly planYear = computed(() => (this.years().at(-1) ?? 0) + 1);

  protected readonly chart = computed(() => {
    const target = this.target();
    const actual = this.actual();
    const plan = this.plan();
    const planActual = this.planActual();
    const allActual = planActual.length ? [...actual, ...planActual] : actual;
    const tick = this.tick();
    const format = this.format();
    const t = this.localization.targetPlan.chart;
    const values = [...target, ...allActual, ...plan].filter((v): v is number => v !== null);
    // round axis steps (1, 2, 2.5 or 5 × 10^n) so the y labels read 0 / 3 / 6 / 9, never 2,9333
    const top = Math.max(1, ...values) * 1.05;
    const step = niceStep(top / 3);
    const lines = Math.ceil(top / step);
    const max = step * lines;
    const y = (v: number) => PLOT_BOTTOM - (v / max) * (PLOT_BOTTOM - PLOT_TOP);
    const per = this.per();
    const past = 2 * per;
    const qx = (i: number) => xAt(i, 3 * per);
    const prefix = per === 4 ? 'Q' : 'T';
    const years = [...this.years(), this.planYear()];
    const name = (i: number) => `${prefix}${(i % per) + 1}/${years[Math.floor(i / per)]}`;
    const text = (v: number | null) => (v === null ? '—' : format(v));
    const pastTitle = (i: number) => {
      const reach = target[i] && actual[i] !== null ? (100 * actual[i]!) / target[i]! : null;
      return [
        name(i),
        `${t.target} ${text(target[i])}`,
        `${t.actual} ${text(actual[i])}`,
        ...(reach === null ? [] : [t.reach.replace('{pct}', `${Math.round(reach)}%`)]),
      ].join(' · ');
    };
    return {
      planX: (qx(past - 1) + qx(past)) / 2,
      dividers: [(qx(per - 1) + qx(per)) / 2, (qx(past - 1) + qx(past)) / 2],
      grid: Array.from({ length: lines + 1 }, (_, k) => ({ y: y(step * k), text: tick(step * k) })),
      target: runs(target, 0, y, qx),
      // the dashed plan line starts from the last past target so the two read as one line
      plan: runs([target[past - 1] ?? null, ...plan], past - 1, y, qx).filter((p) =>
        p.includes(' '),
      ),
      actual: runs(allActual, 0, y, qx),
      dots: [
        ...target.map((v, i) => ({ v, i, color: TARGET, title: pastTitle(i) })),
        ...actual.map((v, i) => ({ v, i, color: ACTUAL, title: pastTitle(i) })),
        ...plan.map((v, i) => ({
          v,
          i: past + i,
          color: TARGET,
          title: `${name(past + i)} · ${t.planYear.replace('{year}', `${this.planYear()}`)} ${text(v)}`,
        })),
        ...planActual.map((v, i) => {
          const pVal = plan[i] ?? null;
          const reach = pVal && v !== null ? (100 * v) / pVal : null;
          return {
            v,
            i: past + i,
            color: ACTUAL,
            title: [
              name(past + i),
              `${t.planYear.replace('{year}', `${this.planYear()}`)} ${text(pVal)}`,
              `${t.actual} ${text(v)}`,
              ...(reach === null ? [] : [t.reach.replace('{pct}', `${Math.round(reach)}%`)]),
            ].join(' · '),
          };
        }),
      ]
        .filter((d) => d.v !== null)
        .map((d) => ({ x: qx(d.i), y: y(d.v!), color: d.color, title: d.title })),
      // 12 month values would overlap: only the quarters carry value labels
      values:
        per === 4
          ? plan
              .map((v, i) => ({ v, i }))
              .filter((p) => p.v !== null)
              .map((p) => ({ x: qx(past + p.i), y: y(p.v!) - 10, text: tick(p.v!) }))
          : [],
      // months are labelled every quarter (T1, T4, T7, T10) so the axis stays readable
      periods: Array.from({ length: 3 * per }, (_, i) => i)
        .filter((i) => per === 4 || i % 3 === 0)
        .map((i) => ({ x: qx(i), text: `${prefix}${(i % per) + 1}` })),
      years: years.map((yr, k) => ({
        x: (qx(per * k) + qx(per * k + per - 1)) / 2,
        text: `${yr}`,
      })),
    };
  });
}

/** Smallest of 1, 2, 2.5, 5 × 10^n that is at least `raw`. */
export function niceStep(raw: number): number {
  const power = 10 ** Math.floor(Math.log10(raw));
  return ([1, 2, 2.5, 5, 10].find((m) => m * power >= raw) ?? 10) * power;
}
