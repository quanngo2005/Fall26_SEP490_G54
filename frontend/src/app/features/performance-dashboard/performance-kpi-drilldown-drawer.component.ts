import {
  ChangeDetectionStrategy,
  Component,
  computed,
  HostListener,
  input,
  output,
  signal,
} from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  achievementLevelOf,
  formatExactKpiValue,
  formatValue,
  NOT_AVAILABLE,
} from './performance-display';
import { PerfKpiRow } from './performance-kpi-group-table.component';
import {
  PerfFilterDropdownComponent,
  PerfFilterOption,
} from './performance-filter-dropdown.component';

export interface KpiEmployeeContribution {
  readonly employeeId: string;
  readonly employeeCode: string;
  readonly fullName: string;
  readonly regularValue: number | null;
  readonly campaignValue: number | null;
  readonly actualValue: number | null;
  readonly sharePercent: number | null;
}

/**
 * 560px right-hand KPI employee contribution drilldown drawer matching
 * `Screen Design/Department Performance Screen/department-performance-variation03.svg`.
 * Uses global `g54-slide-in-right` enter & `animate.leave="g54-leave-drawer"` exit animations.
 */
@Component({
  selector: 'app-perf-kpi-drilldown-drawer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PerfFilterDropdownComponent],
  template: `
    @let bp = localization.branchPerformance;
@let dp = localization.departmentPerformance;
@if (kpi(); as item) {
  <div
    class="kd-backdrop drawer-backdrop"
    animate.leave="g54-leave-fade"
    (click)="closed.emit()"
    aria-hidden="true"
  ></div>
  <aside
    class="kd-drawer drawer"
    animate.leave="g54-leave-drawer"
    role="dialog"
    aria-modal="true"
    [attr.aria-label]="item.name"
  >
    <header class="kd-head">
      <div class="kd-title-block">
        <h2 class="kd-title">
          @if (isFocus()) {
            <svg class="star-gold" viewBox="0 0 10 10" aria-hidden="true">
              <path
                d="M5 0.5l1.2 2.4 2.7.4-1.9 1.9.4 2.6-2.4-1.2-2.4 1.2.4-2.6-1.9-1.9 2.7-.4z"
                fill="#f59e0b"
                stroke="#d97706"
                stroke-width="0.6"
              />
            </svg>
          }
          <span>{{item.name}}</span>
        </h2>
        <p class="kd-sub num">{{subtitleText()}}</p>
      </div>
      <button
        type="button"
        class="kd-close"
        [attr.aria-label]="bp.drawerClose"
        (click)="closed.emit()"
      >
        ×
      </button>
    </header>

    <div class="kd-body thin-scroll">
      <div class="kd-cards">
        <div class="kd-stat">
          <span class="kd-stat-lbl">{{bp.drawerPlan}}</span>
          <span class="kd-stat-val num">{{formatVal(item.targetValue, item.unit)}}</span>
        </div>
        <div class="kd-stat">
          <span class="kd-stat-lbl">{{bp.drawerActual}}</span>
          <span class="kd-stat-val kd-navy num">{{formatVal(item.actualValue, item.unit)}}</span>
        </div>
        <div class="kd-stat kd-rate-card" [attr.data-level]="levelOf(item.achievementPercent)">
          <span class="kd-stat-lbl">{{bp.drawerRateScore}}</span>
          <span class="kd-stat-val num">{{rateScoreText(item)}}</span>
        </div>
      </div>

      @if (splitInfo(); as split) {
        <div class="kd-split">
          <div class="split-track" aria-hidden="true">
            <span class="split-bau" [style.width.%]="split.bauPct"></span>
            <span class="split-camp" [style.width.%]="split.campPct"></span>
          </div>
          <div class="split-legend">
            <span class="split-item">
              <i class="sw bau"></i>
              <span class="num"
                >{{bp.colRegularShort}}: {{formatVal(split.bau, item.unit)}} ({{formatPct(split.bauPct)}})</span
              >
            </span>
            <span class="split-item is-camp">
              <i class="sw camp"></i>
              <span class="num"
                >{{bp.colCampaignShort}}: {{formatVal(split.camp, item.unit)}} ({{formatPct(split.campPct)}})</span
              >
            </span>
          </div>
        </div>
      }

      <div class="kd-toolbar">
        <input
          type="search"
          class="kd-search"
          [value]="keyword()"
          [placeholder]="dp.searchMember"
          [attr.aria-label]="dp.searchMember"
          (input)="onSearch($event)"
        />
        <app-perf-filter-dropdown
          [label]="bp.sortLabel"
          [options]="sortOptions()"
          [value]="sortDir()"
          [defaultValue]="'desc'"
          [alignRight]="true"
          (valueChange)="sortDir.set($event)"
        />
      </div>

      @if (filteredContributions().length) {
        <table class="kd-table">
          <thead>
            <tr>
              <th>{{bp.staffColCode}}</th>
              <th>{{bp.staffColName}}</th>
              <th class="col-num">{{bp.colRegularShort}}</th>
              <th class="col-num">{{bp.colCampaignShort}}</th>
              <th class="col-num">{{bp.colActualShort}}</th>
              <th class="col-num">{{bp.drawerColShare}}</th>
            </tr>
          </thead>
          <tbody>
            @for (row of filteredContributions(); track row.employeeId) {
              <tr>
                <td class="mono muted">{{row.employeeCode}}</td>
                <td class="emp-col">{{row.fullName}}</td>
                <td class="col-num num muted">{{formatVal(row.regularValue, item.unit)}}</td>
                <td class="col-num num col-camp">{{formatVal(row.campaignValue, item.unit)}}</td>
                <td class="col-num num col-actual">{{formatVal(row.actualValue, item.unit)}}</td>
                <td class="col-num num muted">{{formatPct(row.sharePercent)}}</td>
              </tr>
            }
          </tbody>
        </table>
      } @else {
        <p class="empty-box">{{bp.drawerEmpty}}</p>
      }
    </div>
  </aside>
}
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .kd-backdrop {
      position: fixed;
      inset: 0;
      z-index: 90;
      background: rgb(15 23 42 / 22%);
    }
    .kd-drawer {
      position: fixed;
      top: 0;
      right: 0;
      bottom: 0;
      z-index: 95;
      width: min(560px, 100vw);
      background: #ffffff;
      border-left: 1px solid #dde4ec;
      box-shadow: -8px 0 24px rgb(15 23 42 / 14%);
      display: flex;
      flex-direction: column;
    }
    .kd-head {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: 12px;
      padding: 16px 20px 14px;
      border-bottom: 1px solid #edf0f4;
    }
    .kd-title-block {
      min-width: 0;
    }
    .kd-title {
      margin: 0;
      display: flex;
      align-items: center;
      gap: 6px;
      color: var(--ink);
      font-size: 14.5px;
      font-weight: 700;
    }
    .kd-sub {
      margin: 4px 0 0;
      color: var(--faint);
      font-size: 11.5px;
    }
    .kd-close {
      width: 26px;
      height: 26px;
      border: 1px solid var(--line);
      border-radius: 6px;
      background: var(--soft);
      color: var(--muted);
      font-size: 15px;
      font-weight: 700;
      cursor: pointer;
      flex: none;
    }
    .kd-body {
      flex: 1;
      overflow-y: auto;
      padding: 14px 20px 20px;
    }
    .kd-cards {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 8px;
      margin-bottom: 12px;
    }
    .kd-stat {
      padding: 10px 12px;
      border: 1px solid var(--line);
      border-radius: 7px;
      background: var(--soft);
    }
    .kd-rate-card {
      &[data-level='high'] {
        background: var(--high-soft);
        border-color: #d8c4fb;
        color: var(--high);
      }
      &[data-level='met'] {
        background: var(--met-soft);
        border-color: #a7f3d0;
        color: var(--met);
      }
      &[data-level='short'] {
        background: var(--short-soft);
        border-color: #fcd34d;
        color: var(--short);
      }
      &[data-level='far'] {
        background: var(--danger-bg);
        border-color: var(--danger-border);
        color: var(--far);
      }
    }
    .kd-stat-lbl {
      display: block;
      font-size: 10px;
      font-weight: 700;
      text-transform: uppercase;
      color: var(--faint);
    }
    .kd-rate-card .kd-stat-lbl,
    .kd-rate-card .kd-stat-val {
      color: inherit;
    }
    .kd-stat-val {
      display: block;
      margin-top: 6px;
      font-size: 13.5px;
      font-weight: 700;
      color: var(--ink);
    }
    .kd-navy {
      color: var(--navy);
    }
    .kd-split {
      padding: 10px 12px;
      margin-bottom: 12px;
      border: 1px solid var(--line-row);
      border-radius: 7px;
      background: var(--soft);
    }
    .split-track {
      display: flex;
      height: 8px;
      border-radius: 4px;
      overflow: hidden;
      background: #e2e8f0;
      margin-bottom: 8px;
    }
    .split-bau {
      background: #1e4fbf;
    }
    .split-camp {
      background: #60a5fa;
    }
    .split-legend {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 6px 12px;
      font-size: 10.2px;
      font-weight: 700;
    }
    .split-item {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      color: var(--ink);
      &.is-camp {
        color: var(--blue);
      }
    }
    .sw {
      width: 8px;
      height: 8px;
      border-radius: 2px;
    }
    .sw.bau {
      background: #1e4fbf;
    }
    .sw.camp {
      background: #60a5fa;
    }
    .kd-toolbar {
      display: flex;
      align-items: center;
      gap: 8px;
      margin-bottom: 10px;
    }
    .kd-search {
      flex: 1;
      height: 28px;
      padding: 0 10px;
      border: 1px solid var(--line-btn);
      border-radius: 6px;
      font:
        400 11.5px/1 'Nunito Sans',
        sans-serif;
    }
    .kd-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 10.5px;
    }
    .kd-table thead th {
      height: 26px;
      padding: 0 6px;
      background: var(--head);
      color: var(--muted);
      font-size: 10px;
      font-weight: 700;
      text-align: left;
      white-space: nowrap;
    }
    .kd-table tbody td {
      height: 30px;
      padding: 0 6px;
      border-bottom: 1px solid var(--line-sub);
      white-space: nowrap;
    }
    .emp-col {
      font-weight: 700;
      color: var(--ink);
    }
    .col-num {
      text-align: right !important;
    }
    .col-camp {
      color: var(--blue);
    }
    .col-actual {
      font-weight: 700;
      color: var(--ink);
    }
  `,
})
export class PerfKpiDrilldownDrawerComponent extends LocalizedComponent {
  readonly kpi = input<PerfKpiRow | null>(null);
  readonly isFocus = input<boolean>(false);
  readonly periodName = input<string>('');
  readonly contributions = input<readonly KpiEmployeeContribution[]>([]);
  readonly closed = output<void>();

  protected readonly keyword = signal('');
  protected readonly sortDir = signal<string>('desc');

  protected readonly sortOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    return [
      { value: 'desc', label: bp.drawerSortDesc },
      { value: 'asc', label: bp.drawerSortAsc },
      { value: 'code', label: bp.staffSortCode },
    ];
  });

  protected readonly subtitleText = computed(() =>
    this.i18n.translate('branchPerformance.drawerSubtitle', {
      count: this.contributions().length,
      period: this.periodName(),
    }),
  );

  protected readonly splitInfo = computed(() => {
    const item = this.kpi();
    if (
      !item ||
      item.actualValue == null ||
      item.actualValue <= 0 ||
      item.campaignActualValue == null
    ) {
      return null;
    }
    const camp = Math.max(0, item.campaignActualValue);
    const bau = Math.max(0, item.actualValue - camp);
    const total = bau + camp;
    if (total <= 0) return null;
    return {
      bau,
      camp,
      bauPct: (bau / total) * 100,
      campPct: (camp / total) * 100,
    };
  });

  protected readonly filteredContributions = computed(() => {
    const kw = this.keyword().trim().toLowerCase();
    const dir = this.sortDir();
    const filtered = this.contributions().filter(
      (c) =>
        !kw || c.employeeCode.toLowerCase().includes(kw) || c.fullName.toLowerCase().includes(kw),
    );
    return [...filtered].sort((a, b) => {
      if (dir === 'code') return a.employeeCode.localeCompare(b.employeeCode);
      const va = a.actualValue ?? -1;
      const vb = b.actualValue ?? -1;
      return dir === 'desc' ? vb - va : va - vb;
    });
  });

  @HostListener('document:keydown.escape')
  onEsc(): void {
    if (this.kpi()) {
      this.closed.emit();
    }
  }

  protected onSearch(event: Event): void {
    this.keyword.set((event.target as HTMLInputElement).value);
  }

  protected levelOf(pct: number | null | undefined) {
    return achievementLevelOf(pct);
  }

  protected formatVal(value: number | null | undefined, unit: string): string {
    return formatExactKpiValue(this.i18n.currentLanguage(), value, unit);
  }

  protected formatPct(value: number | null | undefined): string {
    return value == null ? NOT_AVAILABLE : `${formatValue(this.i18n.currentLanguage(), value, 1)}%`;
  }

  protected rateScoreText(item: PerfKpiRow): string {
    const pct = this.formatPct(item.achievementPercent);
    if (item.score == null) return pct;
    return `${pct} · ${formatValue(this.i18n.currentLanguage(), item.score, 2)} ${this.localization.branchPerformance.scoreUnitShort}`;
  }
}
