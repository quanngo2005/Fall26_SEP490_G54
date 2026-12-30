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

export interface PerfFilterOption {
  readonly value: string;
  readonly label: string;
  readonly shortLabel?: string;
  readonly count?: number;
  readonly dotColor?: string;
  readonly badgeText?: string;
  readonly badgeBg?: string;
  readonly badgeFg?: string;
  readonly star?: boolean;
  readonly dividerAfter?: boolean;
}

/**
 * Compact uniform dropdown filter matching `Screen Design/Shared Designs/filter-dropdown-popovers.svg`.
 * Supports 4 visual states: Default, Hover, Filtered (`#eff6ff` / `#93c5fd`), and Open (`#2563eb` ring).
 */
@Component({
  selector: 'app-perf-filter-dropdown',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pf-root" [class.is-open]="open()" [class.is-filtered]="isFiltered()">
  <button
    type="button"
    class="pf-trigger"
    [class.is-compact]="compact()"
    [attr.aria-expanded]="open()"
    [attr.aria-label]="ariaLabel() || label()"
    aria-haspopup="listbox"
    (click)="toggle()"
  >
    <span class="pf-prefix">{{label()}}:</span>
    @if (selectedOption()?.star) {
      <svg class="pf-star" viewBox="0 0 10 10" aria-hidden="true">
        <path
          d="M5 0.5l1.2 2.4 2.7.4-1.9 1.9.4 2.6-2.4-1.2-2.4 1.2.4-2.6-1.9-1.9 2.7-.4z"
          fill="#f59e0b"
          stroke="#d97706"
          stroke-width="0.6"
          stroke-linejoin="round"
        />
      </svg>
    }
    <span class="pf-val">{{selectedDisplay()}}</span>
    <svg class="pf-chev" viewBox="0 0 12 12" aria-hidden="true">
      <path d="M3 4.5 6 7.5 9 4.5" />
    </svg>
  </button>

  @if (open()) {
    <ul
      class="pf-menu dropdown-menu"
      [class.align-right]="alignRight()"
      role="listbox"
      [attr.aria-label]="ariaLabel() || label()"
    >
      @for (opt of options(); track opt.value) {
        <li
          role="option"
          tabindex="0"
          class="pf-opt"
          [class.is-selected]="opt.value === value()"
          [attr.aria-selected]="opt.value === value()"
          (click)="select(opt.value)"
          (keydown.enter)="select(opt.value)"
        >
          <span class="pf-opt-left">
            @if (opt.dotColor) {
              <i class="pf-dot" [style.background]="opt.dotColor" aria-hidden="true"></i>
            }
            @if (opt.star) {
              <svg class="pf-star" viewBox="0 0 10 10" aria-hidden="true">
                <path
                  d="M5 0.5l1.2 2.4 2.7.4-1.9 1.9.4 2.6-2.4-1.2-2.4 1.2.4-2.6-1.9-1.9 2.7-.4z"
                  fill="#f59e0b"
                  stroke="#d97706"
                  stroke-width="0.6"
                  stroke-linejoin="round"
                />
              </svg>
            }
            @if (opt.badgeText) {
              <span
                class="pf-badge num"
                [style.background]="opt.badgeBg"
                [style.color]="opt.badgeFg"
                >{{opt.badgeText}}</span
              >
            }
            <span class="pf-opt-label">{{opt.label}}</span>
          </span>
          <span class="pf-opt-right">
            @if (opt.count !== undefined) {
              <span class="pf-count num">{{opt.count}}</span>
            }
            @if (opt.value === value()) {
              <span class="pf-check" aria-hidden="true">✓</span>
            }
          </span>
        </li>
        @if (opt.dividerAfter) {
          <li class="pf-divider" role="separator"></li>
        }
      }
    </ul>
  }
</div>
  `,
  styles: `
    :host {
      display: inline-block;
      font-family: 'Nunito Sans', 'Segoe UI', Arial, sans-serif;
    }
    .pf-root {
      position: relative;
      display: inline-block;
    }
    .pf-trigger {
      display: inline-flex;
      align-items: center;
      gap: 5px;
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
        padding: 0 9px;
      }
      &:hover {
        background: #f8fafc;
        border-color: #94a3b8;
      }
      &:focus-visible {
        outline: 2px solid #2563eb;
        outline-offset: 1px;
      }
    }
    .pf-root.is-filtered .pf-trigger {
      background: #eff6ff;
      border-color: #93c5fd;
      .pf-prefix {
        color: #4d5f73;
      }
      .pf-val {
        color: #1d4ed8;
      }
      .pf-chev {
        stroke: #1d4ed8;
      }
    }
    .pf-root.is-open .pf-trigger {
      background: #ffffff;
      border-color: #2563eb;
      box-shadow: 0 0 0 3px rgb(37 99 235 / 12%);
      .pf-val {
        color: #1d4ed8;
      }
      .pf-chev {
        stroke: #1d4ed8;
        transform: rotate(180deg);
      }
    }
    .pf-prefix {
      color: #718096;
    }
    .pf-val {
      font-weight: 700;
      color: #14202e;
    }
    .pf-chev {
      width: 11px;
      height: 11px;
      margin-left: 2px;
      fill: none;
      stroke: #718096;
      stroke-width: 1.5;
      stroke-linecap: round;
      stroke-linejoin: round;
      flex: none;
    }
    .pf-star {
      width: 10px;
      height: 10px;
      flex: none;
    }
    .pf-menu {
      position: absolute;
      top: calc(100% + 5px);
      left: 0;
      z-index: 60;
      min-width: 210px;
      margin: 0;
      padding: 5px;
      list-style: none;
      border: 1px solid #d3dae4;
      border-radius: 8px;
      background: #ffffff;
      box-shadow: 0 8px 20px rgb(15 23 42 / 11%);

      &.align-right {
        left: auto;
        right: 0;
      }
    }
    .pf-opt {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      height: 26px;
      padding: 0 8px;
      border-radius: 5px;
      color: #14202e;
      font-size: 11.5px;
      cursor: pointer;
      white-space: nowrap;

      &:hover {
        background: #f0f4fa;
      }
      &.is-selected {
        background: #eff6ff;
        color: #1d4ed8;
        font-weight: 700;
      }
    }
    .pf-opt-left {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      min-width: 0;
    }
    .pf-opt-right {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      flex: none;
    }
    .pf-dot {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      flex: none;
    }
    .pf-badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 46px;
      height: 18px;
      padding: 0 4px;
      border-radius: 4px;
      font-size: 10px;
      font-weight: 700;
    }
    .pf-count {
      color: #718096;
      font-size: 11px;
    }
    .pf-opt.is-selected .pf-count {
      color: #1d4ed8;
      font-weight: 700;
    }
    .pf-check {
      color: #2563eb;
      font-weight: 700;
      font-size: 11px;
    }
    .pf-divider {
      height: 1px;
      margin: 4px 6px;
      background: #edf0f4;
    }
    .num {
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class PerfFilterDropdownComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  readonly label = input.required<string>();
  readonly options = input.required<readonly PerfFilterOption[]>();
  readonly value = input.required<string>();
  readonly defaultValue = input<string>('');
  readonly compact = input<boolean>(false);
  readonly alignRight = input<boolean>(false);
  readonly ariaLabel = input<string>('');

  readonly valueChange = output<string>();

  protected readonly open = signal(false);

  protected readonly selectedOption = computed(
    () => this.options().find((o) => o.value === this.value()) ?? this.options()[0] ?? null,
  );

  protected readonly selectedDisplay = computed(() => {
    const opt = this.selectedOption();
    return opt ? (opt.shortLabel ?? opt.label) : '';
  });

  protected readonly isFiltered = computed(() => this.value() !== this.defaultValue());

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
    this.open.update((v) => !v);
  }

  protected select(val: string): void {
    this.open.set(false);
    if (val !== this.value()) {
      this.valueChange.emit(val);
    }
  }
}
