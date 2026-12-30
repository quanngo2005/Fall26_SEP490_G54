import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  achievementLevelOf,
  formatExactKpiValue,
  formatValue,
  NOT_AVAILABLE,
} from './performance-display';
import { PerfKpiRow } from './performance-kpi-group-table.component';

/**
 * Zone 1 Right Bottom card of Department Performance (`department-performance-main.svg`):
 * `★ KPI trọng tâm trong kỳ` with amber count pill and scrollable 3-column table
 * (`Chỉ tiêu | Thực đạt / KH | Tỷ lệ` — NO weight column).
 */
@Component({
  selector: 'app-perf-focus-kpi-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let bp = localization.branchPerformance;
@let dp = localization.departmentPerformance;
<section class="card" aria-labelledby="focus-kpi-title">
  <div class="card-head">
    <div class="card-title-group">
      <svg class="star-gold" viewBox="0 0 10 10" aria-hidden="true">
        <path
          d="M5 0.5l1.2 2.4 2.7.4-1.9 1.9.4 2.6-2.4-1.2-2.4 1.2.4-2.6-1.9-1.9 2.7-.4z"
          fill="#f59e0b"
          stroke="#d97706"
          stroke-width="0.6"
          stroke-linejoin="round"
        />
      </svg>
      <h2 id="focus-kpi-title">{{bp.focusCardTitle}}</h2>
    </div>
    <span class="amber-pill num">{{countLabel()}}</span>
  </div>

  @if (items().length) {
    <div class="focus-scroll thin-scroll">
      <table class="focus-table">
        <thead>
          <tr>
            <th>{{dp.colKpi}}</th>
            <th class="col-num">{{bp.focusColActualPlan}}</th>
            <th class="col-center">{{bp.focusColRate}}</th>
          </tr>
        </thead>
        <tbody>
          @for (item of items(); track item.kpiDefinitionId) {
            <tr>
              <td class="col-name">{{item.name}}</td>
              <td class="col-num">
                <span class="val-actual num">{{formatVal(item.actualValue, item.unit)}}</span>
                <small class="val-plan num">
                  {{bp.focusPlanPrefix}}: {{formatVal(item.targetValue, item.unit)}}
                </small>
              </td>
              <td class="col-center">
                @if (item.achievementPercent !== null) {
                  <span class="rate-pill num" [attr.data-level]="levelOf(item.achievementPercent)">
                    {{formatPct(item.achievementPercent)}}
                  </span>
                } @else {
                  <span class="muted num">—</span>
                }
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  } @else {
    <p class="empty-box">{{bp.focusEmpty}}</p>
  }
</section>
  `,
  styleUrl: './performance-card.scss',
  styles: `
    .amber-pill {
      display: inline-flex;
      align-items: center;
      height: 18px;
      padding: 0 8px;
      border-radius: 9px;
      background: #fef3c7;
      color: #b45309;
      font-size: 10px;
      font-weight: 700;
      white-space: nowrap;
    }
    .focus-scroll {
      max-height: 120px;
      overflow-y: auto;
      border-top: 1px solid var(--line);
    }
    .focus-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 10.5px;
    }
    .focus-table thead th {
      position: sticky;
      top: 0;
      z-index: 1;
      height: 22px;
      padding: 0 8px;
      background: var(--head);
      border-bottom: 1px solid var(--line);
      color: var(--muted);
      font-size: 10px;
      font-weight: 700;
      text-align: left;
      white-space: nowrap;
    }
    .focus-table th:first-child,
    .focus-table td:first-child {
      padding-left: 14px;
    }
    .focus-table th:last-child,
    .focus-table td:last-child {
      padding-right: 12px;
    }
    .focus-table tbody td {
      padding: 4px 8px;
      border-bottom: 1px solid var(--line-sub);
      vertical-align: middle;
    }
    .focus-table tbody tr:last-child td {
      border-bottom: 0;
    }
    .col-name {
      color: var(--ink);
      font-weight: 700;
      max-width: 150px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .col-num {
      text-align: right !important;
      white-space: nowrap;
    }
    .col-center {
      text-align: center !important;
    }
    .val-actual {
      display: block;
      color: var(--ink);
      font-size: 9.8px;
      font-weight: 700;
      line-height: 1.2;
    }
    .val-plan {
      display: block;
      color: var(--faint);
      font-size: 8.6px;
      line-height: 1.2;
    }
    .rate-pill {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 52px;
      height: 18px;
      padding: 0 5px;
      border-radius: 4px;
      font-size: 10px;
      font-weight: 700;

      &[data-level='high'] {
        background: var(--high-soft);
        color: var(--high);
      }
      &[data-level='met'] {
        background: var(--met-soft);
        color: var(--met);
      }
      &[data-level='short'] {
        background: var(--short-soft);
        color: var(--short);
      }
      &[data-level='far'] {
        background: var(--far);
        color: #ffffff;
      }
    }
  `,
})
export class PerfFocusKpiCardComponent extends LocalizedComponent {
  readonly items = input.required<readonly PerfKpiRow[]>();

  protected readonly countLabel = computed(() =>
    this.i18n.translate('branchPerformance.kpisCount', { count: this.items().length }),
  );

  protected levelOf(pct: number | null) {
    return achievementLevelOf(pct);
  }

  protected formatVal(value: number | null, unit: string): string {
    return formatExactKpiValue(this.i18n.currentLanguage(), value, unit);
  }

  protected formatPct(value: number | null): string {
    return value == null ? NOT_AVAILABLE : `${formatValue(this.i18n.currentLanguage(), value, 1)}%`;
  }
}
