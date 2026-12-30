import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { formatValue, TIER_META, TIER_ORDER } from './performance-display';
import { buildDonutArcs } from './performance-conversion-donut.component';

export interface TierDistributionSlice {
  readonly tierCode: string;
  readonly count: number;
  readonly percent: number;
}

/**
 * Zone 3 Right Bottom card of Department Performance (`department-performance-main.svg`):
 * `Phân bố xếp loại nhân viên` — SVG Donut Chart (r=62/38) with 100% solid opaque slices
 * (`A1 #6d28d9 · A2 #065f46 · A3 #059669 · B #2563eb · C #cf3341`), and legend showing ONLY:
 * Bordered light-tinted tier badge (`30×20px`) · Tier Name · Count (`N NV`) · Share (`%`).
 */
@Component({
  selector: 'app-perf-tier-donut',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
@let dp = localization.departmentPerformance;
<section class="card" aria-labelledby="tier-donut-title">
  <div class="card-head head-bordered">
    <h2 id="tier-donut-title">{{bp.tierDonutTitle}}</h2>
    <span class="count-pill num">{{staffCountPill()}}</span>
  </div>

  @if (totalRanked() > 0) {
    <div class="tier-layout">
      <svg class="tier-svg" viewBox="0 0 136 136" role="img" [attr.aria-label]="bp.tierDonutTitle">
        @for (arc of arcs(); track arc.key) {
          <path [attr.d]="arc.d" [attr.fill]="arc.color" />
        }
        <text x="68" y="61" text-anchor="middle" dominant-baseline="central" class="center-num num">
          {{totalRanked()}}
        </text>
        <text x="68" y="80" text-anchor="middle" dominant-baseline="central" class="center-sub">
          {{dp.employeesUnit}}
        </text>
      </svg>

      <ul class="tier-legend">
        @for (row of normalizedTiers(); track row.code) {
          <li class="tier-row">
            <span
              class="tier-pill"
              [style.background]="row.bg"
              [style.border-color]="row.border"
              [style.color]="row.fg"
            >
              {{row.code}}
            </span>
            <span class="tier-name">{{row.name}}</span>
            <span class="tier-cnt num">{{row.count}} {{bp.tierUnitShort}}</span>
            <span class="tier-pct num">{{formatPct(row.percent)}}</span>
          </li>
        }
      </ul>
    </div>
  } @else {
    <p class="empty-box">{{dp.noMembers}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .head-bordered {
      border-bottom: 1px solid var(--line-row);
    }
    .tier-layout {
      display: grid;
      grid-template-columns: 132px minmax(0, 1fr);
      align-items: center;
      gap: 14px;
      padding: 12px 14px;
      flex: 1;
    }
    .tier-svg {
      width: 132px;
      height: 132px;
      display: block;
    }
    .center-num {
      fill: var(--navy);
      font-size: 20px;
      font-weight: 700;
    }
    .center-sub {
      fill: var(--faint);
      font-size: 10px;
    }
    .tier-legend {
      margin: 0;
      padding: 0;
      list-style: none;
      display: flex;
      flex-direction: column;
      gap: 8px;
      min-width: 0;
    }
    .tier-row {
      display: grid;
      grid-template-columns: 30px minmax(0, 1fr) auto auto;
      align-items: center;
      gap: 8px;
      font-size: 11px;
    }
    .tier-pill {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 30px;
      height: 20px;
      border: 1px solid transparent;
      border-radius: 5px;
      font-size: 10.5px;
      font-weight: 700;
    }
    .tier-name {
      color: var(--ink);
      font-weight: 700;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .tier-cnt {
      color: var(--ink);
      font-weight: 700;
      white-space: nowrap;
    }
    .tier-pct {
      color: var(--muted);
      font-size: 10.5px;
      min-width: 36px;
      text-align: right;
      white-space: nowrap;
    }
  `,
})
export class PerfTierDonutComponent extends LocalizedComponent {
  readonly tiers = input.required<readonly TierDistributionSlice[]>();
  readonly totalEmployees = input<number | null>(null);

  protected readonly totalRanked = computed(() =>
    this.tiers().reduce((sum, t) => sum + (t.count || 0), 0),
  );

  protected readonly staffCountPill = computed(() =>
    this.i18n.translate('branchPerformance.staffCountPill', {
      count: this.totalEmployees() ?? this.totalRanked(),
    }),
  );

  protected readonly normalizedTiers = computed(() => {
    const bp = this.localization.branchPerformance;
    const byCode = new Map(this.tiers().map((t) => [t.tierCode.toUpperCase(), t]));
    const total = this.totalRanked();
    const names: Record<'A1' | 'A2' | 'A3' | 'B' | 'C', string> = {
      A1: bp.tierNameA1,
      A2: bp.tierNameA2,
      A3: bp.tierNameA3,
      B: bp.tierNameB,
      C: bp.tierNameC,
    };
    return TIER_ORDER.map((code) => {
      const meta = TIER_META[code];
      const match = byCode.get(code);
      const count = match?.count ?? 0;
      const percent = match ? match.percent : total > 0 ? (count / total) * 100 : 0;
      return {
        ...meta,
        name: names[code],
        count,
        percent,
      };
    });
  });

  protected readonly arcs = computed(() =>
    buildDonutArcs(
      this.normalizedTiers().map((t) => ({ key: t.code, value: t.count, color: t.slice })),
      68,
      68,
      62,
      38,
    ),
  );

  protected formatPct(pct: number): string {
    return `${formatValue(this.i18n.currentLanguage(), pct, 1)}%`;
  }
}
