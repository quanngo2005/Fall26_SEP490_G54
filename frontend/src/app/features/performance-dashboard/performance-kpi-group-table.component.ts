import { Component, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { DepartmentGroupKpi, DepartmentKpiGroup } from '../../core/department.models';
import { formatCompactNumber } from '../../shared/utils/number-format.util';
import { formatSigned, formatValue, NOT_AVAILABLE, toneOf } from './performance-display';

/**
 * "KPI theo nhóm đánh giá": KPIs under the root groups of the evaluation profiles, with the weight of each group per
 * job position. Group names, weights, KPIs and units all come from the API.
 */
@Component({
  selector: 'app-perf-kpi-group-table',
  templateUrl: './performance-kpi-group-table.component.html',
  styleUrls: ['./performance-card.scss', './performance-kpi-group-table.component.scss'],
})
export class PerfKpiGroupTableComponent extends LocalizedComponent {
  readonly groups = input.required<DepartmentKpiGroup[]>();
  /** `comparePeriod.name`; null hides the ± column. */
  readonly compareName = input<string | null>(null);
  /** The branch performance screen shows the campaign part of each actual. */
  readonly showCampaign = input(false);

  protected value(value: number | null, unit: string, decimals = 1): string {
    if (value == null) return NOT_AVAILABLE;
    const language = this.i18n.currentLanguage() === 'en' ? 'en' : 'vi';
    return formatCompactNumber(value, { language, unit, maxDecimals: decimals });
  }

  protected target(kpi: DepartmentGroupKpi): string {
    const text = this.value(kpi.targetValue, kpi.unit);
    return kpi.direction === 'LOWER_BETTER' ? `≤ ${text}` : text;
  }

  protected percent(value: number | null): string {
    return value == null
      ? formatValue(this.i18n.currentLanguage(), value)
      : `${formatValue(this.i18n.currentLanguage(), value, 0)}%`;
  }

  protected rateNote(kpi: DepartmentGroupKpi): string {
    const dict = this.localization.evaluations.dashboard;
    if (kpi.achievementPercent === null) return NOT_AVAILABLE;
    if (kpi.achievementPercent === 100) return dict.rateMet;
    const gap = Math.abs((kpi.actualValue ?? 0) - kpi.targetValue);
    const value = this.value(gap, kpi.unit);
    return kpi.achievementPercent < 100
      ? this.i18n.translate('evaluations.dashboard.rateBelow', { value })
      : this.i18n.translate('evaluations.dashboard.rateAbove', { value });
  }

  protected change(kpi: DepartmentGroupKpi): string {
    return formatSigned(this.i18n.currentLanguage(), kpi.achievementChange, 0);
  }

  protected tone(kpi: DepartmentGroupKpi): string {
    return toneOf(kpi.achievementChange) ?? '';
  }

  protected weights(group: DepartmentKpiGroup): string {
    return group.weights
      .map(
        (w) =>
          `${w.jobPositionTitle} ${formatValue(this.i18n.currentLanguage(), w.weightPercent, 0)}%`,
      )
      .join(' · ');
  }
}
