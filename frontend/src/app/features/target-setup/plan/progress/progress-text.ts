import { Directive } from '@angular/core';
import { LocalizedComponent } from '../../../../core/i18n/localized.component';
import { PlanKpi } from '../../../../core/target-plan.models';
import { percentText, toShown, unitName } from '../plan-number';
import { Forecast, isOver, Scope } from './plan-forecast';

const MINUS = '−';

export interface Trend {
  readonly text: string;
  /** Null without a change. */
  readonly good: boolean | null;
}

/** Numbers and names as every block of the progress view writes them (money in triệu đồng). */
@Directive()
export abstract class ProgressText extends LocalizedComponent {
  protected get text() {
    return this.localization.targetPlan.progress;
  }

  protected num(value: number | null, unit: string): string {
    return value === null ? '—' : toShown(value, unit, 'trieu');
  }

  protected signed(value: number | null, unit: string): string {
    if (value === null) {
      return '—';
    }
    const shown = toShown(Math.abs(value), unit, 'trieu');
    return value === 0 ? shown : `${value > 0 ? '+' : MINUS}${shown}`;
  }

  protected percent(value: number | null): string {
    // never rounded up to 100% while something is still missing
    return percentText(value === null ? null : Math.floor(value * 10 + 1e-6) / 10);
  }

  /** "▲ 1,2%": the speed against the 3 months before, good or bad in the direction of the KPI. */
  protected trend(change: number | null, kpi: Pick<PlanKpi, 'direction'>): Trend | null {
    if (change === null) {
      return null;
    }
    const size = Math.round(Math.abs(change) * 10) / 10;
    if (size === 0) {
      return { text: percentText(0), good: null };
    }
    const up = change > 0;
    return {
      text: `${up ? '▲' : '▼'} ${percentText(size)}`,
      good: kpi.direction === 'ON_TARGET' ? null : up === (kpi.direction === 'HIGHER_BETTER'),
    };
  }

  protected unitOf(kpi: Pick<PlanKpi, 'unit'>): string {
    return unitName(kpi.unit, 'trieu', this.localization.targetPlan);
  }

  /** A name that fits under a column: the known short name, or the code without its prefix. */
  protected shortName(kpi: Pick<PlanKpi, 'code'>): string {
    const names: Partial<Record<string, string>> = this.text.shortNames;
    return names[kpi.code] ?? kpi.code.replace(/^KPI_/, '').replace(/_/g, ' ');
  }

  protected scopeLabel(scope: Scope): string {
    return scope === 0 ? this.text.wholeYear : this.text.quarter.replace('{n}', `${scope}`);
  }

  /** "Dự báo cuối năm" while the period runs, "Kết quả cả năm" once it is over. */
  protected outcome(scope: Scope, forecast: Forecast): string {
    const over = isOver(forecast);
    const label =
      scope === 0
        ? over
          ? this.text.resultYear
          : this.text.forecastYear
        : over
          ? this.text.resultQuarter
          : this.text.forecastQuarter;
    return label.replace('{n}', `${scope}`);
  }
}
