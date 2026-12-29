import {
  evaluate,
  fromInput,
  isFormula,
  maxExceeded,
  MONEY_UNITS,
  percentText,
  periodName,
  toInput,
  toShown,
  unitName,
  wholeNumber,
} from './plan-number';

describe('plan-number', () => {
  it('types money in the chosen unit and stores VND', () => {
    expect(toInput(2_681_855_000_000, 'VND', 'trieu')).toBe('2.681.855');
    expect(fromInput('2.681.855', 'VND', 'trieu')).toBe(2_681_855_000_000);
    expect(fromInput('2,5', 'VND', 'ty')).toBe(2_500_000_000);
    expect(fromInput('4,6', 'điểm', 'trieu')).toBe(4.6);
    expect(fromInput('4.6', 'điểm/5', 'trieu')).toBe(4.6);
    expect(fromInput('97.25', '%', 'trieu')).toBe(97.25);
    expect(fromInput('1.5', 'VND', 'ty')).toBe(1_500_000_000);
    expect(fromInput('1.5', 'VND', 'trieu')).toBeUndefined();
    expect(fromInput('1.5', 'TK', 'trieu')).toBeUndefined();
    expect(fromInput('4,6', 'TK', 'trieu')).toBeUndefined();
    expect([wholeNumber(116.6, 'TK'), wholeNumber(4.65, 'điểm/5')]).toEqual([117, 4.65]);
    expect(fromInput('1.000', 'TK', 'trieu')).toBe(1000);
    expect(fromInput('1.0000', 'TK', 'trieu')).toBe(10_000);
    expect(fromInput('', 'VND', 'trieu')).toBeNull();
    expect(fromInput('-1', 'VND', 'trieu')).toBeUndefined();
    expect(fromInput('abc', 'VND', 'trieu')).toBeUndefined();
  });

  it('shows rounded numbers and keeps the full number for typing', () => {
    expect(toShown(2_681_855_600_000, 'VND', 'trieu')).toBe('2.681.856');
    expect(toInput(2_681_855_600_001, 'VND', 'trieu')).toBe('2.681.855,600001');
    expect(toShown(2_681_855_600_000, 'VND', 'ty')).toBe('2.681,86');
    expect(toShown(92.24, '%', 'trieu')).toBe('92,2');
    expect(toShown(3.654, '%', 'trieu')).toBe('3,65');
    expect(toShown(4.455, 'điểm/5', 'trieu')).toBe('4,46');
    expect(toShown(2.844, 'SP/KH', 'trieu')).toBe('2,84');
    expect(toShown(1970.6, 'TK', 'trieu')).toBe('1.971');
    expect(toShown(0, 'VND', 'trieu')).toBe('0');
    expect(toShown(300_000, 'VND', 'trieu')).toBe('0,3');
    expect(toShown(null, 'VND', 'trieu')).toBe('');
  });

  it('knows the highest target of a unit', () => {
    expect([100, 100.1, null].map((v) => maxExceeded(v, '%'))).toEqual([null, 100, null]);
    expect([5, 45].map((v) => maxExceeded(v, 'điểm/5'))).toEqual([null, 5]);
    expect(maxExceeded(1000, 'TK')).toBeNull();
  });

  it('writes the units in full', () => {
    const text = {
      money: { dong: 'đồng', nghin: 'nghìn đồng', trieu: 'triệu đồng', ty: 'tỷ đồng' },
      units: {
        accounts: 'tài khoản',
        customers: 'khách hàng',
        contracts: 'hợp đồng',
        qrCodes: 'mã QR',
        pointsOf5: 'điểm (thang 5)',
        points: 'điểm',
        productsPerCustomer: 'sản phẩm/khách',
        cards: 'thẻ',
        cases: 'vụ',
      },
    };
    expect(unitName('VND', 'trieu', text)).toBe('triệu đồng');
    expect(unitName('TK', 'trieu', text)).toBe('tài khoản');
    expect(unitName('điểm/5', 'trieu', text)).toBe('điểm (thang 5)');
    expect(unitName('SP/KH', 'trieu', text)).toBe('sản phẩm/khách');
    expect(unitName('VND', 'ty', text)).toBe('tỷ đồng');
    expect(unitName('%', 'trieu', text)).toBe('%');
  });

  it('types back every amount it puts in an input, in any money unit', () => {
    const amount = 2_681_855_600_001;
    for (const money of MONEY_UNITS) {
      expect(fromInput(toInput(amount, 'VND', money), 'VND', money)).toBe(amount);
    }
  });

  it('evaluates formulas against the row values', () => {
    const vars = { TT26: 2_438_050_000_000, CN: 2_681_855_000_000 };
    expect(isFormula('=TT26*1,1')).toBeTrue();
    expect(isFormula('+10%')).toBeTrue();
    expect(isFormula('123')).toBeFalse();
    expect(evaluate('=TT26*1,1', vars, 1e6)).toEqual({ value: 2_681_855_000_000 });
    expect(evaluate('=CN*25%', vars, 1e6)).toEqual({ value: 670_463_750_000 });
    expect(evaluate('+10%', vars, 1e6)).toEqual({ value: 2_681_855_000_000 });
    expect(evaluate('=(TT26+CN)/2', { TT26: 10, CN: 20 }, 1)).toEqual({ value: 15 });
  });

  it('reports unknown names, missing values and bad syntax', () => {
    expect(evaluate('=TT99', { TT26: 1 }, 1)).toEqual({ error: 'unknownName', name: 'TT99' });
    expect(evaluate('=MT26', { MT26: null }, 1)).toEqual({ error: 'missingValue', name: 'MT26' });
    expect(evaluate('=TT26*(', { TT26: 1 }, 1)).toEqual({ error: 'syntax' });
    expect(evaluate('=TT26-5', { TT26: 1 }, 1)).toEqual({ error: 'invalid' });
  });

  it('names periods and writes percentages the same way everywhere', () => {
    const names = { quarterN: 'Quý {n}', monthN: 'Tháng {n}' };
    expect(['2026', '2026-Q4', '2026-M03'].map((code) => periodName(code, names))).toEqual([
      '2026',
      'Quý 4/2026',
      'Tháng 3/2026',
    ]);
    expect([68.421, 100, null].map(percentText)).toEqual(['68,4%', '100%', '—']);
  });
});
