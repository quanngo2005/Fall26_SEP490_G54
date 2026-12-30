import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  HostListener,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { formatShortDate } from './performance-display';

export interface DateRangeValue {
  readonly from: string | null;
  readonly to: string | null;
}

interface CalendarDay {
  readonly iso: string;
  readonly day: number;
  readonly outside: boolean;
}

/**
 * Single-calendar From/To date range picker matching `Screen Design/Shared Designs/filter-dropdown-popovers.svg`.
 * Two clickable tabs (`Từ:` / `Đến:`) share ONE month grid (no quick presets), with `Đặt lại` & `Áp dụng`.
 */
@Component({
  selector: 'app-perf-date-range',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
<div class="dr-root" [class.is-open]="open()" [class.is-filtered]="hasFilter()">
  <button
    type="button"
    class="dr-trigger"
    [class.is-compact]="compact()"
    [attr.aria-expanded]="open()"
    [attr.aria-label]="bp.filterStartDate"
    (click)="toggle()"
  >
    <svg class="dr-cal" viewBox="0 0 14 14" aria-hidden="true">
      <rect x="1.5" y="2.5" width="11" height="10" rx="1.8" />
      <line x1="1.5" y1="5.8" x2="12.5" y2="5.8" />
      <line x1="4.5" y1="1.2" x2="4.5" y2="3.5" />
      <line x1="9.5" y1="1.2" x2="9.5" y2="3.5" />
    </svg>
    @if (!compact()) {
      <span class="dr-prefix">{{bp.filterStartDate}}:</span>
    }
    <span class="dr-val num">{{triggerLabel()}}</span>
    <svg class="dr-chev" viewBox="0 0 12 12" aria-hidden="true">
      <path d="M3 4.5 6 7.5 9 4.5" />
    </svg>
  </button>

  @if (open()) {
    <div class="dr-popover dropdown-menu" [class.align-right]="alignRight()" role="dialog">
      <div class="dr-tabs">
        <button
          type="button"
          class="dr-tab"
          [class.is-active]="activeTab() === 'from'"
          (click)="switchTab('from')"
        >
          <span class="dr-tab-label">{{bp.dateFrom}}:</span>
          <span class="dr-tab-val num">{{draftFrom() ? formatDate(draftFrom()) : '—'}}</span>
        </button>
        <button
          type="button"
          class="dr-tab"
          [class.is-active]="activeTab() === 'to'"
          (click)="switchTab('to')"
        >
          <span class="dr-tab-label">{{bp.dateTo}}:</span>
          <span class="dr-tab-val num">{{draftTo() ? formatDate(draftTo()) : '—'}}</span>
        </button>
      </div>

      <div class="dr-nav">
        <button
          type="button"
          class="dr-nav-btn"
          (click)="shiftMonth(-1)"
          aria-label="Previous month"
        >
          ‹
        </button>
        <span class="dr-month num">{{monthHeader()}}</span>
        <button type="button" class="dr-nav-btn" (click)="shiftMonth(1)" aria-label="Next month">
          ›
        </button>
      </div>

      <div class="dr-weekdays">
        <span>{{bp.weekdays.mon}}</span>
        <span>{{bp.weekdays.tue}}</span>
        <span>{{bp.weekdays.wed}}</span>
        <span>{{bp.weekdays.thu}}</span>
        <span>{{bp.weekdays.fri}}</span>
        <span>{{bp.weekdays.sat}}</span>
        <span>{{bp.weekdays.sun}}</span>
      </div>

      <div class="dr-grid">
        @for (cell of calendarDays(); track cell.iso) {
          <button
            type="button"
            class="dr-day num"
            [class.is-outside]="cell.outside"
            [class.is-in-range]="isInRange(cell.iso)"
            [class.is-edge]="isEdge(cell.iso)"
            (click)="pickDay(cell.iso)"
          >
            {{cell.day}}
          </button>
        }
      </div>

      <div class="dr-foot">
        <button type="button" class="dr-btn dr-reset" (click)="reset()">{{bp.dateReset}}</button>
        <button type="button" class="dr-btn dr-apply" (click)="apply()">{{bp.dateApply}}</button>
      </div>
    </div>
  }
</div>
  `,
  styles: `
    :host {
      display: inline-block;
      font-family: 'Nunito Sans', 'Segoe UI', Arial, sans-serif;
    }
    .dr-root {
      position: relative;
      display: inline-block;
    }
    .dr-trigger {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      height: 28px;
      padding: 0 10px;
      border: 1px solid #d3dae4;
      border-radius: 6px;
      background: #ffffff;
      color: #14202e;
      font:
        400 11.5px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
      white-space: nowrap;

      &.is-compact {
        height: 26px;
        font-size: 11px;
        padding: 0 8px;
      }
      &:hover {
        background: #f8fafc;
        border-color: #94a3b8;
      }
    }
    .dr-root.is-filtered .dr-trigger {
      background: #eff6ff;
      border-color: #93c5fd;
      .dr-val {
        color: #1d4ed8;
      }
      .dr-cal,
      .dr-chev {
        stroke: #1d4ed8;
      }
    }
    .dr-root.is-open .dr-trigger {
      background: #ffffff;
      border-color: #2563eb;
      box-shadow: 0 0 0 3px rgb(37 99 235 / 12%);
      .dr-val {
        color: #1d4ed8;
      }
      .dr-cal,
      .dr-chev {
        stroke: #1d4ed8;
      }
      .dr-chev {
        transform: rotate(180deg);
      }
    }
    .dr-cal {
      width: 13px;
      height: 13px;
      fill: none;
      stroke: #4d5f73;
      stroke-width: 1.25;
      stroke-linecap: round;
      flex: none;
    }
    .dr-prefix {
      color: #718096;
    }
    .dr-val {
      font-weight: 700;
      color: #14202e;
    }
    .dr-chev {
      width: 11px;
      height: 11px;
      fill: none;
      stroke: #718096;
      stroke-width: 1.5;
      stroke-linecap: round;
      flex: none;
    }
    .dr-popover {
      position: absolute;
      top: calc(100% + 5px);
      left: 0;
      z-index: 65;
      width: 276px;
      padding: 10px;
      box-sizing: border-box;
      border: 1px solid #d3dae4;
      border-radius: 8px;
      background: #ffffff;
      box-shadow: 0 8px 20px rgb(15 23 42 / 11%);

      &.align-right {
        left: auto;
        right: 0;
      }
    }
    .dr-tabs {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;
      margin-bottom: 8px;
    }
    .dr-tab {
      display: flex;
      align-items: center;
      gap: 4px;
      height: 28px;
      padding: 0 8px;
      border: 1px solid #d3dae4;
      border-radius: 5px;
      background: #ffffff;
      font:
        400 11px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;

      &.is-active {
        background: #eff6ff;
        border-color: #2563eb;
        .dr-tab-label {
          color: #4d5f73;
        }
        .dr-tab-val {
          color: #1d4ed8;
        }
      }
    }
    .dr-tab-label {
      color: #718096;
      font-size: 10.5px;
    }
    .dr-tab-val {
      color: #14202e;
      font-weight: 700;
      font-size: 11px;
    }
    .dr-nav {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin-bottom: 8px;
    }
    .dr-nav-btn {
      width: 22px;
      height: 22px;
      border: 1px solid #edf0f4;
      border-radius: 4px;
      background: #f8fafc;
      color: #4d5f73;
      font-weight: 700;
      cursor: pointer;
    }
    .dr-month {
      color: #14202e;
      font-size: 11.5px;
      font-weight: 700;
    }
    .dr-weekdays {
      display: grid;
      grid-template-columns: repeat(7, 1fr);
      margin-bottom: 4px;
      text-align: center;
      color: #718096;
      font-size: 9.5px;
      font-weight: 700;
    }
    .dr-grid {
      display: grid;
      grid-template-columns: repeat(7, 1fr);
      gap: 2px 0;
    }
    .dr-day {
      height: 22px;
      border: 0;
      border-radius: 4px;
      background: transparent;
      color: #14202e;
      font:
        400 11px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;

      &:hover {
        background: #f0f4fa;
      }
      &.is-outside {
        color: #cbd5e1;
      }
      &.is-in-range {
        background: #eff6ff;
        border-radius: 0;
      }
      &.is-edge {
        background: #2563eb;
        color: #ffffff;
        font-weight: 700;
        border-radius: 4px;
      }
    }
    .dr-foot {
      display: flex;
      justify-content: flex-end;
      gap: 6px;
      margin-top: 8px;
      padding-top: 8px;
      border-top: 1px solid #edf0f4;
    }
    .dr-btn {
      height: 24px;
      padding: 0 12px;
      border-radius: 5px;
      font:
        700 11px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
    }
    .dr-reset {
      border: 1px solid #d3dae4;
      background: #ffffff;
      color: #4d5f73;
    }
    .dr-apply {
      border: 0;
      background: #002b49;
      color: #ffffff;
    }
    .num {
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class PerfDateRangePickerComponent extends LocalizedComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  readonly range = input<DateRangeValue>({ from: null, to: null });
  readonly compact = input<boolean>(false);
  readonly alignRight = input<boolean>(false);
  readonly rangeChange = output<DateRangeValue>();

  protected readonly open = signal(false);
  protected readonly activeTab = signal<'from' | 'to'>('from');
  protected readonly draftFrom = signal<string | null>(null);
  protected readonly draftTo = signal<string | null>(null);
  protected readonly viewYear = signal(new Date().getFullYear());
  protected readonly viewMonth = signal(new Date().getMonth()); // 0..11

  protected readonly hasFilter = computed(() => Boolean(this.range().from || this.range().to));

  protected readonly triggerLabel = computed(() => {
    const { from, to } = this.range();
    if (!from && !to) return this.localization.branchPerformance.dateRangeAll;
    const short = this.compact();
    return `${from ? formatShortDate(from, short) : '…'} – ${to ? formatShortDate(to, short) : '…'}`;
  });

  protected readonly monthHeader = computed(() =>
    this.i18n.translate('branchPerformance.monthYearHeader', {
      month: this.viewMonth() + 1,
      year: this.viewYear(),
    }),
  );

  protected readonly calendarDays = computed<CalendarDay[]>(() => {
    const y = this.viewYear();
    const m = this.viewMonth();
    const first = new Date(y, m, 1);
    const startOffset = (first.getDay() + 6) % 7; // Monday = 0
    const start = new Date(y, m, 1 - startOffset);
    const days: CalendarDay[] = [];
    for (let i = 0; i < 35; i++) {
      const d = new Date(start.getFullYear(), start.getMonth(), start.getDate() + i);
      days.push({
        iso: this.toIso(d),
        day: d.getDate(),
        outside: d.getMonth() !== m,
      });
    }
    return days;
  });

  @HostListener('document:click', ['$event'])
  onDocClick(event: MouseEvent): void {
    if (!this.hostRef.nativeElement.contains(event.target as Node)) {
      this.open.set(false);
    }
  }

  @HostListener('document:keydown.escape')
  onEsc(): void {
    this.open.set(false);
  }

  protected toggle(): void {
    const next = !this.open();
    if (next) {
      this.draftFrom.set(this.range().from);
      this.draftTo.set(this.range().to);
      this.activeTab.set('from');
      const anchor = this.range().from ?? this.range().to;
      if (anchor) {
        const [y, m] = anchor.split('-').map(Number);
        if (y && m) {
          this.viewYear.set(y);
          this.viewMonth.set(m - 1);
        }
      }
    }
    this.open.set(next);
  }

  protected switchTab(tab: 'from' | 'to'): void {
    this.activeTab.set(tab);
    const anchor = tab === 'from' ? this.draftFrom() : this.draftTo();
    if (anchor) {
      const [y, m] = anchor.split('-').map(Number);
      if (y && m) {
        this.viewYear.set(y);
        this.viewMonth.set(m - 1);
      }
    }
  }

  protected shiftMonth(delta: number): void {
    const next = new Date(this.viewYear(), this.viewMonth() + delta, 1);
    this.viewYear.set(next.getFullYear());
    this.viewMonth.set(next.getMonth());
  }

  protected pickDay(iso: string): void {
    if (this.activeTab() === 'from') {
      this.draftFrom.set(iso);
      const to = this.draftTo();
      if (to && iso > to) this.draftTo.set(iso);
      this.activeTab.set('to');
    } else {
      const from = this.draftFrom();
      if (from && iso < from) {
        this.draftFrom.set(iso);
      } else {
        this.draftTo.set(iso);
      }
    }
  }

  protected isInRange(iso: string): boolean {
    const f = this.draftFrom();
    const t = this.draftTo();
    return Boolean(f && t && iso >= f && iso <= t);
  }

  protected isEdge(iso: string): boolean {
    return iso === this.draftFrom() || iso === this.draftTo();
  }

  protected reset(): void {
    this.draftFrom.set(null);
    this.draftTo.set(null);
    this.open.set(false);
    this.rangeChange.emit({ from: null, to: null });
  }

  protected apply(): void {
    this.open.set(false);
    this.rangeChange.emit({ from: this.draftFrom(), to: this.draftTo() });
  }

  protected formatDate(iso: string | null): string {
    return formatShortDate(iso, false);
  }

  private toIso(d: Date): string {
    const y = d.getFullYear();
    const m = String(d.getMonth() + 1).padStart(2, '0');
    const day = String(d.getDate()).padStart(2, '0');
    return `${y}-${m}-${day}`;
  }
}
