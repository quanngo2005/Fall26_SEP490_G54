import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { formatValue } from './performance-display';

export interface StaffConversionEntry {
  readonly employeeId: string;
  readonly fullName: string;
  readonly convertedCount: number;
}

const TOP_PALETTE = ['#2563eb', '#0d9488', '#7c3aed', '#d97706', '#db2777'] as const;
const OTHER_COLOR = '#64748b';
const UNCONVERTED_COLOR = '#e2e8f0';

interface DonutArc {
  readonly key: string;
  readonly d: string;
  readonly color: string;
}

/**
 * Zone 3 Right Top card of Department Performance (`department-performance-main.svg`):
 * `Tỷ lệ chuyển đổi theo nhân viên` — SVG Donut chart (r=66/40), unit `KH`,
 * Top 5 employees + `Nhân viên khác` (dark hover tooltip listing remaining employees in `KH`)
 * + `Chưa chuyển đổi` (`#e2e8f0`).
 */
@Component({
  selector: 'app-perf-conversion-donut',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
<section class="card" aria-labelledby="conv-donut-title">
  <div class="card-head head-bordered">
    <h2 id="conv-donut-title">{{bp.conversionDonutTitle}}</h2>
    <span class="count-pill num">{{totalCustomersLabel()}}</span>
  </div>

  @if (totalHandled() > 0) {
    <div class="donut-layout">
      <svg
        class="donut-svg"
        viewBox="0 0 144 144"
        role="img"
        [attr.aria-label]="bp.conversionDonutTitle"
      >
        @for (arc of arcs(); track arc.key) {
          <path [attr.d]="arc.d" [attr.fill]="arc.color" />
        }
        <text x="72" y="66" text-anchor="middle" dominant-baseline="central" class="center-pct num">
          {{overallRateText()}}
        </text>
        <text x="72" y="84" text-anchor="middle" dominant-baseline="central" class="center-sub num">
          {{totalClosed()}} / {{totalHandled()}} {{bp.customerUnitShort}}
        </text>
      </svg>

      <ul class="donut-legend">
        @for (item of topFive(); track item.employeeId) {
          <li class="leg-row">
            <i class="swatch" [style.background]="item.color" aria-hidden="true"></i>
            <span class="leg-name" [title]="item.fullName">{{item.fullName}}</span>
            <span class="leg-cnt num">{{item.convertedCount}} {{bp.customerUnitShort}}</span>
            <span class="leg-pct num">{{shareText(item.convertedCount)}}</span>
          </li>
        }
        @if (others().length > 0) {
          <li class="leg-row is-other" tabindex="0">
            <i class="swatch" [style.background]="otherColor" aria-hidden="true"></i>
            <span class="leg-name">{{bp.conversionOtherStaff}}</span>
            <span class="leg-cnt num">{{othersCount()}} {{bp.customerUnitShort}}</span>
            <span class="leg-pct num">{{shareText(othersCount())}}</span>
            <div class="other-tip" role="tooltip">
              <div class="tip-head">{{otherTooltipHeader()}}</div>
              <div class="tip-body num">{{otherTooltipBody()}}</div>
            </div>
          </li>
        }
        <li class="leg-divider" role="separator"></li>
        <li class="leg-row is-muted">
          <i class="swatch" [style.background]="unconvertedColor" aria-hidden="true"></i>
          <span class="leg-name">{{bp.conversionUnconverted}}</span>
          <span class="leg-cnt num">{{unconvertedCount()}} {{bp.customerUnitShort}}</span>
          <span class="leg-pct num">{{shareText(unconvertedCount())}}</span>
        </li>
      </ul>
    </div>
  } @else {
    <p class="empty-box">{{bp.conversionEmpty}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .head-bordered {
      border-bottom: 1px solid var(--line-row);
    }
    .donut-layout {
      display: grid;
      grid-template-columns: 140px minmax(0, 1fr);
      align-items: center;
      gap: 12px;
      padding: 12px 14px;
      flex: 1;
    }
    .donut-svg {
      width: 140px;
      height: 140px;
      display: block;
    }
    .center-pct {
      fill: var(--navy);
      font-size: 18px;
      font-weight: 700;
    }
    .center-sub {
      fill: var(--faint);
      font-size: 10px;
    }
    .donut-legend {
      margin: 0;
      padding: 0;
      list-style: none;
      display: flex;
      flex-direction: column;
      gap: 6px;
      min-width: 0;
    }
    .leg-row {
      position: relative;
      display: grid;
      grid-template-columns: 9px minmax(0, 1fr) auto auto;
      align-items: center;
      gap: 6px;
      font-size: 10.5px;
      color: var(--ink);
    }
    .leg-row.is-muted {
      color: var(--faint);
      .leg-pct {
        color: var(--slate-ink);
      }
    }
    .swatch {
      width: 9px;
      height: 9px;
      border-radius: 2.5px;
      display: block;
    }
    .leg-name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .leg-cnt {
      color: var(--faint);
      font-size: 10px;
      white-space: nowrap;
    }
    .leg-pct {
      font-weight: 700;
      min-width: 34px;
      text-align: right;
      white-space: nowrap;
    }
    .leg-divider {
      height: 1px;
      background: var(--line-row);
      margin: 2px 0;
    }
    .leg-row.is-other {
      cursor: default;
      &:hover .other-tip,
      &:focus-visible .other-tip {
        opacity: 1;
        visibility: visible;
      }
    }
    .other-tip {
      position: absolute;
      right: 0;
      bottom: calc(100% + 6px);
      z-index: 70;
      width: 280px;
      padding: 8px 10px;
      border-radius: 7px;
      background: #0f172a;
      color: #ffffff;
      box-shadow: 0 6px 16px rgb(15 23 42 / 24%);
      pointer-events: none;
      opacity: 0;
      visibility: hidden;
      transition: opacity 140ms ease;
    }
    .tip-head {
      font-size: 10px;
      font-weight: 700;
      padding-bottom: 4px;
      margin-bottom: 4px;
      border-bottom: 1px solid #334155;
    }
    .tip-body {
      font-size: 9.5px;
      line-height: 1.45;
      color: #e2e8f0;
    }
  `,
})
export class PerfConversionDonutComponent extends LocalizedComponent {
  readonly entries = input<readonly StaffConversionEntry[]>([]);
  readonly totalHandled = input<number>(0);
  readonly totalClosed = input<number>(0);

  protected readonly otherColor = OTHER_COLOR;
  protected readonly unconvertedColor = UNCONVERTED_COLOR;

  protected readonly sortedEntries = computed(() =>
    [...this.entries()]
      .filter((e) => e.convertedCount > 0)
      .sort((a, b) => b.convertedCount - a.convertedCount || a.fullName.localeCompare(b.fullName)),
  );

  protected readonly topFive = computed(() =>
    this.sortedEntries()
      .slice(0, 5)
      .map((item, idx) => ({ ...item, color: TOP_PALETTE[idx] })),
  );

  protected readonly others = computed(() => this.sortedEntries().slice(5));

  protected readonly othersCount = computed(() => {
    const rest = this.others().reduce((s, e) => s + e.convertedCount, 0);
    if (this.sortedEntries().length === 0 && this.totalClosed() > 0) {
      return this.totalClosed();
    }
    return rest;
  });

  protected readonly unconvertedCount = computed(() =>
    Math.max(0, this.totalHandled() - this.totalClosed()),
  );

  protected readonly totalCustomersLabel = computed(() =>
    this.i18n.translate('branchPerformance.customersCount', { count: this.totalHandled() }),
  );

  protected readonly overallRateText = computed(() => {
    const h = this.totalHandled();
    const rate = h > 0 ? (this.totalClosed() / h) * 100 : 0;
    return `${formatValue(this.i18n.currentLanguage(), rate, 1)}%`;
  });

  protected readonly arcs = computed<DonutArc[]>(() => {
    const total = this.totalHandled();
    if (total <= 0) return [];
    const slices: { key: string; value: number; color: string }[] = [
      ...this.topFive().map((i) => ({
        key: i.employeeId,
        value: i.convertedCount,
        color: i.color,
      })),
    ];
    if (this.othersCount() > 0) {
      slices.push({ key: 'others', value: this.othersCount(), color: OTHER_COLOR });
    }
    if (this.unconvertedCount() > 0) {
      slices.push({ key: 'unconverted', value: this.unconvertedCount(), color: UNCONVERTED_COLOR });
    }
    return buildDonutArcs(slices, 72, 72, 66, 40);
  });

  protected shareText(count: number): string {
    const total = this.totalHandled();
    const pct = total > 0 ? (count / total) * 100 : 0;
    return `${formatValue(this.i18n.currentLanguage(), pct, 1)}%`;
  }

  protected otherTooltipHeader(): string {
    const total = this.totalHandled();
    const count = this.othersCount();
    const pct =
      total > 0 ? formatValue(this.i18n.currentLanguage(), (count / total) * 100, 1) : '0';
    return this.i18n.translate('branchPerformance.conversionOtherTooltipHeader', {
      staff: this.others().length,
      count,
      pct,
    });
  }

  protected otherTooltipBody(): string {
    return this.others()
      .map((e) => `${e.fullName} (${e.convertedCount})`)
      .join(' · ');
  }
}

/** Shared helper for SVG annular donut arcs with crisp 1.2° spacing between slices. */
export function buildDonutArcs(
  slices: readonly { key: string; value: number; color: string }[],
  cx: number,
  cy: number,
  rOuter: number,
  rInner: number,
): DonutArc[] {
  const nonZero = slices.filter((s) => s.value > 0);
  const total = nonZero.reduce((s, i) => s + i.value, 0);
  if (total <= 0) return [];
  const gapDeg = nonZero.length > 1 ? 1.4 : 0;
  let angle = -90;
  return nonZero.map((s) => {
    const sweep = (s.value / total) * 360;
    const startDeg = angle + gapDeg / 2;
    const endDeg = angle + Math.max(sweep - gapDeg / 2, gapDeg / 2 + 0.5);
    angle += sweep;
    const clampedEnd = Math.min(endDeg, startDeg + 359.6);
    const toRad = (deg: number) => (deg * Math.PI) / 180;
    const sx = cx + rOuter * Math.cos(toRad(startDeg));
    const sy = cy + rOuter * Math.sin(toRad(startDeg));
    const ex = cx + rOuter * Math.cos(toRad(clampedEnd));
    const ey = cy + rOuter * Math.sin(toRad(clampedEnd));
    const ix = cx + rInner * Math.cos(toRad(clampedEnd));
    const iy = cy + rInner * Math.sin(toRad(clampedEnd));
    const jx = cx + rInner * Math.cos(toRad(startDeg));
    const jy = cy + rInner * Math.sin(toRad(startDeg));
    const large = clampedEnd - startDeg > 180 ? 1 : 0;
    const d = `M ${sx.toFixed(2)},${sy.toFixed(2)} A ${rOuter},${rOuter} 0 ${large},1 ${ex.toFixed(2)},${ey.toFixed(2)} L ${ix.toFixed(2)},${iy.toFixed(2)} A ${rInner},${rInner} 0 ${large},0 ${jx.toFixed(2)},${jy.toFixed(2)} Z`;
    return { key: s.key, d, color: s.color };
  });
}
