import { leftOf, settled } from './rounding';

describe('numbers typed as they are shown', () => {
  const million = 1e6;

  it('add up when only the rounding on screen is between them', () => {
    // 27.285,71 and 30.285,71 triệu are shown as 27.286 and 30.286: 1.000 moves from one to the other
    const from = [27_285.714_2857 * million, 30_285.714_2857 * million];
    expect(leftOf(from, [26_286 * million, 31_286 * million], 'VND')).toBe(0);
    expect(leftOf(from, [26_286 * million, 31_290 * million], 'VND')).toBeLessThan(-3 * million);
    expect(leftOf(from, [26_286 * million, 31_280 * million], 'VND')).toBeGreaterThan(5 * million);
  });

  it('count every unit of what is counted', () => {
    expect(leftOf([8, 8], [6, 9], 'KH')).toBe(1);
    expect(leftOf([8, 8], [6, 10], 'KH')).toBe(0);
  });

  it('are saved with the rest on the largest part, to the decimals of the server', () => {
    const whole = 57_571_428_571.4286;
    const parts = settled(whole, [26_286 * million, 31_286 * million]);
    expect(parts[0]).toBe(26_286 * million);
    expect(parts[1]).toBeCloseTo(31_285_428_571.4286, 4);
    expect(Math.round((parts[0] + parts[1]) * 1e4)).toBe(Math.round(whole * 1e4));
    expect(settled(5, [2, 3])).toEqual([2, 3]);
    expect(settled(0, [])).toEqual([]);
  });
});
