import { CampaignStatus, CampaignSummary } from '../../core/campaign.models';

/**
 * Display helpers shared by the performance dashboards (SCR-PRF-02 / SCR-PRF-03).
 * Formats values returned by the API without fabricating numbers; respects Personal design.md
 * exact-digit VND rules, 4 achievement levels, 5 ranking tiers, and campaign progress color rules.
 */
export const NOT_AVAILABLE = '—';

export type Tone = 'up' | 'down' | 'flat';
export type AchievementLevel = 'high' | 'met' | 'short' | 'far';
export type CampaignProgressTone = 'running' | 'muted' | 'good' | 'mid' | 'low' | 'critical';

/** Visual only: how far an achievement track extends past its 100 % marker. */
export const TRACK_HEADROOM = 1.15;

export interface TierStyleMeta {
  readonly code: 'A1' | 'A2' | 'A3' | 'B' | 'C';
  readonly fg: string;
  readonly bg: string;
  readonly border: string;
  readonly slice: string;
}

export const TIER_ORDER: readonly ('A1' | 'A2' | 'A3' | 'B' | 'C')[] = ['A1', 'A2', 'A3', 'B', 'C'];

export const TIER_META: Readonly<Record<'A1' | 'A2' | 'A3' | 'B' | 'C', TierStyleMeta>> = {
  A1: { code: 'A1', fg: '#6d28d9', bg: '#efe9fd', border: '#d8c4fb', slice: '#6d28d9' },
  A2: { code: 'A2', fg: '#065f46', bg: '#d1fae5', border: '#6ee7b7', slice: '#065f46' },
  A3: { code: 'A3', fg: '#059669', bg: '#ecfdf5', border: '#a7f3d0', slice: '#059669' },
  B: { code: 'B', fg: '#2563eb', bg: '#eff6ff', border: '#bfdbfe', slice: '#2563eb' },
  C: { code: 'C', fg: '#cf3341', bg: '#fff1f2', border: '#fecdd3', slice: '#cf3341' },
};

export function tierMetaOf(tierCode: string | null | undefined): TierStyleMeta | null {
  if (!tierCode) return null;
  const upper = tierCode.trim().toUpperCase();
  if (upper === 'A1' || upper === 'A2' || upper === 'A3' || upper === 'B' || upper === 'C') {
    return TIER_META[upper];
  }
  return null;
}

/** A number in the current locale with a fixed number of decimals; null shows as "—". */
export function formatValue(
  locale: string,
  value: number | null | undefined,
  decimals = 1,
): string {
  if (value == null || !Number.isFinite(value)) return NOT_AVAILABLE;
  return new Intl.NumberFormat(locale === 'vi' ? 'vi-VN' : 'en-US', {
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  }).format(value);
}

/** A change with an explicit sign ("+2,0", "−0,4"); null shows as "—". Uses true Unicode minus U+2212. */
export function formatSigned(
  locale: string,
  value: number | null | undefined,
  decimals = 1,
): string {
  if (value == null || !Number.isFinite(value)) return NOT_AVAILABLE;
  const text = formatValue(locale, Math.abs(value), decimals);
  if (value > 0) return `+${text}`;
  return value < 0 ? `−${text}` : text;
}

/** Detects whether a KPI unit represents VND currency (stored as raw VND or marked with đ/VND). */
export function isVndUnit(unit: string | null | undefined): boolean {
  if (!unit) return false;
  const u = unit.trim().toLowerCase();
  return u === 'vnd' || u === 'vnđ' || u === 'đ' || u === 'đồng' || u === 'dong';
}

/**
 * Exact KPI value formatter per Personal design.md §1.3:
 * - Never rounds or abbreviates VND to tỷ/triệu; displays every digit with thousand separators + ` đ`.
 * - Percentages show 1 decimal with `%`.
 * - Score/5 units show 2 decimals.
 * - Counts show integer digits (or up to 1 decimal if fractional) + unit.
 */
export function formatExactKpiValue(
  locale: string,
  value: number | null | undefined,
  unit: string | null | undefined,
): string {
  if (value == null || !Number.isFinite(value)) return NOT_AVAILABLE;
  const intlLocale = locale === 'vi' ? 'vi-VN' : 'en-US';
  const trimmedUnit = (unit ?? '').trim();

  if (isVndUnit(trimmedUnit)) {
    const isInt = Math.abs(value - Math.round(value)) < 1e-6;
    const formatted = new Intl.NumberFormat(intlLocale, {
      minimumFractionDigits: 0,
      maximumFractionDigits: isInt ? 0 : 2,
    }).format(value);
    return `${formatted} đ`;
  }

  if (trimmedUnit === '%') {
    return `${formatValue(locale, value, 1)}%`;
  }

  if (/điểm|diem|score|\//i.test(trimmedUnit)) {
    const suffix = trimmedUnit === 'điểm/5' || trimmedUnit === 'điểm' ? 'đ' : trimmedUnit;
    return `${formatValue(locale, value, 2)} ${suffix}`;
  }

  const isInt = Math.abs(value - Math.round(value)) < 1e-6;
  const formatted = new Intl.NumberFormat(intlLocale, {
    minimumFractionDigits: 0,
    maximumFractionDigits: isInt ? 0 : 2,
  }).format(value);
  return trimmedUnit ? `${formatted} ${trimmedUnit}` : formatted;
}

/** Classifies KPI achievement percentage into the 4 standard levels from Personal design.md §4.2. */
export function achievementLevelOf(percent: number | null | undefined): AchievementLevel | null {
  if (percent == null || !Number.isFinite(percent)) return null;
  if (percent >= 115) return 'high';
  if (percent >= 100) return 'met';
  if (percent >= 80) return 'short';
  return 'far';
}

/** Conversion rate of a campaign: closed / handled * 100, null when no customers have been handled. */
export function campaignConversionRate(
  campaign: Pick<CampaignSummary, 'customerClosed' | 'customerHandled'>,
): number | null {
  if (!campaign.customerHandled || campaign.customerHandled <= 0) return null;
  return (campaign.customerClosed / campaign.customerHandled) * 100;
}

/**
 * Campaign progress bar tone per Personal design.md §4.2:
 * - RUNNING (not yet past endDate): neutral blue `#2563eb` (no good/bad judgment mid-flight).
 * - PAUSED / CANCELLED / PLANNED: neutral slate `#94a3b8`.
 * - COMPLETED or past endDate: 4 thresholds (<60% red, 60-79% orange, 80-89% blue, >=90% green).
 */
export function campaignProgressToneOf(
  campaign: Pick<CampaignSummary, 'status' | 'progressPercent' | 'endDate'>,
  todayIso: string,
): CampaignProgressTone {
  if (
    campaign.status === 'PAUSED' ||
    campaign.status === 'CANCELLED' ||
    campaign.status === 'PLANNED'
  ) {
    return 'muted';
  }
  const isDue = Boolean(campaign.endDate && todayIso && campaign.endDate <= todayIso);
  if (campaign.status === 'RUNNING' && !isDue) {
    return 'running';
  }
  const pct = campaign.progressPercent ?? 0;
  if (pct >= 90) return 'good';
  if (pct >= 80) return 'mid';
  if (pct >= 60) return 'low';
  return 'critical';
}

export function campaignStatusKey(status: CampaignStatus): string {
  switch (status) {
    case 'RUNNING':
      return 'statusRunning';
    case 'COMPLETED':
      return 'statusCompleted';
    case 'PLANNED':
      return 'statusPlanned';
    case 'PAUSED':
      return 'statusPaused';
    case 'CANCELLED':
      return 'statusCancelled';
  }
}

export function toneOf(value: number | null | undefined): Tone | null {
  if (value == null) return null;
  if (value > 0) return 'up';
  return value < 0 ? 'down' : 'flat';
}

/** Width in percent of `value` on a 0..`max` track, clamped to 0..100. */
export function barWidth(value: number | null | undefined, max: number): number {
  if (value == null || max <= 0) return 0;
  return Math.min(100, Math.max(0, (value / max) * 100));
}

/** Two-letter initials of a person's name (last two words). */
export function initials(name: string): string {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(-2)
    .map((part) => part[0])
    .join('')
    .toUpperCase();
}

/** Formats an ISO date (YYYY-MM-DD) to dd/MM/yyyy or dd/MM/yy. */
export function formatShortDate(iso: string | null | undefined, shortYear = false): string {
  if (!iso) return NOT_AVAILABLE;
  const parts = iso.slice(0, 10).split('-');
  if (parts.length !== 3) return iso;
  const [y, m, d] = parts;
  return shortYear ? `${d}/${m}/${y.slice(-2)}` : `${d}/${m}/${y}`;
}
