import { formatCompactNumber } from './number-format.util';

describe('formatCompactNumber', () => {
  it('converts millions and drops thousands and below in Vietnamese', () => {
    expect(formatCompactNumber(1_000_000)).toBe('1 triệu');
    expect(formatCompactNumber(14_215_125)).toBe('14 triệu');
    expect(formatCompactNumber(216_214_521)).toBe('216 triệu');
    expect(formatCompactNumber(-14_215_125)).toBe('-14 triệu');
  });

  it('converts billions with remaining millions and drops thousands and below in Vietnamese', () => {
    expect(formatCompactNumber(1_000_000_000)).toBe('1 tỷ');
    expect(formatCompactNumber(12_561_256_125)).toBe('12 tỷ 561 triệu');
    expect(formatCompactNumber(2_500_000_000)).toBe('2 tỷ 500 triệu');
    expect(formatCompactNumber(-12_561_256_125)).toBe('-12 tỷ 561 triệu');
  });

  it('converts millions and billions in English', () => {
    expect(formatCompactNumber(14_215_125, { language: 'en' })).toBe('14M');
    expect(formatCompactNumber(1_000_000_000, { language: 'en' })).toBe('1B');
    expect(formatCompactNumber(12_561_256_125, { language: 'en' })).toBe('12B 561M');
  });

  it('formats values below 1 million with thousand separators', () => {
    expect(formatCompactNumber(500_000)).toBe('500.000');
    expect(formatCompactNumber(500_000, { language: 'en' })).toBe('500,000');
    expect(formatCompactNumber(42)).toBe('42');
  });

  it('respects exact mode, unit suffix, and empty fallback', () => {
    expect(formatCompactNumber(14_215_125, { exact: true })).toBe('14.215.125');
    expect(formatCompactNumber(14_215_125, { unit: 'VND' })).toBe('14 triệu VND');
    expect(formatCompactNumber(12_561_256_125, { unit: 'VND' })).toBe('12 tỷ 561 triệu VND');
    expect(formatCompactNumber(null)).toBe('—');
    expect(formatCompactNumber(undefined, { emptyFallback: '0' })).toBe('0');
  });
});
