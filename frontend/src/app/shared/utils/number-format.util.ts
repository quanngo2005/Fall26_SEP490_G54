export interface CompactNumberFormatOptions {
  language?: 'vi' | 'en';
  unit?: string;
  exact?: boolean;
  maxDecimals?: number;
  emptyFallback?: string;
}

const BILLION = 1_000_000_000;
const MILLION = 1_000_000;

/**
 * Formats a numeric value for compact UI display:
 * - Values >= 1,000,000,000 are split into billions and millions (dropping thousands and below),
 *   e.g. 12_561_256_125 -> "12 tỷ 561 triệu", 1_000_000_000 -> "1 tỷ".
 * - Values >= 1,000,000 and < 1,000,000,000 are truncated to millions (dropping thousands and below),
 *   e.g. 14_215_125 -> "14 triệu", 216_214_521 -> "216 triệu".
 * - Values < 1,000,000 or when `exact: true` are formatted with locale thousand separators.
 */
export function formatCompactNumber(
  value: number | string | null | undefined,
  options: CompactNumberFormatOptions = {},
): string {
  const { language = 'vi', unit, exact = false, maxDecimals = 2, emptyFallback = '—' } = options;

  if (value === null || value === undefined || value === '') {
    return emptyFallback;
  }

  const numericValue =
    typeof value === 'number' ? value : Number(String(value).replace(/,/g, '').trim());

  if (!Number.isFinite(numericValue)) {
    return String(value);
  }

  const locale = language === 'en' ? 'en-US' : 'vi-VN';
  const sign = numericValue < 0 ? '-' : '';
  const abs = Math.abs(numericValue);

  let formatted: string;

  if (!exact && abs >= BILLION) {
    const billions = Math.floor(abs / BILLION);
    const millions = Math.floor((abs % BILLION) / MILLION);
    const billionText = new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }).format(
      billions,
    );
    if (millions > 0) {
      formatted =
        language === 'en'
          ? `${sign}${billionText}B ${millions}M`
          : `${sign}${billionText} tỷ ${millions} triệu`;
    } else {
      formatted = language === 'en' ? `${sign}${billionText}B` : `${sign}${billionText} tỷ`;
    }
  } else if (!exact && abs >= MILLION) {
    const millions = Math.floor(abs / MILLION);
    formatted = language === 'en' ? `${sign}${millions}M` : `${sign}${millions} triệu`;
  } else {
    formatted = new Intl.NumberFormat(locale, {
      minimumFractionDigits: 0,
      maximumFractionDigits: maxDecimals,
    }).format(numericValue);
  }

  const trimmedUnit = unit?.trim();
  return trimmedUnit ? `${formatted} ${trimmedUnit}` : formatted;
}
