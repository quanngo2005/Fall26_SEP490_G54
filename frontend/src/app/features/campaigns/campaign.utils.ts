import { HttpErrorResponse } from '@angular/common/http';
import { CampaignApprovalIssue, CampaignStatus, CampaignSummary } from '../../core/campaign.models';
import { CampaignCustomer, ContactStatus } from '../../core/campaign-customer.models';
import { I18nService } from '../../core/i18n/i18n.service';

const STATUS_BADGE: Record<CampaignStatus, string> = {
  PLANNED: 'is-warning',
  RUNNING: 'is-info',
  PAUSED: 'is-warning',
  COMPLETED: 'is-muted',
  CANCELLED: 'is-danger',
};

export function statusBadgeClass(status: CampaignStatus): string {
  return STATUS_BADGE[status] ?? 'is-muted';
}

/** Whole percent of a part in a total; 0 when there is nothing. */
export function percentOf(part: number, total: number): number {
  return total > 0 ? Math.round((part * 100) / total) : 0;
}

/** Share of generated works that are completed, or null when nothing was generated yet. */
export function worksProgress(generated: number, completed: number): number | null {
  return generated > 0 ? Math.round((completed * 100) / generated) : null;
}

/** Text made comparable for a search: trimmed, lower case and without Vietnamese accents. */
export function foldText(text: string): string {
  return text.trim().toLowerCase().replace(/đ/g, 'd').normalize('NFD').replace(/\p{M}/gu, '');
}

const DAY_MS = 86_400_000;

/** Whole days from one YYYY-MM-DD to another; negative when the second is earlier. */
export function daysBetween(from: string, to: string): number {
  return (Date.parse(to) - Date.parse(from)) / DAY_MS;
}

export type CampaignPeriod = '' | 'month' | 'quarter' | 'year' | 'custom';

/** First and last day of this month, quarter or year; empty when the preset sets no range. */
export function periodRange(period: CampaignPeriod, today: string): { from: string; to: string } {
  const months = { month: 1, quarter: 3, year: 12 }[period as 'month' | 'quarter' | 'year'];
  if (!months || !today) return { from: '', to: '' };
  const [year, month] = today.split('-').map(Number);
  const first = Math.floor((month - 1) / months) * months;
  const iso = (date: number) => new Date(date).toISOString().slice(0, 10);
  return { from: iso(Date.UTC(year, first, 1)), to: iso(Date.UTC(year, first + months, 0)) };
}

const UNIT_KEYS = { TK: 'account', KH: 'customer', thẻ: 'card', HĐ: 'contract' } as const;

/** A KPI unit in words; VND reads as tỷ đồng (or triệu đồng). */
export function kpiUnit(i18n: I18nService, unit: string | null, billions = true): string {
  const labels = i18n.localization.campaign.units;
  if (unit === 'VND') return billions ? labels.billion : labels.million;
  const key = UNIT_KEYS[unit as keyof typeof UNIT_KEYS];
  return key ? labels[key] : (unit ?? '');
}

/** KPI values as "36/60" and their unit in words, skipping missing ones; money is scaled by the largest value. */
export function kpiFigures(
  i18n: I18nService,
  unit: string | null,
  ...values: (number | null)[]
): { value: string; unit: string } {
  const known = values.filter((value) => value !== null);
  const billions = Math.max(...known) >= 1e9;
  const factor = unit !== 'VND' ? 1 : billions ? 1e9 : 1e6;
  return {
    value: known.map((v) => i18n.formatNumber(Math.round((v / factor) * 100) / 100)).join('/'),
    unit: kpiUnit(i18n, unit, billions),
  };
}

/** "120/200 khách", or "24/40 việc" for a campaign without customers. */
export function handledText(i18n: I18nService, campaign: CampaignSummary): string {
  const text = i18n.localization.campaign;
  return campaign.customerTotal > 0
    ? `${campaign.customerHandled}/${campaign.customerTotal} ${text.customersUnit}`
    : `${campaign.completedWorksCount}/${campaign.generatedWorksCount} ${text.worksUnit}`;
}

/** Kinds of blocking (or warning) issues, not people: the same number the list shows. */
export function issueCount(issues: CampaignApprovalIssue[], blocking: boolean): number {
  return new Set(issues.filter((i) => i.isBlocking === blocking).map((i) => i.code)).size;
}

/** The API's own (localized) message for a failed call, when it sent one. */
export function serverMessage(error: unknown): string | null {
  const body = error instanceof HttpErrorResponse ? error.error : null;
  const message = body && typeof body === 'object' ? (body as { message?: unknown }).message : null;
  return typeof message === 'string' && message.trim() ? message : null;
}

const CONTACT_BADGE: Record<ContactStatus, string> = {
  NOT_CONTACTED: 'is-muted',
  CALLED: 'is-info',
  APPOINTMENT_SET: 'is-warning',
  MET: '',
  CLOSED: 'is-final',
  LOST: 'is-final is-lost',
};

export function contactBadgeClass(status: ContactStatus): string {
  return CONTACT_BADGE[status] ?? 'is-muted';
}

/** What happened with the customer, in one line of the current language. */
export function contactResultText(i18n: I18nService, customer: CampaignCustomer): string {
  const { result, lostReason } = i18n.localization.campaignCustomers;
  const at = (value: string | null) => i18n.formatDate(value, 'DD/MM/YYYY HH:mm');
  switch (customer.contactStatus) {
    case 'NOT_CONTACTED':
      return result.notContacted;
    case 'CALLED':
      return customer.callAnswered
        ? result.answered
        : fillTemplate(result.missed, { count: customer.missedCallCount });
    case 'APPOINTMENT_SET':
      return fillTemplate(result.appointment, { time: at(customer.appointmentAt) });
    case 'MET':
      return fillTemplate(result.met, { time: at(customer.metAt) });
    case 'CLOSED':
      return fillTemplate(result.closed, { product: customer.closedWorkTypeName ?? '' });
    case 'LOST': {
      const reason = customer.lostReason ? lostReason[customer.lostReason] : '';
      return fillTemplate(customer.lostNote ? result.lostWithNote : result.lost, {
        reason,
        note: customer.lostNote ?? '',
      });
    }
  }
}

/** The API's machine-readable `errorCode` for a failed call, when it sent one. */
export function apiErrorCode(error: unknown): string | null {
  const body = error instanceof HttpErrorResponse ? error.error : null;
  const code =
    body && typeof body === 'object' ? (body as { errorCode?: unknown }).errorCode : null;
  return typeof code === 'string' && code ? code : null;
}

/** Fills `{name}` placeholders of a localized template. */
export function fillTemplate(template: string, values: Record<string, string | number>): string {
  return template.replace(/\{(\w+)\}/g, (match, key: string) =>
    key in values ? String(values[key]) : match,
  );
}
