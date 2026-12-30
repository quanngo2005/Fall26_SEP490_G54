import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { Tone } from './performance-display';

/**
 * Minimal top summary metric tile matching `branch-performance-main.svg` & `department-performance-main.svg`:
 * height 76px, 8px radius, `#dde4ec` border, uppercase 11px 700 `#4d5f73` title, optional compact delta pill,
 * and 26px 700 `#002b49` (`#cf3341` for danger) tabular-nums value. Zero secondary clutter lines.
 */
@Component({
  selector: 'app-perf-metric-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <article
  class="metric-card perf-metric"
  [class.is-clickable]="clickable()"
  [attr.role]="clickable() ? 'link' : null"
  [attr.tabindex]="clickable() ? 0 : null"
  [attr.aria-label]="clickable() ? label() : null"
  (click)="clickable() && activate.emit()"
  (keydown.enter)="clickable() && activate.emit()"
>
  <div class="pm-head">
    <span class="pm-title">{{label()}}</span>
    @if (delta()) {
      <span class="pm-pill num" [class]="deltaPillClass()">{{delta()}}</span>
    }
  </div>
  <div class="pm-body">
    <span class="pm-value num" [class]="valueToneClass()">{{value()}}</span>
  </div>
</article>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
      font-family: 'Nunito Sans', 'Segoe UI', Arial, sans-serif;
    }
    .perf-metric {
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      height: 100%;
      min-height: 76px;
      padding: 12px 16px;
      box-sizing: border-box;
      border: 1px solid #dde4ec;
      border-radius: 8px;
      background: #ffffff;
      box-shadow: 0 1px 2px rgb(15 23 42 / 4%);
    }
    .pm-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      min-height: 20px;
    }
    .pm-title {
      color: #4d5f73;
      font-size: 11px;
      font-weight: 700;
      letter-spacing: 0.03em;
      text-transform: uppercase;
      line-height: 1.25;
    }
    .pm-pill {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      height: 20px;
      padding: 0 8px;
      border-radius: 5px;
      font-size: 11px;
      font-weight: 700;
      white-space: nowrap;
      background: #f1f5f9;
      color: #4d5f73;
    }
    .pm-pill-up {
      background: #e0f3ec;
      color: #047857;
    }
    .pm-pill-down {
      background: #fff1f2;
      color: #cf3341;
    }
    .pm-pill-warn {
      background: #fdeee2;
      color: #b45309;
    }
    .pm-body {
      margin-top: 4px;
    }
    .pm-value {
      display: block;
      color: #002b49;
      font-size: 26px;
      font-weight: 700;
      line-height: 1.15;

      &.tone-up {
        color: #047857;
      }
      &.tone-down {
        color: #cf3341;
      }
      &.tone-warn {
        color: #b45309;
      }
    }
    .num {
      font-variant-numeric: tabular-nums;
    }
    .perf-metric.is-clickable {
      cursor: pointer;

      &:hover,
      &:focus-visible {
        border-color: #93c5fd;
        box-shadow: 0 6px 16px rgb(37 99 235 / 10%);
        transform: translateY(-2px);
        outline: none;
      }
    }
  `,
})
export class PerfMetricCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly valueTone = input<Tone | 'warn' | null>(null);
  readonly delta = input<string | null>(null);
  readonly deltaTone = input<Tone | 'warn' | null>(null);
  readonly clickable = input(false);
  readonly activate = output<void>();

  protected readonly deltaPillClass = computed(() => {
    const tone = this.deltaTone();
    if (tone === 'up') return 'pm-pill-up';
    if (tone === 'down') return 'pm-pill-down';
    if (tone === 'warn') return 'pm-pill-warn';
    return '';
  });

  protected readonly valueToneClass = computed(() => {
    const tone = this.valueTone();
    if (tone === 'up') return 'tone-up';
    if (tone === 'down') return 'tone-down';
    if (tone === 'warn') return 'tone-warn';
    return '';
  });
}
