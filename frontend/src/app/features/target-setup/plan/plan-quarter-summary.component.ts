import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanHistory } from '../../../core/target-plan.models';
import { BarGroup, PlanBarsComponent } from './plan-charts.component';
import { pctOf } from './plan-number';

const sum = (values: (number | null)[]) => values.reduce<number>((total, v) => total + (v ?? 0), 0);
const signed = (pct: number) => `${pct >= 0 ? '+' : ''}${Math.round(pct)}%`;

/**
 * Side panel of a quarter card: the share of each quarter in the two previous years (actual) and in the plan, with
 * the shift against last year; the plan quarters with the change against the same quarter actual of last year; how
 * much of the target the two previous years reached. Follows the row picked in the card's table (its inputs).
 * Projected content (the card's buttons) goes at the bottom.
 */
@Component({
  selector: 'app-plan-quarter-summary',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlanBarsComponent],
  template: `
    @let t = localization.targetPlan.summary;
<section class="summary" [attr.aria-label]="t.title.replace('{year}', '' + year())">
  <h4>{{t.title.replace('{year}', '' + year())}}</h4>
  <app-plan-bars
    [groups]="view().shareBars"
    [legend]="[
      localization.targetPlan.col.actual.replace('{year}', '' + (year() - 2)),
      localization.targetPlan.col.actual.replace('{year}', '' + (year() - 1)),
      localization.targetPlan.col.plan.replace('{year}', '' + year()),
    ]"
    [palette]="sharePalette"
    [showValues]="true"
    [format]="percent"
    [heading]="t.shareTitle"
    [label]="t.shareTitle"
  />
  @if (view().shift; as shift) {
    <p class="shift">{{shift}}</p>
  }
  <table>
    <thead>
      <tr>
        <th scope="col">{{t.quarter}}</th>
        <th scope="col" class="nr">{{t.plan}}</th>
        <th scope="col" [attr.title]="t.shareHint">{{t.share}}</th>
        <th scope="col" class="nr">{{t.vsActual.replace('{year}', '' + (year() - 1))}}</th>
      </tr>
    </thead>
    <tbody>
      @for (r of view().rows; track r.q) {
        <tr>
          <th scope="row">Q{{r.q}}</th>
          <td class="nr">{{r.value}}</td>
          <td [attr.title]="t.shareHint">{{r.share === null ? '—' : r.share + '%'}}</td>
          <td class="nr" [class.up]="r.up === true" [class.down]="r.up === false">{{r.vs}}</td>
        </tr>
      }
    </tbody>
    <tfoot>
      <tr>
        <th scope="row">{{t.year}}</th>
        <td class="nr">{{view().total}}</td>
        <td
          colspan="2"
          class="nr"
          [class.up]="view().totalUp === true"
          [class.down]="view().totalUp === false"
        >
          {{view().totalVs}}
        </td>
      </tr>
    </tfoot>
  </table>
  <div class="tiles">
    @for (r of view().reach; track r.year) {
      <div class="tile">
        <small>{{t.reached.replace('{year}', '' + r.year)}}</small>
        <b>{{r.pct}}</b>
        <small>{{r.detail}}</small>
      </div>
    }
  </div>
  <ng-content />
</section>
  `,
  styleUrl: './plan-quarter-summary.component.scss',
})
export class PlanQuarterSummaryComponent extends LocalizedComponent {
  /** The plan year. */
  readonly year = input.required<number>();
  /** The 4 plan quarters. */
  readonly plan = input.required<(number | null)[]>();
  /** History of the scope (branch or department). */
  readonly history = input.required<PlanHistory[]>();
  /** Number without unit. */
  readonly tick = input<(v: number) => string>((v) => `${v}`);

  protected readonly sharePalette = ['#9fb4cc', '#eb6834', '#1baf7a'];
  protected readonly percent = (v: number) => `${v}%`;

  protected readonly view = computed(() => {
    const t = this.localization.targetPlan.summary;
    const tick = this.tick();
    const plan = this.plan();
    const year = this.year();
    const past = (y: number) => this.history().find((h) => h.year === y);
    const last = past(year - 1);
    const lastQuarters = last?.actualQuarters ?? [null, null, null, null];
    const total = plan.some((v) => v !== null) ? sum(plan) : null;
    const lastTotal = lastQuarters.some((v) => v !== null) ? sum(lastQuarters) : null;
    const change = (now: number | null, base: number | null) => {
      const pct = pctOf(now, base);
      return { vs: pct === null ? '—' : signed(pct), up: pct === null ? null : pct >= 0 };
    };
    const planShares = shares(plan);
    const rows = plan.map((v, i) => {
      const c = change(v, lastQuarters[i] ?? null);
      return {
        q: i + 1,
        value: v === null ? '—' : tick(v),
        share: v === null ? null : planShares[i],
        vs: c.vs,
        up: c.up,
      };
    });
    const totalChange = change(total, lastTotal);

    const reach = [year - 2, year - 1].map((y) => {
      const h = past(y);
      const actual = h?.actual ?? null;
      const target = h?.target ?? null;
      const ok = actual !== null && target !== null && target > 0;
      return {
        year: y,
        pct: ok ? `${Math.round((100 * actual) / target)}%` : '—',
        detail: ok
          ? t.reachedDetail.replace('{actual}', tick(actual)).replace('{target}', tick(target))
          : t.noData,
      };
    });

    // share of each quarter in its year: actual of the two previous years, then the plan
    const before = shares(past(year - 2)?.actualQuarters ?? []);
    const lastShares = shares(lastQuarters);
    const shift = (q: number) =>
      planShares[q] === null || lastShares[q] === null ? null : planShares[q]! - lastShares[q]!;
    const shareBars: BarGroup[] = [0, 1, 2, 3].map((q) => {
      const d = shift(q);
      return {
        label: `Q${q + 1}`,
        values: [before[q], lastShares[q], planShares[q]],
        // last year's actual share next to the plan share on the bar: two percentages, no "points" to decode
        note:
          lastShares[q] === null
            ? '—'
            : t.points.replace('{year}', `${year - 1}`).replace('{actual}', `${lastShares[q]}%`),
        noteTone: d === null || d === 0 ? 'muted' : d > 0 ? 'up' : 'down',
      };
    });
    // the quarter whose share moved most against last year, when it moved by 2 points or more
    const moved = [0, 1, 2, 3]
      .map((q) => ({ q, d: shift(q) }))
      .filter((x): x is { q: number; d: number } => x.d !== null && Math.abs(x.d) >= 2)
      .sort((a, b) => Math.abs(b.d) - Math.abs(a.d))[0];

    return {
      rows,
      total: total === null ? '—' : tick(total),
      totalVs:
        totalChange.vs === '—'
          ? '—'
          : t.yearVs.replace('{pct}', totalChange.vs).replace('{year}', `${year - 1}`),
      totalUp: totalChange.up,
      reach,
      shareBars,
      shift: moved
        ? t.shiftNote
            .replace('{q}', `${moved.q + 1}`)
            .replace('{plan}', `${planShares[moved.q]}%`)
            .replace('{year}', `${year - 1}`)
            .replace('{actual}', `${lastShares[moved.q]}%`)
        : null,
    };
  });
}

/**
 * Whole-number shares (%) of 4 quarters in their year, adding up to 100 (largest remainder); nulls when the year
 * has no value.
 */
export function shares(values: (number | null)[]): (number | null)[] {
  const total = sum(values);
  if (values.length !== 4 || !(total > 0)) {
    return [null, null, null, null];
  }
  const exact = values.map((v) => (100 * (v ?? 0)) / total);
  const parts = exact.map(Math.floor);
  const order = exact.map((v, i) => ({ i, r: v - Math.floor(v) })).sort((a, b) => b.r - a.r);
  const missing = 100 - sum(parts);
  for (let k = 0; k < missing; k++) {
    parts[order[k].i]++;
  }
  return parts;
}
