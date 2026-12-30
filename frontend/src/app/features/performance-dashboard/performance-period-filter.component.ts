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
import { PerformanceCompareMode } from '../../core/department.models';

export interface SelectablePeriod {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly periodType: string;
  readonly startDate: string;
  readonly endDate: string;
}

type PeriodKind = 'MONTH' | 'QUARTER' | 'YEAR';
const ALLOWED_KINDS: readonly PeriodKind[] = ['MONTH', 'QUARTER', 'YEAR'];

/**
 * Standard 3-part joined period selector (`[ Year ▾ | Period Type ▾ | Specific Period ▾ ]`)
 * with optional 2-way comparison switch (`So sánh: [ Kỳ trước | Cùng kỳ năm trước ]`).
 * Matches `Screen Design/Shared Designs/period-filter.svg`.
 */
@Component({
  selector: 'app-perf-period-filter',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
@let dp = localization.departmentPerformance;
<div class="period-bar">
  <div class="joined-select" role="group" [attr.aria-label]="dp.period">
    <!-- Segment 1: Year -->
    <div class="seg-wrap">
      <button
        type="button"
        class="seg-btn seg-year"
        [class.is-open]="openMenu() === 'year'"
        [disabled]="years().length <= 1"
        [attr.aria-expanded]="openMenu() === 'year'"
        [attr.aria-label]="bp.yearSelectAria"
        (click)="toggleMenu('year')"
      >
        <span class="num bold">{{selectedYear() ?? '—'}}</span>
        <svg class="chev" viewBox="0 0 12 12" aria-hidden="true">
          <path d="M3 4.5 6 7.5 9 4.5" />
        </svg>
      </button>
      @if (openMenu() === 'year') {
        <ul class="seg-menu dropdown-menu" role="listbox">
          @for (y of years(); track y) {
            <li
              role="option"
              class="seg-opt num"
              [class.is-active]="y === selectedYear()"
              [attr.aria-selected]="y === selectedYear()"
              (click)="pickYear(y)"
              (keydown.enter)="pickYear(y)"
              tabindex="0"
            >
              <span>{{y}}</span>
              @if (y === selectedYear()) {
                <span class="check" aria-hidden="true">✓</span>
              }
            </li>
          }
        </ul>
      }
    </div>

    <span class="divider" aria-hidden="true"></span>

    <!-- Segment 2: Period Type -->
    <div class="seg-wrap">
      <button
        type="button"
        class="seg-btn seg-type"
        [class.is-open]="openMenu() === 'type'"
        [disabled]="availableKinds().length <= 1"
        [attr.aria-expanded]="openMenu() === 'type'"
        [attr.aria-label]="bp.periodTypeSelectAria"
        (click)="toggleMenu('type')"
      >
        <span>{{kindLabel(selectedKind())}}</span>
        <svg class="chev" viewBox="0 0 12 12" aria-hidden="true">
          <path d="M3 4.5 6 7.5 9 4.5" />
        </svg>
      </button>
      @if (openMenu() === 'type') {
        <ul class="seg-menu dropdown-menu" role="listbox">
          @for (k of availableKinds(); track k) {
            <li
              role="option"
              class="seg-opt"
              [class.is-active]="k === selectedKind()"
              [attr.aria-selected]="k === selectedKind()"
              (click)="pickKind(k)"
              (keydown.enter)="pickKind(k)"
              tabindex="0"
            >
              <span>{{kindLabel(k)}}</span>
              @if (k === selectedKind()) {
                <span class="check" aria-hidden="true">✓</span>
              }
            </li>
          }
        </ul>
      }
    </div>

    <span class="divider" aria-hidden="true"></span>

    <!-- Segment 3: Specific Period -->
    <div class="seg-wrap seg-wrap-specific">
      @if (selectedKind() === 'YEAR') {
        <span class="seg-static">{{bp.fullYear}}</span>
      } @else {
        <button
          type="button"
          class="seg-btn seg-specific"
          [class.is-open]="openMenu() === 'period'"
          [disabled]="matchingPeriods().length === 0"
          [attr.aria-expanded]="openMenu() === 'period'"
          [attr.aria-label]="bp.specificPeriodSelectAria"
          (click)="toggleMenu('period')"
        >
          <span class="num bold specific-text">{{specificLabel(currentPeriod())}}</span>
          <svg class="chev chev-blue" viewBox="0 0 12 12" aria-hidden="true">
            <path d="M3 4.5 6 7.5 9 4.5" />
          </svg>
        </button>
        @if (openMenu() === 'period') {
          <ul class="seg-menu dropdown-menu" role="listbox">
            @for (p of matchingPeriods(); track p.id) {
              <li
                role="option"
                class="seg-opt num"
                [class.is-active]="p.id === selectedPeriodId()"
                [attr.aria-selected]="p.id === selectedPeriodId()"
                (click)="pickPeriod(p.id)"
                (keydown.enter)="pickPeriod(p.id)"
                tabindex="0"
              >
                <span>{{specificLabel(p)}}</span>
                @if (p.id === selectedPeriodId()) {
                  <span class="check" aria-hidden="true">✓</span>
                }
              </li>
            }
          </ul>
        }
      }
    </div>
  </div>

  @if (showCompare()) {
    <div class="compare-group">
      <span class="compare-label">{{dp.compare}}:</span>
      <div class="switch-track" role="group" [attr.aria-label]="dp.compare">
        <button
          type="button"
          class="switch-btn"
          [class.is-active]="compareMode() === 'PREVIOUS'"
          [disabled]="!hasPrevious() || selectedKind() === 'YEAR'"
          (click)="selectCompare('PREVIOUS')"
        >
          {{dp.comparePrevious}}
        </button>
        <button
          type="button"
          class="switch-btn"
          [class.is-active]="compareMode() === 'SAME_LAST_YEAR'"
          [disabled]="!hasSameLastYear()"
          (click)="selectCompare('SAME_LAST_YEAR')"
        >
          {{dp.compareSameLastYear}}
        </button>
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
    .period-bar {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 12px;
    }
    .joined-select {
      display: inline-flex;
      align-items: center;
      height: 32px;
      border: 1px solid #d3dae4;
      border-radius: 6px;
      background: #ffffff;
      box-sizing: border-box;
    }
    .seg-wrap {
      position: relative;
      display: inline-flex;
      height: 100%;
    }
    .seg-btn {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      height: 100%;
      padding: 0 11px;
      border: 0;
      background: transparent;
      color: #4d5f73;
      font:
        400 12.5px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
      white-space: nowrap;

      &:hover:not(:disabled) {
        background: #f8fafc;
      }
      &:disabled {
        cursor: default;
        opacity: 0.75;
      }
      &:focus-visible {
        outline: 2px solid #2563eb;
        outline-offset: -2px;
        border-radius: 5px;
      }
    }
    .seg-year {
      color: #14202e;
    }
    .seg-specific {
      min-width: 72px;
      justify-content: space-between;
    }
    .specific-text {
      color: #2563eb;
    }
    .seg-static {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 78px;
      padding: 0 12px;
      color: #4d5f73;
      font-size: 12.5px;
      font-weight: 700;
    }
    .divider {
      width: 1px;
      height: 20px;
      background: #dde4ec;
      flex: none;
    }
    .chev {
      width: 12px;
      height: 12px;
      fill: none;
      stroke: #718096;
      stroke-width: 1.6;
      stroke-linecap: round;
      stroke-linejoin: round;
      flex: none;
    }
    .chev-blue {
      stroke: #2563eb;
    }
    .seg-btn.is-open .chev {
      transform: rotate(180deg);
    }
    .seg-menu {
      position: absolute;
      top: calc(100% + 5px);
      left: 0;
      z-index: 60;
      min-width: 120px;
      max-height: 260px;
      overflow-y: auto;
      margin: 0;
      padding: 5px;
      list-style: none;
      border: 1px solid #d3dae4;
      border-radius: 8px;
      background: #ffffff;
      box-shadow: 0 8px 20px rgb(15 23 42 / 11%);
    }
    .seg-opt {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      height: 26px;
      padding: 0 8px;
      border-radius: 5px;
      color: #14202e;
      font-size: 12px;
      cursor: pointer;
      white-space: nowrap;

      &:hover {
        background: #f0f4fa;
      }
      &.is-active {
        background: #eff6ff;
        color: #1d4ed8;
        font-weight: 700;
      }
    }
    .check {
      color: #2563eb;
      font-weight: 700;
    }
    .compare-group {
      display: inline-flex;
      align-items: center;
      gap: 8px;
    }
    .compare-label {
      color: #4d5f73;
      font-size: 12px;
      white-space: nowrap;
    }
    .switch-track {
      display: inline-flex;
      align-items: center;
      height: 32px;
      padding: 2px;
      border-radius: 6px;
      background: #e9edf3;
      box-sizing: border-box;
    }
    .switch-btn {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      height: 28px;
      padding: 0 12px;
      border: 0;
      border-radius: 4px;
      background: transparent;
      color: #4d5f73;
      font:
        400 12px/1 'Nunito Sans',
        sans-serif;
      cursor: pointer;
      white-space: nowrap;

      &.is-active {
        background: #ffffff;
        color: #14202e;
        font-weight: 700;
        box-shadow: 0 1px 2px rgb(15 23 42 / 8%);
      }
      &:disabled:not(.is-active) {
        color: #94a3b8;
        cursor: not-allowed;
      }
    }
    .num {
      font-variant-numeric: tabular-nums;
    }
    .bold {
      font-weight: 700;
    }
  `,
})
export class PerfPeriodFilterComponent extends LocalizedComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  readonly periods = input.required<readonly SelectablePeriod[]>();
  readonly selectedPeriodId = input<string | null>(null);
  readonly showCompare = input<boolean>(true);
  readonly compareMode = input<PerformanceCompareMode>('PREVIOUS');
  readonly hasPrevious = input<boolean>(true);
  readonly hasSameLastYear = input<boolean>(true);

  readonly periodChange = output<string>();
  readonly compareChange = output<PerformanceCompareMode>();

  protected readonly openMenu = signal<'year' | 'type' | 'period' | null>(null);

  protected readonly supportedPeriods = computed(() =>
    this.periods().filter((p) => ALLOWED_KINDS.includes(p.periodType as PeriodKind)),
  );

  protected readonly currentPeriod = computed<SelectablePeriod | null>(() => {
    const id = this.selectedPeriodId();
    const list = this.supportedPeriods();
    return list.find((p) => p.id === id) ?? list[0] ?? null;
  });

  protected readonly selectedYear = computed<number | null>(() => {
    const cur = this.currentPeriod();
    return cur ? this.yearOf(cur) : null;
  });

  protected readonly selectedKind = computed<PeriodKind>(() => {
    const cur = this.currentPeriod();
    return (cur?.periodType as PeriodKind) ?? 'MONTH';
  });

  protected readonly years = computed<number[]>(() => {
    const set = new Set<number>();
    for (const p of this.supportedPeriods()) {
      const y = this.yearOf(p);
      if (y) set.add(y);
    }
    return [...set].sort((a, b) => b - a);
  });

  protected readonly availableKinds = computed<PeriodKind[]>(() => {
    const y = this.selectedYear();
    const inYear = new Set(
      this.supportedPeriods()
        .filter((p) => y == null || this.yearOf(p) === y)
        .map((p) => p.periodType as PeriodKind),
    );
    const ordered = ALLOWED_KINDS.filter((k) => inYear.has(k));
    return ordered.length > 0 ? ordered : [...ALLOWED_KINDS];
  });

  protected readonly matchingPeriods = computed<SelectablePeriod[]>(() => {
    const y = this.selectedYear();
    const k = this.selectedKind();
    return this.supportedPeriods()
      .filter((p) => p.periodType === k && (y == null || this.yearOf(p) === y))
      .sort((a, b) => b.startDate.localeCompare(a.startDate));
  });

  @HostListener('document:click', ['$event'])
  onDocClick(event: MouseEvent): void {
    if (!this.hostRef.nativeElement.contains(event.target as Node)) {
      this.openMenu.set(null);
    }
  }

  @HostListener('document:keydown.escape')
  onEsc(): void {
    this.openMenu.set(null);
  }

  protected toggleMenu(menu: 'year' | 'type' | 'period'): void {
    this.openMenu.update((cur) => (cur === menu ? null : menu));
  }

  protected pickYear(year: number): void {
    this.openMenu.set(null);
    const kind = this.selectedKind();
    const candidates = this.supportedPeriods().filter((p) => this.yearOf(p) === year);
    const sameKind = candidates
      .filter((p) => p.periodType === kind)
      .sort((a, b) => b.startDate.localeCompare(a.startDate));
    const target = sameKind[0] ?? candidates[0];
    if (target && target.id !== this.selectedPeriodId()) {
      this.periodChange.emit(target.id);
    }
  }

  protected pickKind(kind: PeriodKind): void {
    this.openMenu.set(null);
    const year = this.selectedYear();
    const sameYear = this.supportedPeriods()
      .filter((p) => p.periodType === kind && (year == null || this.yearOf(p) === year))
      .sort((a, b) => b.startDate.localeCompare(a.startDate));
    const fallback = this.supportedPeriods()
      .filter((p) => p.periodType === kind)
      .sort((a, b) => b.startDate.localeCompare(a.startDate));
    const target = sameYear[0] ?? fallback[0];
    if (target && target.id !== this.selectedPeriodId()) {
      this.periodChange.emit(target.id);
    }
  }

  protected pickPeriod(id: string): void {
    this.openMenu.set(null);
    if (id !== this.selectedPeriodId()) {
      this.periodChange.emit(id);
    }
  }

  protected selectCompare(mode: PerformanceCompareMode): void {
    if (mode !== this.compareMode()) {
      this.compareChange.emit(mode);
    }
  }

  protected kindLabel(kind: PeriodKind): string {
    const bp = this.localization.branchPerformance;
    if (kind === 'QUARTER') return bp.periodTypeQuarter;
    if (kind === 'YEAR') return bp.periodTypeYear;
    return bp.periodTypeMonth;
  }

  protected specificLabel(period: SelectablePeriod | null): string {
    if (!period) return '—';
    const bp = this.localization.branchPerformance;
    if (period.periodType === 'YEAR') return bp.fullYear;
    const monthMatch = /-M?0?(\d{1,2})$/.exec(period.code);
    if (period.periodType === 'MONTH') {
      const m = monthMatch ? Number(monthMatch[1]) : Number(period.startDate.slice(5, 7));
      return m >= 1 && m <= 12
        ? this.i18n.translate('branchPerformance.monthShort', { n: m })
        : period.name;
    }
    const qMatch = /-Q(\d)$/.exec(period.code);
    if (period.periodType === 'QUARTER') {
      const q = qMatch
        ? Number(qMatch[1])
        : Math.floor((Number(period.startDate.slice(5, 7)) - 1) / 3) + 1;
      return q >= 1 && q <= 4
        ? this.i18n.translate('branchPerformance.quarterShort', { n: q })
        : period.name;
    }
    return period.name;
  }

  private yearOf(p: SelectablePeriod): number {
    const fromDate = Number(p.startDate?.slice(0, 4));
    if (Number.isFinite(fromDate) && fromDate > 1900) return fromDate;
    const m = /^(\d{4})/.exec(p.code);
    return m ? Number(m[1]) : 0;
  }
}
