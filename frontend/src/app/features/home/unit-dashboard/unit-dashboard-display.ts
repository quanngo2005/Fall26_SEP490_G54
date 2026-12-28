import { Directive, inject } from '@angular/core';
import {
  UnitCell,
  UnitDashboard,
  UnitImportSource,
  UnitKpi,
  UnitPeriod,
} from '../../../core/unit-dashboard.models';
import { isVolumeKpi, SalesDashboardDisplay } from '../sales-dashboard/sales-dashboard-display';
import { UnitDashboardState } from './unit-dashboard-state';

const MILLION = 1_000_000;
const BILLION = 1_000_000_000;

/** A volume or a balance is read against a plan; every other KPI against a threshold. */
export function isPlanKpi(kpi: UnitKpi): boolean {
  return isVolumeKpi(kpi) || kpi.aggregationType === 'BALANCE';
}

type Measure = UnitKpi | UnitCell;

/** Wording shared by the blocks of the unit dashboard; statuses and units read the same as on the sales dashboard. */
@Directive()
export abstract class UnitDashboardDisplay extends SalesDashboardDisplay {
  protected readonly state = inject(UnitDashboardState);
  protected readonly isPlanKpi = isPlanKpi;

  protected unitMessage(key: string, params: Record<string, string | number>): string {
    return this.i18n.translate(`unitDashboard.${key}`, params);
  }

  /** Large VND amounts read in million / billion; `exactAmount` keeps every digit where one is needed. */
  protected override amount(value: number | null, unit: string): string {
    const size = Math.abs(value ?? 0);
    if (value === null || !/^VN[DĐ]$/i.test(unit.trim()) || size < MILLION) {
      return super.amount(value, unit);
    }
    // 999.999 million would round to "1.000 million", so the switch happens on the rounded figure.
    const millions = Math.round(size / 10_000) / 100;
    return millions >= 1000
      ? `${this.number(value / BILLION)} ${this.localization.common.billion}`
      : `${this.number(value / MILLION)} ${this.localization.targetShared.allocationCell.unitMillion}`;
  }

  protected exactAmount(value: number | null, unit: string): string {
    return value !== null && /^VN[DĐ]$/i.test(unit.trim())
      ? `${this.number(value)} ${unit}`
      : this.amount(value, unit);
  }

  protected periodName(period: Pick<UnitPeriod, 'type' | 'startDate'>): string {
    const month = Number(period.startDate.slice(5, 7));
    const index = {
      MONTH: period.startDate.slice(5, 7),
      QUARTER: Math.ceil(month / 3),
      HALF_YEAR: month > 6 ? 2 : 1,
      YEAR: '',
    }[period.type];
    return this.unitMessage(`period.${period.type}`, { index, year: period.startDate.slice(0, 4) });
  }

  protected targetText(kpi: UnitKpi, target: number | null): string {
    if (target === null) return '—';
    return (isPlanKpi(kpi) ? '' : this.thresholdSign(kpi)) + this.amount(target, kpi.unit);
  }

  /** The figure that explains the status: pace against the expectation, otherwise the reading itself. */
  protected mainFigure(kpi: UnitKpi, measure: Measure): string {
    return measure.adherenceRate === null
      ? this.amount(measure.actual, kpi.unit)
      : this.message('adherenceShort', { rate: this.percent(measure.adherenceRate) });
  }

  protected sourceDate(data: UnitDashboard, source: UnitImportSource): string {
    const date = data.sources.find((item) => item.source === source)?.completeThrough ?? null;
    return date === null ? this.localization.salesDashboard.unconfirmed : this.date(date);
  }

  protected riskWord(data: UnitDashboard): string {
    return data.period.isEnded
      ? this.localization.unitDashboard.riskEnded
      : this.localization.unitDashboard.risk;
  }
}
