import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanHistory } from '../../../core/target-plan.models';
import { pctOf } from './plan-number';

const sum = (values: (number | null)[]) => values.reduce<number>((total, v) => total + (v ?? 0), 0);
const signed = (pct: number) => `${pct >= 0 ? '+' : ''}${Math.round(pct)}%`;

/**
 * Side panel of a quarter card: the plan quarters with their share of the year and the change against the same
 * quarter actual of last year, how much of the target the two previous years reached, and the strongest quarter.
 * Projected content (the suggestion button) goes at the bottom.
 */
@Component({
  selector: 'app-plan-quarter-summary',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let t = localization.targetPlan.summary;
<section class="summary" [attr.aria-label]="t.title.replace('{year}', '' + year())">
  <h4>{{t.title.replace('{year}', '' + year())}}</h4>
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
          <td [attr.title]="t.shareHint">
            <span class="bar"><i [style.width.%]="r.share ?? 0"></i></span>
            <small>{{r.share === null ? '—' : r.share + '%'}}</small>
          </td>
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
  @if (view().season; as season) {
    <p class="season">{{season}}</p>
  }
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
    const rows = plan.map((v, i) => {
      const c = change(v, lastQuarters[i] ?? null);
      return {
        q: i + 1,
        value: v === null ? '—' : tick(v),
        share: v === null || !total ? null : Math.round((100 * v) / total),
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

    // the quarter with the largest share of the actuals of the two previous years
    const totals = [0, 1, 2, 3].map((q) =>
      sum([past(year - 2)?.actualQuarters[q] ?? null, past(year - 1)?.actualQuarters[q] ?? null]),
    );
    const all = sum(totals);
    const top = totals.indexOf(Math.max(...totals));
    const season =
      all > 0
        ? t.season
            .replace('{q}', `${top + 1}`)
            .replace('{pct}', `${Math.round((100 * totals[top]) / all)}%`)
        : null;

    return {
      rows,
      total: total === null ? '—' : tick(total),
      totalVs:
        totalChange.vs === '—'
          ? '—'
          : t.yearVs.replace('{pct}', totalChange.vs).replace('{year}', `${year - 1}`),
      totalUp: totalChange.up,
      reach,
      season,
    };
  });
}
