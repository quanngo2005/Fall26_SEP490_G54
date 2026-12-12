import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { BillionPipe } from './billion.pipe';

describe('BillionPipe', () => {
  afterEach(() => localStorage.removeItem('bpms_language'));

  it('delegates to the formatter and uses the current language on each transform', () => {
    const i18n = TestBed.inject(I18nService);
    const pipe = TestBed.runInInjectionContext(() => new BillionPipe());
    i18n.setLanguage('vi');
    expect(pipe.transform(1_200_000_000, 1)).toBe('1,2 tỷ');
    expect(pipe.transform(1_230_000_000, 1)).toBe('1.230.000.000');
    expect(pipe.transform(950_000_000)).toBe('950.000.000');
    expect(pipe.transform(null)).toBe('0');

    i18n.setLanguage('en');
    expect(pipe.transform(1_200_000_000, 1)).toBe('1,2 billion');
  });
});
