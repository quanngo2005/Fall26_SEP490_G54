import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { DepartmentChildUnit, PerformanceCompareMode } from '../../core/department.models';
import { barWidth, formatSigned, formatValue, toneOf } from './performance-display';

/** Visual only: room right of the longest bar for its value label. */
const LABEL_HEADROOM = 1.18;

/**
 * Redesigned "Hiệu suất đơn vị trực thuộc" card matching `branch-performance-main.svg`:
 * inline legend right-aligned on title row (`#b9c6d4` prev vs `#2563eb` cur), unit count pill,
 * scrollable 42px rows showing employee count (not scored progress), dual horizontal bars,
 * signed delta, and chevron navigating directly to `/branch-performance/evaluations`.
 */
@Component({
  selector: 'app-perf-child-units',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    @let bp = localization.branchPerformance;
@let dp = localization.departmentPerformance;
<section class="card" id="child-units" aria-labelledby="child-units-title">
  <div class="card-head head-bordered">
    <div class="card-title-group">
      <h2 id="child-units-title">{{bp.childUnitsTitle}}</h2>
      <span class="count-pill">{{unitsCountText()}}</span>
    </div>
    @if (periodName()) {
      <div class="legend" aria-hidden="true">
        @if (compareName()) {
          <span class="legend-item">
            <i class="swatch prev"></i>
            <span class="num">{{compareName()}}</span>
          </span>
        }
        <span class="legend-item cur-item">
          <i class="swatch cur"></i>
          <span class="num">{{periodName()}}</span>
        </span>
      </div>
    }
  </div>

  @if (units().length) {
    <div class="units-scroll thin-scroll">
      @for (unit of units(); track unit.id) {
        <a
          class="unit-row"
          routerLink="/branch-performance/evaluations"
          [state]="{ departmentId: unit.id, periodId: periodId() ?? undefined }"
        >
          <span class="unit-meta">
            <b class="unit-name">{{unit.name}}</b>
            <small class="unit-sub num">{{unit.employeeCount}} {{dp.employeesUnit}}</small>
          </span>

          <span class="bars" aria-hidden="true">
            @if (compareName()) {
              <span class="bar-line">
                <span class="bar prev" [style.width.%]="width(unit.previousAverage)"></span>
                <em class="bar-val num">{{score(unit.previousAverage)}}</em>
              </span>
            }
            <span class="bar-line">
              <span class="bar cur" [style.width.%]="width(unit.average)"></span>
              <em class="bar-val cur-val num">{{score(unit.average)}}</em>
            </span>
          </span>

          <span class="delta num" [class]="tone(unit.changeFromPrevious)">
            {{arrow(unit.changeFromPrevious)}}
          </span>
          <span class="chev" aria-hidden="true">›</span>
        </a>
      }
    </div>
  } @else {
    <p class="empty-box">{{bp.noChildUnits}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .head-bordered {
      border-bottom: 1px solid var(--line-row);
    }
    .legend {
      display: inline-flex;
      align-items: center;
      gap: 14px;
      font-size: 11.5px;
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
      width: 10px;
      height: 10px;
      border-radius: 2px;
      flex: none;
    }
    .swatch.prev,
    .bar.prev {
      background: var(--slate-bar);
    }
    .swatch.cur,
    .bar.cur {
      background: var(--blue);
    }
    .units-scroll {
      max-height: 336px;
      overflow-y: auto;
      padding: 0 16px;
    }
    .unit-row {
      display: grid;
      grid-template-columns: minmax(120px, 168px) minmax(0, 1fr) 56px 12px;
      align-items: center;
      gap: 10px;
      min-height: 42px;
      padding: 5px 4px;
      border-bottom: 1px solid var(--line-sub);
      color: var(--ink);
      text-decoration: none;

      &:last-child {
        border-bottom: 0;
      }
      &:hover {
        background: var(--hover);
      }
      &:focus-visible {
        outline: 2px solid var(--blue);
        outline-offset: -2px;
        border-radius: 4px;
      }
    }
    .unit-meta {
      min-width: 0;
    }
    .unit-name {
      display: block;
      font-size: 12px;
      font-weight: 700;
      color: var(--ink);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .unit-sub {
      display: block;
      font-size: 10.5px;
      color: var(--faint);
      line-height: 1.3;
    }
    .bars {
      display: flex;
      flex-direction: column;
      gap: 3px;
      min-width: 0;
    }
    .bar-line {
      display: flex;
      align-items: center;
      gap: 6px;
      min-width: 0;
    }
    .bar {
      display: block;
      height: 10px;
      border-radius: 2px;
      min-width: 2px;
      transition: width var(--dur-slow, 360ms) var(--ease-out, ease-out);
    }
    .bar.cur {
      height: 11px;
    }
    .bar-val {
      font-style: normal;
      font-size: 10.5px;
      color: var(--muted);
      white-space: nowrap;
      flex: none;
    }
    .bar-val.cur-val {
      font-size: 11px;
      font-weight: 700;
      color: var(--ink);
    }
    .delta {
      text-align: right;
      font-size: 12px;
      font-weight: 700;
      white-space: nowrap;
    }
    .chev {
      color: var(--disabled);
      font-size: 14px;
      text-align: right;
    }
  `,
})
export class PerfChildUnitsComponent extends LocalizedComponent {
  readonly units = input.required<DepartmentChildUnit[]>();
  readonly periodName = input<string | null>(null);
  readonly periodId = input<string | null>(null);
  readonly compareName = input<string | null>(null);
  readonly compare = input<PerformanceCompareMode>('PREVIOUS');

  protected readonly unitsCountText = computed(() =>
    this.i18n.translate('branchPerformance.unitsCount', { count: this.units().length }),
  );

  private readonly max = computed(
    () =>
      Math.max(0, ...this.units().flatMap((u) => [u.average ?? 0, u.previousAverage ?? 0])) *
      LABEL_HEADROOM,
  );

  protected width(value: number | null): number {
    return barWidth(value, this.max());
  }

  protected score(value: number | null): string {
    return formatValue(this.i18n.currentLanguage(), value, 2);
  }

  protected arrow(value: number | null): string {
    return formatSigned(this.i18n.currentLanguage(), value, 2);
  }

  protected tone(value: number | null): string {
    return toneOf(value) ?? '';
  }
}
