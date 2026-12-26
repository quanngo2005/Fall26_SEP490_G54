import { RankingTierCode } from '../../core/evaluation.models';

/** Best tier first; a calibration step is one position in this list (EVALUATION_LIFECYCLE_CONTRACT §3). */
export const TIER_ORDER: readonly RankingTierCode[] = ['A1', 'A2', 'A3', 'B', 'C'];

function tierIndex(tier: string | null | undefined): number {
  return tier ? TIER_ORDER.indexOf(tier as RankingTierCode) : -1;
}

/**
 * Tiers a calibration may pick: at most one step from the system tier and never above the cap.
 * No system tier means nothing can be picked.
 */
export function allowedCalibrationTiers(
  systemTier: string | null | undefined,
  tierCap: string | null | undefined,
): RankingTierCode[] {
  const system = tierIndex(systemTier);
  if (system < 0) return [];
  const cap = tierIndex(tierCap);
  return TIER_ORDER.filter(
    (_, index) => Math.abs(index - system) <= 1 && (cap < 0 || index >= cap),
  );
}

/** Official rank ascending; a row without a rank goes last. */
export function compareOfficialRank(a: number | null, b: number | null): number {
  if (a === b) return 0;
  if (a === null) return 1;
  if (b === null) return -1;
  return a - b;
}

/** Score ascending or descending; a row without a score goes last in both directions. */
export function compareNullableScore(
  a: number | null,
  b: number | null,
  direction: 1 | -1,
): number {
  if (a === b) return 0;
  if (a === null) return 1;
  if (b === null) return -1;
  return (a - b) * direction;
}

export type PenaltySourceKind = 'EVENT' | 'PARAM' | 'DEFAULT' | 'LEGACY';

/** `PARAM:riskPenaltyLow@...` and `DEFAULT:riskPenaltyLow` keep their kind; anything unknown is null. */
export function penaltySourceKind(source: string | null | undefined): PenaltySourceKind | null {
  const kind = source?.split(':')[0];
  return kind === 'EVENT' || kind === 'PARAM' || kind === 'DEFAULT' || kind === 'LEGACY'
    ? kind
    : null;
}

/**
 * `dd/MM/yyyy HH:mm` of an ISO 8601 time as written, so `2027-02-12T17:00:00+07:00` reads 17:00 whatever the browser's
 * time zone; anything else is returned as given.
 */
export function formatOffsetDateTime(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(iso);
  return match ? `${match[3]}/${match[2]}/${match[1]} ${match[4]}:${match[5]}` : iso;
}

/** The server's message of a refused calibration (422 `CALIBRATION_NOT_ALLOWED`), shown as sent; null otherwise. */
export function calibrationRefusal(error: {
  error?: { errorCode?: string; message?: string } | null;
}): string | null {
  return error.error?.errorCode === 'CALIBRATION_NOT_ALLOWED' && error.error.message
    ? error.error.message
    : null;
}
