import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { CampaignStatus, CampaignSummary } from '../../core/campaign.models';
import {
  campaignConversionRate,
  campaignProgressToneOf,
  campaignStatusKey,
  formatShortDate,
  formatValue,
  NOT_AVAILABLE,
} from './performance-display';
import {
  PerfFilterDropdownComponent,
  PerfFilterOption,
} from './performance-filter-dropdown.component';
import { DateRangeValue, PerfDateRangePickerComponent } from './performance-date-range.component';

const ALL_STATUSES: readonly CampaignStatus[] = [
  'RUNNING',
  'COMPLETED',
  'PLANNED',
  'PAUSED',
  'CANCELLED',
];

const STATUS_DOTS: Readonly<Record<CampaignStatus, string>> = {
  RUNNING: '#2563eb',
  COMPLETED: '#047857',
  PLANNED: '#64748b',
  PAUSED: '#b45309',
  CANCELLED: '#be123c',
};

/**
 * Redesigned "Chiến dịch kinh doanh" table matching `branch-performance-main.svg` Row 3
 * & `department-performance-main.svg` Zone 2 Left:
 * - 3 inline filters: `Trạng thái` dropdown, `Chuyển đổi: [ Cao nhất | Thấp nhất ]` 2-way switch,
 *   and `Bắt đầu:` single-calendar From/To picker (+ `× Xóa lọc` when filtered).
 * - Sticky `#eef4fe` header, scrollable single-line 30px rows, NO subtitle, NO summary footer.
 * - Fixed `98×20px` status pills (5 distinct colors; `PLANNED` = neutral slate).
 * - Progress bar colored by 4 thresholds ONLY when `COMPLETED` or past `endDate`.
 * - Conversion column shows `%` only; hover displays dark `#0f172a` tooltip `{closed} / {handled} khách hàng`.
 * - Row click navigates directly to `/campaigns/detail` (no drawer).
 */
@Component({
  selector: 'app-perf-campaign-pace',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, PerfFilterDropdownComponent, PerfDateRangePickerComponent],
  template: `
    @let bp = localization.branchPerformance;
<section
  class="card"
  id="branch-campaigns"
  [class.is-compact]="compact()"
  aria-labelledby="campaign-title"
>
  <div class="card-head">
    <div class="card-title-group">
      <h2 id="campaign-title">{{title() || bp.campaignsTitle}}</h2>
      <span class="count-pill">{{countPill()}}</span>
    </div>

    @if (!compact()) {
      <div class="filters-inline">
        <app-perf-filter-dropdown
          [label]="bp.filterStatus"
          [options]="statusOptions()"
          [value]="statusFilter()"
          [defaultValue]="''"
          (valueChange)="statusFilter.set($event)"
        />

        <div class="conv-switch">
          <span class="conv-label">{{bp.filterConversion}}:</span>
          <div class="mini-switch" role="group" [attr.aria-label]="bp.colConversion">
            <button
              type="button"
              class="ms-btn"
              [class.is-active]="conversionSort() === 'desc'"
              (click)="conversionSort.set('desc')"
            >
              {{bp.sortHighest}}
            </button>
            <button
              type="button"
              class="ms-btn"
              [class.is-active]="conversionSort() === 'asc'"
              (click)="conversionSort.set('asc')"
            >
              {{bp.sortLowest}}
            </button>
          </div>
        </div>

        <app-perf-date-range
          [range]="dateRange()"
          [alignRight]="true"
          (rangeChange)="dateRange.set($event)"
        />

        @if (hasFilters()) {
          <button type="button" class="clear-filter-btn" (click)="clearFilters()">
            {{bp.clearFilters}}
          </button>
        }
      </div>
    }

    <a class="card-link" routerLink="/campaigns">
      <span>{{bp.viewAll}}</span>
      <span class="chevron-badge" aria-hidden="true">›</span>
    </a>
  </div>

  @if (compact()) {
    <div class="compact-toolbar">
      <app-perf-filter-dropdown
        [label]="bp.filterStatus"
        [options]="statusOptions()"
        [value]="statusFilter()"
        [defaultValue]="''"
        [compact]="true"
        (valueChange)="statusFilter.set($event)"
      />

      <div class="conv-switch">
        <span class="conv-label">{{bp.filterConversion}}:</span>
        <div class="mini-switch is-compact" role="group" [attr.aria-label]="bp.colConversion">
          <button
            type="button"
            class="ms-btn"
            [class.is-active]="conversionSort() === 'desc'"
            (click)="conversionSort.set('desc')"
          >
            {{bp.sortHighest}}
          </button>
          <button
            type="button"
            class="ms-btn"
            [class.is-active]="conversionSort() === 'asc'"
            (click)="conversionSort.set('asc')"
          >
            {{bp.sortLowest}}
          </button>
        </div>
      </div>

      <app-perf-date-range
        [range]="dateRange()"
        [compact]="true"
        (rangeChange)="dateRange.set($event)"
      />

      @if (hasFilters()) {
        <button type="button" class="clear-filter-btn" (click)="clearFilters()">
          {{bp.clearFilters}}
        </button>
      }
    </div>
  }

  @if (failed()) {
    <div class="error-strip" role="alert">
      <div>
        <p class="err-title">{{bp.campaignLoadError}}</p>
        <p class="err-hint">{{bp.campaignLoadErrorHint}}</p>
      </div>
      <button type="button" class="retry-btn" (click)="retry.emit()">
        {{localization.departmentPerformance.retry}}
      </button>
    </div>
  } @else if (campaigns().length === 0) {
    <p class="empty-box">{{bp.noCampaigns}}</p>
  } @else if (filteredCampaigns().length === 0) {
    <div class="empty-box">
      <p class="empty-title">{{bp.noFilterMatch}}</p>
      <button type="button" class="clear-filter-btn" (click)="clearFilters()">
        {{bp.clearFiltersLong}}
      </button>
    </div>
  } @else {
    <div class="table-scroll thin-scroll">
      <table class="camp-table">
        <thead>
          <tr>
            <th>{{bp.colCampaign}}</th>
            <th class="col-status">{{bp.colStatus}}</th>
            <th class="col-date">{{compact() ? bp.colStartDateShort : bp.colStartDate}}</th>
            <th class="col-date">{{compact() ? bp.colDeadlineShort : bp.colDeadline}}</th>
            <th class="col-progress">{{bp.colProgress}}</th>
            <th class="col-num">{{compact() ? bp.colHandledShort : bp.colHandled}}</th>
            <th class="col-num col-conv">
              {{compact() ? bp.colConversionShort : bp.colConversion}}
            </th>
          </tr>
        </thead>
        <tbody>
          @for (c of filteredCampaigns(); track c.id) {
            @let pTone = progressTone(c);
            @let conv = conversionPercent(c);
            <tr>
              <td class="col-name">
                <a class="row-link" routerLink="/campaigns/detail" [state]="{ campaignId: c.id }">
                  {{c.name}}
                </a>
              </td>
              <td class="col-status">
                <span class="status-pill" [attr.data-status]="c.status">
                  {{statusText(c.status)}}
                </span>
              </td>
              <td class="col-date num">{{formatDate(c.startDate)}}</td>
              <td class="col-date num">{{formatDate(c.endDate)}}</td>
              <td class="col-progress">
                <span class="prog-cell">
                  <span class="prog-track" aria-hidden="true">
                    <span
                      class="prog-fill"
                      [attr.data-tone]="pTone"
                      [style.width.%]="clampedProgress(c.progressPercent)"
                    ></span>
                  </span>
                  <span class="prog-pct num" [attr.data-tone]="pTone">
                    {{formatPercent(c.progressPercent, 0)}}
                  </span>
                </span>
              </td>
              <td class="col-num num">{{handledDisplay(c)}}</td>
              <td class="col-num col-conv">
                <span class="conv-wrap">
                  @if (conv !== null) {
                    <span class="conv-val num" tabindex="0">
                      {{formatPercent(conv, 1)}}
                      <span class="dark-tip" role="tooltip">{{conversionTip(c)}}</span>
                    </span>
                  } @else {
                    <span class="muted num">—</span>
                  }
                  <a
                    class="row-chev"
                    routerLink="/campaigns/detail"
                    [state]="{ campaignId: c.id }"
                    [attr.aria-label]="c.name"
                    >›</a
                  >
                </span>
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .conv-switch,
    .prog-cell,
    .conv-wrap {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .conv-label {
      color: var(--faint);
      font-size: 11px;
      white-space: nowrap;
    }
    .mini-switch {
      display: inline-flex;
      align-items: center;
      height: 28px;
      padding: 2px;
      border-radius: 6px;
      background: #e9edf3;
      box-sizing: border-box;
      &.is-compact {
        height: 26px;
      }
    }
    .ms-btn {
      height: 100%;
      padding: 0 10px;
      border: 0;
      border-radius: 4px;
      background: transparent;
      color: var(--muted);
      font:
        400 11px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
      white-space: nowrap;
      &.is-active {
        background: #fff;
        color: var(--blue-ink);
        font-weight: 700;
        box-shadow: 0 1px 2px rgb(15 23 42 / 8%);
      }
    }
    .error-strip {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      margin: 0 16px 14px;
      padding: 10px 14px;
      border: 1px solid var(--danger-border);
      border-radius: 6px;
      background: var(--danger-bg);
    }
    .err-title {
      margin: 0;
      color: var(--danger-ink);
      font-size: 12px;
      font-weight: 700;
    }
    .err-hint {
      margin: 2px 0 0;
      color: #9f1239;
      font-size: 11px;
    }
    .retry-btn {
      height: 26px;
      padding: 0 12px;
      border: 1px solid var(--line-btn);
      border-radius: 6px;
      background: #fff;
      color: var(--ink);
      font:
        700 11.5px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
      white-space: nowrap;
    }
    .table-scroll {
      max-height: 210px;
      overflow: auto;
      border-top: 1px solid var(--line);
    }
    .camp-table {
      width: 100%;
      min-width: 720px;
      border-collapse: collapse;
      font-size: 12px;
    }
    .camp-table thead th {
      position: sticky;
      top: 0;
      z-index: 2;
      height: 28px;
      padding: 0 10px;
      background: var(--head);
      border-bottom: 1px solid var(--line);
      color: var(--muted);
      font-size: 11px;
      font-weight: 700;
      text-align: left;
      white-space: nowrap;
    }
    .camp-table th:first-child,
    .camp-table td:first-child {
      padding-left: 16px;
    }
    .camp-table th:last-child,
    .camp-table td:last-child {
      padding-right: 16px;
    }
    .camp-table tbody td {
      height: 30px;
      padding: 0 10px;
      border-bottom: 1px solid var(--line-row);
      vertical-align: middle;
      white-space: nowrap;
    }
    .camp-table tbody tr:last-child td {
      border-bottom: 0;
    }
    .camp-table tbody tr:hover {
      background: var(--hover);
    }
    .col-name {
      max-width: 260px;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .row-link {
      color: var(--ink);
      font-weight: 700;
      text-decoration: none;
      &:hover {
        color: var(--blue-ink);
        text-decoration: underline;
      }
    }
    .col-status {
      text-align: center !important;
      width: 114px;
    }
    .status-pill {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 98px;
      height: 20px;
      border-radius: 5px;
      border: 1px solid transparent;
      font-size: 10.5px;
      font-weight: 700;
      box-sizing: border-box;
      &[data-status='RUNNING'] {
        background: #eff6ff;
        border-color: #bfdbfe;
        color: #1d4ed8;
      }
      &[data-status='COMPLETED'] {
        background: #e0f3ec;
        border-color: #a7f3d0;
        color: #047857;
      }
      &[data-status='PLANNED'] {
        background: #f1f5f9;
        border-color: #cbd5e1;
        color: #475569;
      }
      &[data-status='PAUSED'] {
        background: #fdeee2;
        border-color: #fcd34d;
        color: #b45309;
      }
      &[data-status='CANCELLED'] {
        background: #fff1f2;
        border-color: #fecdd3;
        color: #be123c;
      }
    }
    .col-date {
      color: var(--muted);
      text-align: center !important;
    }
    .col-progress {
      min-width: 140px;
    }
    .prog-cell {
      width: 100%;
      gap: 8px;
    }
    .prog-track {
      flex: 1;
      height: 7px;
      border-radius: 3.5px;
      background: #e2e8f0;
      overflow: hidden;
    }
    .prog-fill {
      display: block;
      height: 100%;
      border-radius: 3.5px;
      background: var(--tone, var(--blue));
      transition: width var(--dur-slow, 360ms) var(--ease-out, ease-out);
    }
    .prog-pct {
      min-width: 34px;
      text-align: right;
      font-weight: 700;
      color: var(--tone, var(--ink));
    }
    [data-tone='good'] {
      --tone: #047857;
    }
    [data-tone='mid'] {
      --tone: #2563eb;
    }
    [data-tone='low'] {
      --tone: #c2570f;
    }
    [data-tone='critical'] {
      --tone: #cf3341;
    }
    [data-tone='muted'] {
      --tone: #64748b;
    }
    .conv-wrap {
      justify-content: flex-end;
      gap: 8px;
    }
    .conv-val {
      position: relative;
      font-weight: 700;
      color: var(--ink);
      cursor: default;
      &:hover .dark-tip,
      &:focus-visible .dark-tip {
        opacity: 1;
        visibility: visible;
      }
    }
    .dark-tip {
      position: absolute;
      right: calc(100% + 8px);
      top: 50%;
      transform: translateY(-50%);
      z-index: 50;
      padding: 5px 10px;
      border-radius: 6px;
      background: #0f172a;
      color: #fff;
      font-size: 11px;
      font-weight: 700;
      white-space: nowrap;
      pointer-events: none;
      opacity: 0;
      visibility: hidden;
      box-shadow: 0 4px 12px rgb(15 23 42 / 22%);
      transition: opacity 140ms ease;
    }
    .row-chev {
      color: var(--disabled);
      font-size: 13px;
      text-decoration: none;
    }
  `,
})
export class PerfCampaignPaceComponent extends LocalizedComponent {
  readonly campaigns = input.required<CampaignSummary[]>();
  readonly title = input<string>('');
  readonly compact = input<boolean>(false);
  readonly failed = input(false);
  readonly retry = output<void>();

  protected readonly statusFilter = signal<string>('');
  protected readonly conversionSort = signal<'desc' | 'asc'>('desc');
  protected readonly dateRange = signal<DateRangeValue>({ from: null, to: null });

  private readonly todayIso = new Date().toISOString().slice(0, 10);

  protected readonly hasFilters = computed(() =>
    Boolean(this.statusFilter() || this.dateRange().from || this.dateRange().to),
  );

  protected readonly statusOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    const all = this.campaigns();
    const counts = new Map<CampaignStatus, number>();
    for (const c of all) {
      counts.set(c.status, (counts.get(c.status) ?? 0) + 1);
    }
    return [
      {
        value: '',
        label: bp.filterAllStatuses,
        shortLabel: bp.filterAll,
        count: all.length,
        dividerAfter: true,
      },
      ...ALL_STATUSES.map((st) => ({
        value: st,
        label: this.statusText(st),
        count: counts.get(st) ?? 0,
        dotColor: STATUS_DOTS[st],
      })),
    ];
  });

  protected readonly filteredCampaigns = computed<CampaignSummary[]>(() => {
    const st = this.statusFilter();
    const { from, to } = this.dateRange();
    const dir = this.conversionSort();

    const filtered = this.campaigns().filter((c) => {
      if (st && c.status !== st) return false;
      if (from && c.startDate < from) return false;
      if (to && c.startDate > to) return false;
      return true;
    });

    return [...filtered].sort((a, b) => {
      const ra = campaignConversionRate(a);
      const rb = campaignConversionRate(b);
      if (ra == null && rb == null) return a.name.localeCompare(b.name);
      if (ra == null) return 1;
      if (rb == null) return -1;
      return dir === 'desc' ? rb - ra : ra - rb;
    });
  });

  protected readonly countPill = computed(() =>
    this.i18n.translate('branchPerformance.campaignsCount', {
      count: this.filteredCampaigns().length,
    }),
  );

  protected clearFilters(): void {
    this.statusFilter.set('');
    this.dateRange.set({ from: null, to: null });
  }

  protected statusText(status: CampaignStatus): string {
    const bp = this.localization.branchPerformance as Record<string, unknown>;
    const key = campaignStatusKey(status);
    const val = bp[key];
    return typeof val === 'string' ? val : status;
  }

  protected progressTone(c: CampaignSummary) {
    return campaignProgressToneOf(c, this.todayIso);
  }

  protected clampedProgress(value: number): number {
    return Math.max(0, Math.min(100, value ?? 0));
  }

  protected conversionPercent(c: CampaignSummary): number | null {
    return campaignConversionRate(c);
  }

  protected formatPercent(value: number | null, decimals: number): string {
    return value == null
      ? NOT_AVAILABLE
      : `${formatValue(this.i18n.currentLanguage(), value, decimals)}%`;
  }

  protected formatDate(iso: string): string {
    return formatShortDate(iso, this.compact());
  }

  protected handledDisplay(c: CampaignSummary): string {
    if (c.customerTotal > 0) {
      return this.compact()
        ? `${c.customerHandled}/${c.customerTotal}`
        : `${c.customerHandled} / ${c.customerTotal} ${this.localization.branchPerformance.customerUnitShort}`;
    }
    return `${c.completedWorksCount}/${c.generatedWorksCount}`;
  }

  protected conversionTip(c: CampaignSummary): string {
    return this.i18n.translate('branchPerformance.conversionTooltip', {
      closed: c.customerClosed,
      handled: c.customerHandled,
    });
  }
}
