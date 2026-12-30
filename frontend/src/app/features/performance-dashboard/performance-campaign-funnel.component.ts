import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { CampaignSummary } from '../../core/campaign.models';
import { campaignConversionRate, formatValue, NOT_AVAILABLE } from './performance-display';

/**
 * Zone 2 Right card of Department Performance (`department-performance-main.svg`):
 * `Tiếp cận & Chuyển đổi` — summary strip + vertically scrollable dual horizontal bars
 * comparing Reach (`#b9c6d4`) vs Conversion (`#2563eb`) per campaign on a 0%–100% scale.
 */
@Component({
  selector: 'app-perf-campaign-funnel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
<section class="card" aria-labelledby="funnel-title">
  <div class="card-head">
    <h2 id="funnel-title">{{bp.funnelTitle}}</h2>
    <div class="legend" aria-hidden="true">
      <span class="leg-item"><i class="sw reach"></i>{{bp.funnelReach}}</span>
      <span class="leg-item leg-bold"><i class="sw conv"></i>{{bp.funnelConvert}}</span>
    </div>
  </div>

  @if (campaigns().length) {
    <div class="summary-strip">
      <span class="sum-part">
        <span class="sum-lbl">{{bp.funnelReachAvg}}:</span>
        <b class="sum-val num">{{formatPct(totals().reachRate, 1)}}</b>
        <small class="sum-sub num">({{totals().handled}}/{{totals().total}})</small>
      </span>
      <span class="sum-sep" aria-hidden="true"></span>
      <span class="sum-part">
        <span class="sum-lbl">{{bp.funnelConvert}}:</span>
        <b class="sum-val sum-blue num">{{formatPct(totals().convRate, 1)}}</b>
        <small class="sum-sub num">({{totals().closed}}/{{totals().handled}})</small>
      </span>
    </div>

    <div class="funnel-body">
      <div class="funnel-scroll thin-scroll">
        <div class="grid-lines" aria-hidden="true">
          <span class="gl gl-0"></span>
          <span class="gl gl-50"></span>
          <span class="gl gl-100"></span>
        </div>
        @for (c of rows(); track c.id) {
          <div class="funnel-row">
            <span class="row-name" [title]="c.name">{{c.name}}</span>
            <div class="row-bars">
              <div class="bar-line">
                <span class="bar reach" [style.width.%]="clamp(c.reach)"></span>
                <span class="val num">{{formatPct(c.reach, 0)}}</span>
              </div>
              <div class="bar-line">
                <span class="bar conv" [style.width.%]="clamp(c.conv ?? 0)"></span>
                <span class="val val-blue num">{{formatPct(c.conv, 1)}}</span>
              </div>
            </div>
          </div>
        }
      </div>
      <div class="axis-row num" aria-hidden="true">
        <span></span>
        <div class="axis-ticks">
          <span>0%</span>
          <span>50%</span>
          <span>100%</span>
        </div>
      </div>
    </div>
  } @else {
    <p class="empty-box">{{bp.noCampaigns}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .legend {
      display: inline-flex;
      align-items: center;
      gap: 10px;
      font-size: 10.5px;
      color: var(--muted);
    }
    .leg-item {
      display: inline-flex;
      align-items: center;
      gap: 4px;
    }
    .leg-bold {
      color: var(--ink);
      font-weight: 700;
    }
    .sw {
      width: 8px;
      height: 8px;
      border-radius: 2px;
      display: inline-block;
    }
    .sw.reach,
    .bar.reach {
      background: var(--slate-bar);
    }
    .sw.conv,
    .bar.conv {
      background: var(--blue);
    }
    .summary-strip {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      margin: 0 14px 10px;
      padding: 6px 10px;
      border: 1px solid var(--line-row);
      border-radius: 6px;
      background: var(--soft);
      font-size: 10.5px;
    }
    .sum-part {
      display: inline-flex;
      align-items: baseline;
      gap: 4px;
      white-space: nowrap;
    }
    .sum-lbl {
      color: var(--muted);
    }
    .sum-val {
      color: var(--ink);
      font-weight: 700;
      font-size: 11px;
    }
    .sum-blue {
      color: var(--blue);
    }
    .sum-sub {
      color: var(--faint);
      font-size: 9.8px;
    }
    .sum-sep {
      width: 1px;
      height: 16px;
      background: var(--line);
    }
    .funnel-body {
      padding: 0 14px 10px;
      flex: 1;
      display: flex;
      flex-direction: column;
    }
    .funnel-scroll {
      position: relative;
      max-height: 162px;
      overflow-y: auto;
      padding-right: 4px;
    }
    .grid-lines {
      position: absolute;
      inset: 0 4px 0 112px;
      pointer-events: none;
    }
    .gl {
      position: absolute;
      top: 0;
      bottom: 0;
      border-left: 1px dashed var(--line-row);
    }
    .gl-0 {
      left: 0;
      border-left: 1px solid var(--line);
    }
    .gl-50 {
      left: 42%;
    }
    .gl-100 {
      left: 84%;
    }
    .funnel-row {
      position: relative;
      display: grid;
      grid-template-columns: 108px minmax(0, 1fr);
      align-items: center;
      gap: 4px;
      padding: 5px 0;
    }
    .row-name {
      color: var(--ink);
      font-size: 10.5px;
      font-weight: 700;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      padding-right: 6px;
    }
    .row-bars {
      display: flex;
      flex-direction: column;
      gap: 3px;
      min-width: 0;
    }
    .bar-line {
      display: flex;
      align-items: center;
      gap: 5px;
    }
    .bar {
      display: block;
      height: 8px;
      border-radius: 2px;
      max-width: 84%;
      min-width: 2px;
      transition: width var(--dur-slow, 360ms) var(--ease-out, ease-out);
    }
    .val {
      font-size: 9px;
      color: var(--muted);
      white-space: nowrap;
      flex: none;
    }
    .val-blue {
      color: var(--blue);
      font-weight: 700;
    }
    .axis-row {
      display: grid;
      grid-template-columns: 112px minmax(0, 1fr);
      padding-top: 6px;
      color: var(--faint);
      font-size: 9.5px;
    }
    .axis-ticks {
      display: flex;
      justify-content: space-between;
      padding-right: 16%;
    }
  `,
})
export class PerfCampaignFunnelComponent extends LocalizedComponent {
  readonly campaigns = input.required<readonly CampaignSummary[]>();

  protected readonly totals = computed(() => {
    const list = this.campaigns();
    const total = list.reduce((s, c) => s + (c.customerTotal || 0), 0);
    const handled = list.reduce((s, c) => s + (c.customerHandled || 0), 0);
    const closed = list.reduce((s, c) => s + (c.customerClosed || 0), 0);
    return {
      total,
      handled,
      closed,
      reachRate: total > 0 ? (handled / total) * 100 : null,
      convRate: handled > 0 ? (closed / handled) * 100 : null,
    };
  });

  protected readonly rows = computed(() =>
    this.campaigns().map((c) => ({
      id: c.id,
      name: c.name,
      reach: c.customerTotal > 0 ? (c.customerHandled / c.customerTotal) * 100 : c.progressPercent,
      conv: campaignConversionRate(c),
    })),
  );

  protected clamp(pct: number): number {
    return Math.min(84, Math.max(0, pct * 0.84));
  }

  protected formatPct(val: number | null, decimals: number): string {
    return val == null
      ? NOT_AVAILABLE
      : `${formatValue(this.i18n.currentLanguage(), val, decimals)}%`;
  }
}
