import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { DepartmentYearlyTrend } from '../../core/department.models';
import { formatSigned, formatValue, NOT_AVAILABLE, toneOf } from './performance-display';

interface TrendSlot {
  readonly index: number;
  readonly label: string;
  readonly x: number;
  readonly current: number | null;
  readonly previous: number | null;
  readonly diff: number | null;
  readonly currentY: number | null;
  readonly previousY: number | null;
  readonly isActive: boolean;
}

const TICKS = 4;

/**
 * Unified Dual Trend Line Chart + 1:1 Aligned Data Table matching `branch-performance-main.svg`,
 * `branch-performance-variation01.svg` (4 quarters), and `department-performance-main.svg` (compact).
 * - Always a dual line chart for Month (12 points), Quarter (4 points), and Year (12 points).
 * - Current year: solid `#2563eb` with soft gradient fill; Previous year: dashed Slate `#94a3b8` (never amber!).
 * - Direct end-of-line ribbon tags (`2026 · 85,2`, `2025`), active column highlight `#eff6ff`,
 *   and aligned 3-row numeric table underneath (`Năm <prev>`, `Năm <cur>`, `Chênh lệch` + `TB năm`/`Cả năm`).
 */
@Component({
  selector: 'app-perf-branch-line-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
<section class="card" [class.is-compact]="compact()" [attr.aria-label]="title()">
  <div class="card-head">
    <h2>{{title()}} · {{rangeLabel()}}</h2>
    @if (trend(); as t) {
      <div class="legend" aria-hidden="true">
        <span class="legend-item cur-item">
          <span class="swatch current"></span>
          <span class="num">{{t.currentYear}}</span>
        </span>
        @if (hasPreviousSeries()) {
          <span class="legend-item">
            <span class="swatch previous"></span>
            <span class="num">{{t.previousYear}}</span>
          </span>
        }
      </div>
    }
  </div>

  @if (hasData()) {
    <div class="chart-body">
      <svg
        [attr.viewBox]="'0 0 ' + svgWidth() + ' ' + svgHeight()"
        role="img"
        [attr.aria-label]="summary()"
        (mouseleave)="hoveredIndex.set(null)"
      >
        <defs>
          <linearGradient [attr.id]="gradId" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#2563eb" stop-opacity="0.16" />
            <stop offset="100%" stop-color="#2563eb" stop-opacity="0.01" />
          </linearGradient>
        </defs>

        @for (tick of ticks(); track tick.value; let isLast = $last) {
          <line
            [attr.x1]="plotLeft()"
            [attr.x2]="plotRight()"
            [attr.y1]="tick.y"
            [attr.y2]="tick.y"
            [class]="isLast ? 'grid base-grid' : 'grid'"
          />
          <text
            [attr.x]="plotLeft() - 6"
            [attr.y]="tick.y"
            class="axis"
            dominant-baseline="central"
            text-anchor="end"
          >
            {{tick.label}}
          </text>
        }

        @if (highlightedSlot(); as active) {
          <rect
            [attr.x]="active.x - highlightBandWidth() / 2"
            [attr.y]="plotTop() - 4"
            [attr.width]="highlightBandWidth()"
            [attr.height]="plotBottom() - plotTop() + 8"
            rx="4"
            class="active-band"
          />
          <line
            [attr.x1]="active.x"
            [attr.x2]="active.x"
            [attr.y1]="plotTop()"
            [attr.y2]="plotBottom()"
            class="guide"
          />
        }

        @for (area of currentAreas(); track $index) {
          <path [attr.d]="area" [attr.fill]="'url(#' + gradId + ')'" />
        }

        @if (previousPath()) {
          <path [attr.d]="previousPath()" class="line-previous" />
        }

        @if (currentPath()) {
          <path [attr.d]="currentPath()" class="line-current" />
        }

        @for (pt of slots(); track pt.index) {
          @if (pt.previousY !== null) {
            <circle
              [attr.cx]="pt.x"
              [attr.cy]="pt.previousY"
              [attr.r]="pt.isActive || hoveredIndex() === pt.index ? 3.5 : 2.5"
              class="dot-previous"
            />
          }
          @if (pt.currentY !== null) {
            <circle
              [attr.cx]="pt.x"
              [attr.cy]="pt.currentY"
              [attr.r]="pt.isActive || hoveredIndex() === pt.index ? 4.2 : 2.8"
              [class]="
                pt.isActive || hoveredIndex() === pt.index ? 'dot-current is-active' : 'dot-current'
              "
            />
          }
          @if (isQuarterMode() && pt.currentY !== null && !pt.isActive) {
            <text
              [attr.x]="pt.x"
              [attr.y]="pt.currentY - 10"
              class="pt-val-cur"
              text-anchor="middle"
            >
              {{formatScore(pt.current)}}
            </text>
          }
          @if (isQuarterMode() && pt.previousY !== null && !pt.isActive) {
            <text
              [attr.x]="pt.x"
              [attr.y]="pt.previousY + 14"
              class="pt-val-prev"
              text-anchor="middle"
            >
              {{formatScore(pt.previous)}}
            </text>
          }
          <rect
            [attr.x]="pt.x - slotWidth() / 2"
            [attr.y]="plotTop()"
            [attr.width]="slotWidth()"
            [attr.height]="plotBottom() - plotTop()"
            class="hit-target"
            tabindex="0"
            [attr.aria-label]="pointTooltip(pt)"
            (mouseenter)="hoveredIndex.set(pt.index)"
            (focus)="hoveredIndex.set(pt.index)"
            (blur)="hoveredIndex.set(null)"
          >
            <title>{{pointTooltip(pt)}}</title>
          </rect>
        }

        <!-- Direct end-of-line ribbon tags -->
        @if (lastCurrentPoint(); as lc) {
          <g class="end-tag">
            <path [attr.d]="ribbonPath(lc.x + 8, lc.y, tagRight())" fill="#2563eb" />
            <text
              [attr.x]="(lc.x + 14 + tagRight()) / 2"
              [attr.y]="lc.y"
              text-anchor="middle"
              dominant-baseline="central"
              class="tag-text"
            >
              {{trend()!.currentYear}} · {{formatScore(lc.val)}}
            </text>
          </g>
        }
        @if (lastPreviousPoint(); as lp) {
          <g class="end-tag">
            <path [attr.d]="ribbonPath(lp.x + 8, lp.y, tagRight())" fill="#64748b" />
            <text
              [attr.x]="(lp.x + 14 + tagRight()) / 2"
              [attr.y]="lp.y"
              text-anchor="middle"
              dominant-baseline="central"
              class="tag-text"
            >
              {{trend()!.previousYear}}
            </text>
          </g>
        }
      </svg>

      <!-- 1:1 Aligned Data Table -->
      <div class="trend-table-wrap">
        <table class="trend-table">
          <thead>
            <tr>
              <th class="row-label-col"></th>
              @for (pt of slots(); track pt.index) {
                <th
                  class="num col-slot"
                  [class.is-active]="pt.isActive || hoveredIndex() === pt.index"
                >
                  {{pt.label}}
                </th>
              }
              <th class="num col-avg">{{isQuarterMode() ? bp.fullYear : bp.yearAvg}}</th>
            </tr>
          </thead>
          <tbody>
            @if (hasPreviousSeries()) {
              <tr>
                <td class="row-label prev-label num">
                  {{compact() ? trend()!.previousYear : yearRowLabel(trend()!.previousYear)}}
                </td>
                @for (pt of slots(); track pt.index) {
                  <td
                    class="num col-slot"
                    [class.is-active-cell]="pt.isActive"
                    [class.is-bold]="pt.isActive"
                  >
                    {{formatScore(pt.previous)}}
                  </td>
                }
                <td class="num col-avg is-bold">{{formatScore(previousAvg())}}</td>
              </tr>
            }
            <tr>
              <td class="row-label cur-label num">
                {{compact() ? trend()!.currentYear : yearRowLabel(trend()!.currentYear)}}
              </td>
              @for (pt of slots(); track pt.index) {
                <td
                  class="num col-slot"
                  [class.is-active-cell]="pt.isActive"
                  [class.cur-val]="pt.isActive"
                  [class.is-empty]="pt.current === null"
                >
                  {{formatScore(pt.current)}}
                </td>
              }
              <td class="num col-avg cur-val">{{formatScore(currentAvg())}}</td>
            </tr>
            @if (hasPreviousSeries()) {
              <tr>
                <td class="row-label diff-label">
                  {{compact() ? bp.diffShort : bp.diffLabel}}
                </td>
                @for (pt of slots(); track pt.index) {
                  <td
                    class="num col-slot is-bold"
                    [class.is-active-cell]="pt.isActive"
                    [class]="toneClass(pt.diff)"
                  >
                    {{formatDelta(pt.diff)}}
                  </td>
                }
                <td class="num col-avg is-bold" [class]="toneClass(avgDiff())">
                  {{formatDelta(avgDiff())}}
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </div>
  } @else {
    <p class="empty-box">{{localization.departmentPerformance.noTrend}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .legend {
      display: inline-flex;
      align-items: center;
      gap: 12px;
      font-size: 11px;
      color: var(--muted);
    }
    .legend-item {
      display: inline-flex;
      align-items: center;
      gap: 5px;
    }
    .cur-item {
      color: var(--ink);
      font-weight: 700;
    }
    .swatch {
      display: inline-block;
      width: 14px;
      height: 0;
      border-top: 2.5px solid #2563eb;
    }
    .swatch.previous {
      border-top: 2px dashed #94a3b8;
    }
    .chart-body {
      padding: 0 12px 12px;
      display: flex;
      flex-direction: column;
      gap: 4px;
      flex: 1;
    }
    svg {
      display: block;
      width: 100%;
      height: auto;
    }
    .grid {
      stroke: #eef2f6;
      stroke-width: 1;
    }
    .base-grid {
      stroke: #cfd8e3;
    }
    .active-band {
      fill: #eff6ff;
      fill-opacity: 0.85;
    }
    .guide {
      stroke: #2563eb;
      stroke-opacity: 0.35;
      stroke-dasharray: 3 2;
    }
    .axis {
      fill: #718096;
      font:
        400 10px 'Nunito Sans',
        sans-serif;
      font-variant-numeric: tabular-nums;
    }
    .line-current {
      fill: none;
      stroke: #2563eb;
      stroke-width: 2.2;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .line-previous {
      fill: none;
      stroke: #94a3b8;
      stroke-width: 1.8;
      stroke-dasharray: 5 3;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .dot-current {
      fill: #ffffff;
      stroke: #2563eb;
      stroke-width: 1.7;
      &.is-active {
        fill: #2563eb;
        stroke: #ffffff;
        stroke-width: 1.8;
      }
    }
    .dot-previous {
      fill: #ffffff;
      stroke: #94a3b8;
      stroke-width: 1.5;
    }
    .pt-val-cur {
      fill: #2563eb;
      font:
        700 10px 'Nunito Sans',
        sans-serif;
      font-variant-numeric: tabular-nums;
    }
    .pt-val-prev {
      fill: #64748b;
      font:
        400 9.5px 'Nunito Sans',
        sans-serif;
      font-variant-numeric: tabular-nums;
    }
    .tag-text {
      fill: #ffffff;
      font:
        700 9.5px 'Nunito Sans',
        sans-serif;
      font-variant-numeric: tabular-nums;
    }
    .hit-target {
      fill: transparent;
      cursor: pointer;
      outline: none;
    }
    .trend-table-wrap {
      overflow-x: auto;
    }
    .trend-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 10px;
      color: var(--ink);
    }
    .trend-table th,
    .trend-table td {
      padding: 5px 2px;
      text-align: center;
      border-bottom: 1px solid var(--line-sub);
      white-space: nowrap;
    }
    .trend-table thead th {
      color: var(--muted);
      font-weight: 700;
      border-bottom: 1px solid var(--line);
      &.is-active {
        color: var(--blue-ink);
      }
    }
    .trend-table tbody tr:last-child td {
      border-bottom: 0;
    }
    .row-label-col,
    .row-label {
      text-align: left !important;
      padding-left: 4px !important;
      padding-right: 6px !important;
      width: 56px;
    }
    .prev-label {
      color: var(--slate-ink);
    }
    .cur-label {
      color: var(--blue);
      font-weight: 700;
    }
    .diff-label {
      color: var(--muted);
    }
    .col-avg {
      text-align: right !important;
      padding-right: 4px !important;
      padding-left: 6px !important;
    }
    .is-active-cell {
      background: #eff6ff;
    }
    .cur-val {
      color: var(--blue);
      font-weight: 700;
    }
    .is-bold {
      font-weight: 700;
    }
    .is-empty {
      color: var(--disabled);
    }
    .is-compact .trend-table {
      font-size: 8.8px;
    }
    .is-compact .row-label-col,
    .is-compact .row-label {
      width: 34px;
    }
  `,
})
export class PerfBranchLineChartComponent extends LocalizedComponent {
  private static nextId = 0;
  protected readonly gradId = `perf-area-${++PerfBranchLineChartComponent.nextId}`;

  readonly trend = input<DepartmentYearlyTrend | null | undefined>(null);
  readonly title = input.required<string>();
  readonly periodType = input<string>('MONTH');
  readonly activePeriodIndex = input<number | null>(null);
  readonly compact = input<boolean>(false);
  readonly unit = input<string>('');

  protected readonly hoveredIndex = signal<number | null>(null);

  protected readonly isQuarterMode = computed(() => this.periodType() === 'QUARTER');

  protected readonly svgWidth = computed(() => (this.compact() ? 390 : 510));
  protected readonly svgHeight = computed(() => (this.compact() ? 132 : 204));
  protected readonly plotLeft = computed(() => (this.compact() ? 30 : 38));
  protected readonly plotRight = computed(() => (this.compact() ? 306 : 426));
  protected readonly tagRight = computed(() => this.svgWidth() - 4);
  protected readonly plotTop = computed(() => 14);
  protected readonly plotBottom = computed(() => this.svgHeight() - 12);

  protected readonly rangeLabel = computed(() =>
    this.isQuarterMode()
      ? this.localization.branchPerformance.trendRangeQuarters
      : this.localization.branchPerformance.trendRange,
  );

  private readonly rawSeries = computed(() => {
    const raw = this.trend()?.months ?? [];
    const byMonth = new Map(raw.map((m) => [m.month, m]));
    const months = Array.from({ length: 12 }, (_, i) => {
      const m = i + 1;
      const item = byMonth.get(m);
      return {
        index: m,
        current: item?.currentYearAverage ?? null,
        previous: item?.previousYearAverage ?? null,
      };
    });

    if (!this.isQuarterMode()) {
      return months.map((m) => ({
        ...m,
        label: this.i18n.translate('branchPerformance.monthShort', { n: m.index }),
      }));
    }

    return [1, 2, 3, 4].map((q) => {
      const slice = months.slice((q - 1) * 3, q * 3);
      return {
        index: q,
        label: this.i18n.translate('branchPerformance.quarterLabel', { n: q }),
        current: this.mean(slice.map((s) => s.current)),
        previous: this.mean(slice.map((s) => s.previous)),
      };
    });
  });

  protected readonly hasData = computed(
    () =>
      this.trend() != null && this.rawSeries().some((s) => s.current != null || s.previous != null),
  );

  protected readonly hasPreviousSeries = computed(() =>
    this.rawSeries().some((s) => s.previous != null),
  );

  private readonly resolvedActiveIndex = computed<number | null>(() => {
    const explicit = this.activePeriodIndex();
    if (explicit != null) return explicit;
    const withCurrent = this.rawSeries().filter((s) => s.current != null);
    return withCurrent.length > 0 ? withCurrent[withCurrent.length - 1].index : null;
  });

  private readonly range = computed(() => {
    const values = this.rawSeries()
      .flatMap((s) => [s.current, s.previous])
      .filter((v): v is number => v != null);
    if (values.length === 0) return { min: 70, max: 90 };
    const rawMin = Math.floor(Math.min(...values) / 5) * 5;
    const min = Math.max(0, rawMin - (rawMin === Math.min(...values) ? 5 : 0));
    const rawMax = Math.ceil(Math.max(...values) / 5) * 5;
    const max = rawMax <= min ? min + 20 : rawMax;
    return { min, max };
  });

  protected readonly ticks = computed(() => {
    const { min, max } = this.range();
    const suffix = this.unit();
    return Array.from({ length: TICKS + 1 }, (_, i) => {
      const value = max - ((max - min) * i) / TICKS;
      return {
        value,
        y: this.y(value),
        label: `${formatValue(this.i18n.currentLanguage(), value, 0)}${suffix}`,
      };
    });
  });

  protected readonly slotWidth = computed(() => {
    const count = this.rawSeries().length || 1;
    return (this.plotRight() - this.plotLeft()) / count;
  });

  protected readonly highlightBandWidth = computed(() =>
    this.isQuarterMode()
      ? Math.min(72, this.slotWidth() * 0.72)
      : Math.max(18, this.slotWidth() * 0.88),
  );

  protected readonly slots = computed<TrendSlot[]>(() => {
    const slot = this.slotWidth();
    const active = this.resolvedActiveIndex();
    return this.rawSeries().map((item, idx) => {
      const diff =
        item.current != null && item.previous != null ? item.current - item.previous : null;
      return {
        index: item.index,
        label: item.label,
        x: this.plotLeft() + slot * idx + slot / 2,
        current: item.current,
        previous: item.previous,
        diff,
        currentY: item.current == null ? null : this.y(item.current),
        previousY: item.previous == null ? null : this.y(item.previous),
        isActive: item.index === active,
      };
    });
  });

  protected readonly highlightedSlot = computed(() => {
    const hover = this.hoveredIndex();
    if (hover != null) return this.slots().find((s) => s.index === hover) ?? null;
    return this.slots().find((s) => s.isActive) ?? null;
  });

  protected readonly currentPath = computed(() =>
    this.buildLinePath(
      this.slots().map((p) => (p.currentY == null ? null : { x: p.x, y: p.currentY })),
    ),
  );

  protected readonly previousPath = computed(() =>
    this.buildLinePath(
      this.slots().map((p) => (p.previousY == null ? null : { x: p.x, y: p.previousY })),
    ),
  );

  protected readonly currentAreas = computed(() => {
    const segments: string[] = [];
    let seg: { x: number; y: number }[] = [];
    for (const p of this.slots()) {
      if (p.currentY == null) {
        if (seg.length >= 2) segments.push(this.areaPath(seg));
        seg = [];
      } else {
        seg.push({ x: p.x, y: p.currentY });
      }
    }
    if (seg.length >= 2) segments.push(this.areaPath(seg));
    return segments;
  });

  protected readonly lastCurrentPoint = computed(() => {
    const pts = this.slots().filter((s) => s.currentY != null && s.current != null);
    const last = pts.at(-1);
    return last ? { x: last.x, y: last.currentY!, val: last.current! } : null;
  });

  protected readonly lastPreviousPoint = computed(() => {
    const pts = this.slots().filter((s) => s.previousY != null && s.previous != null);
    const last = pts.at(-1);
    if (!last) return null;
    const cur = this.lastCurrentPoint();
    let y = last.previousY!;
    if (cur && Math.abs(y - cur.y) < 18) {
      y = y >= cur.y ? cur.y + 19 : cur.y - 19;
    }
    return { x: last.x, y, val: last.previous! };
  });

  protected readonly currentAvg = computed(() => this.mean(this.rawSeries().map((s) => s.current)));
  protected readonly previousAvg = computed(() =>
    this.mean(this.rawSeries().map((s) => s.previous)),
  );
  protected readonly avgDiff = computed(() => {
    const c = this.currentAvg();
    const p = this.previousAvg();
    return c != null && p != null ? c - p : null;
  });

  protected readonly summary = computed(() => {
    const t = this.trend();
    if (!t) return this.title();
    return this.slots()
      .map(
        (p) =>
          `${p.label}: ${t.currentYear} ${this.formatScore(p.current)}, ${t.previousYear} ${this.formatScore(p.previous)}`,
      )
      .join('; ');
  });

  protected formatScore(value: number | null): string {
    if (value == null) return NOT_AVAILABLE;
    return `${formatValue(this.i18n.currentLanguage(), value, 1)}${this.unit()}`;
  }

  protected formatDelta(value: number | null): string {
    if (value == null) return NOT_AVAILABLE;
    return formatSigned(this.i18n.currentLanguage(), value, 1);
  }

  protected toneClass(value: number | null): string {
    return toneOf(value) ?? '';
  }

  protected yearRowLabel(year: number): string {
    return this.i18n.translate('branchPerformance.yearLabel', { year });
  }

  protected pointTooltip(pt: TrendSlot): string {
    const t = this.trend();
    if (!t) return pt.label;
    return `${pt.label} · ${t.currentYear}: ${this.formatScore(pt.current)} · ${t.previousYear}: ${this.formatScore(pt.previous)}`;
  }

  protected ribbonPath(xStart: number, cy: number, xEnd: number): string {
    const h = this.compact() ? 7 : 8.5;
    const tip = Math.min(xStart, xEnd - 44);
    const left = tip + 5;
    const r = 3.5;
    return `M${tip.toFixed(1)},${cy.toFixed(1)} L${left.toFixed(1)},${(cy - h).toFixed(1)} H${(xEnd - r).toFixed(1)} Q${xEnd.toFixed(1)},${(cy - h).toFixed(1)} ${xEnd.toFixed(1)},${(cy - h + r).toFixed(1)} V${(cy + h - r).toFixed(1)} Q${xEnd.toFixed(1)},${(cy + h).toFixed(1)} ${(xEnd - r).toFixed(1)},${(cy + h).toFixed(1)} H${left.toFixed(1)} Z`;
  }

  private buildLinePath(coords: ({ x: number; y: number } | null)[]): string {
    const parts: string[] = [];
    let drawing = false;
    for (const pt of coords) {
      if (!pt) {
        drawing = false;
        continue;
      }
      parts.push(`${drawing ? 'L' : 'M'}${pt.x.toFixed(1)},${pt.y.toFixed(1)}`);
      drawing = true;
    }
    return parts.join(' ');
  }

  private areaPath(segment: { x: number; y: number }[]): string {
    const line = segment
      .map((pt, i) => `${i === 0 ? 'M' : 'L'}${pt.x.toFixed(1)},${pt.y.toFixed(1)}`)
      .join(' ');
    const last = segment[segment.length - 1];
    const first = segment[0];
    const base = this.plotBottom();
    return `${line} L${last.x.toFixed(1)},${base.toFixed(1)} L${first.x.toFixed(1)},${base.toFixed(1)} Z`;
  }

  private y(value: number): number {
    const { min, max } = this.range();
    const usable = this.plotBottom() - this.plotTop();
    return this.plotBottom() - ((value - min) / (max - min)) * usable;
  }

  private mean(values: (number | null)[]): number | null {
    const valid = values.filter((v): v is number => v != null);
    if (valid.length === 0) return null;
    return valid.reduce((a, b) => a + b, 0) / valid.length;
  }
}
