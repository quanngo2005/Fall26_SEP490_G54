import { HttpErrorResponse } from '@angular/common/http';
import { Directive } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { SalesKpi, SalesKpiStatus } from '../../../core/sales-dashboard.models';
import { StatusBadgeTone } from '../../../shared/ui/status-badge.component';

export const salesStatusTone: Record<SalesKpiStatus, StatusBadgeTone> = {
  MET: 'success',
  ON_TRACK: 'info',
  SLOW: 'warning',
  AT_RISK: 'danger',
  NOT_MET: 'danger',
  NOT_STARTED: 'neutral',
  UNCLASSIFIED: 'neutral',
  NO_DATA: 'neutral',
  NO_TARGET: 'neutral',
};

/** Only volume KPIs are measured as a percentage against the time-based expectation. */
export function isVolumeKpi(kpi: Pick<SalesKpi, 'aggregationType' | 'direction'>): boolean {
  return kpi.aggregationType === 'SUM' && kpi.direction === 'HIGHER_BETTER';
}

export function needsAttention(status: SalesKpiStatus): boolean {
  return status === 'AT_RISK' || status === 'SLOW' || status === 'NOT_MET';
}

export function traceId(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  const body: unknown = error.error;
  if (
    typeof body === 'object' &&
    body !== null &&
    'traceId' in body &&
    typeof body.traceId === 'string'
  ) {
    return body.traceId;
  }
  return error.headers.get('X-Trace-Id');
}

const numberFormatter = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });
const decimalFormatter = new Intl.NumberFormat('vi-VN', {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

@Directive()
export abstract class SalesDashboardDisplay extends LocalizedComponent {
  protected readonly statusTone = salesStatusTone;
  protected readonly isVolumeKpi = isVolumeKpi;

  /** Non-volume KPIs are read against their threshold: at least (≥) or at most (≤) the target. */
  protected thresholdSign(kpi: Pick<SalesKpi, 'aggregationType' | 'direction'>): string {
    if (isVolumeKpi(kpi)) return '';
    return kpi.direction === 'LOWER_BETTER' ? '≤ ' : '≥ ';
  }

  /** "12/2026" from an ISO month start, instead of the technical period code "2026-12". */
  protected monthNumber(startDate: string): string {
    return `${startDate.slice(5, 7)}/${startDate.slice(0, 4)}`;
  }

  protected monthLabel(startDate: string): string {
    return this.message('monthLabel', { month: this.monthNumber(startDate) });
  }

  /** Whole calendar days from the planned end date to the system date. */
  protected overdueDays(plannedEndDate: string, systemDate: string): number {
    return Math.round((Date.parse(systemDate) - Date.parse(plannedEndDate)) / 86_400_000);
  }

  protected gapValue(gap: number, unit: string): string {
    return unit.trim() === '%'
      ? this.message('percentPoints', { value: this.number(gap) })
      : this.amount(gap, unit);
  }

  /** Whether the month's figures are final: the evaluation month itself is not the same as a closed period. */
  protected closingLabel(isClosed: boolean): string {
    return isClosed
      ? this.localization.salesDashboard.periodClosed
      : this.localization.salesDashboard.periodOpen;
  }

  protected date(value: string | null): string {
    return value === null ? '—' : this.i18n.formatDate(value);
  }

  protected number(value: number | null): string {
    return value === null ? '—' : numberFormatter.format(value).replace('-', '−');
  }

  protected decimal(value: number): string {
    return decimalFormatter.format(value).replace('-', '−');
  }

  protected percent(value: number | null): string {
    return value === null ? '—' : `${this.decimal(value)}%`;
  }

  protected amount(value: number | null, unit: string): string {
    if (value === null) return '—';
    const normalizedUnit = unit.trim().toUpperCase();
    if (normalizedUnit === '%') return this.percent(value);
    if (normalizedUnit === 'VND' || normalizedUnit === 'VNĐ') {
      const formatted = this.i18n.formatBillion(Math.round(value)).replace('-', '−');
      return formatted.endsWith(this.localization.common.billion)
        ? formatted
        : `${formatted} ${unit}`;
    }
    return [this.number(value), unit].filter(Boolean).join(' ');
  }

  /** Distance to the threshold from the API, worded by the KPI's direction; % KPIs read in percentage points. */
  protected gapText(kpi: Pick<SalesKpi, 'gap' | 'unit' | 'direction'>): string {
    if (kpi.gap === null) return '—';
    if (kpi.gap === 0) return this.localization.salesDashboard.gapMet;
    const value = this.gapValue(kpi.gap, kpi.unit);
    const key =
      kpi.direction === 'LOWER_BETTER'
        ? 'gapOver'
        : kpi.direction === 'ON_TARGET'
          ? 'gapOff'
          : 'gapShort';
    return this.message(key, { value });
  }

  protected message(key: string, params: Record<string, string | number>): string {
    return this.i18n.translate(`salesDashboard.${key}`, params);
  }
}
