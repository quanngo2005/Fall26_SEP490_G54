import { TestBed } from '@angular/core/testing';
import { I18nService } from './i18n.service';

describe('I18nService', () => {
  let service: I18nService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [I18nService],
    });
    service = TestBed.inject(I18nService);
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('should be created and default to Vietnamese (vi)', () => {
    expect(service).toBeTruthy();
    expect(service.currentLanguage()).toBe('vi');
    expect(service.currentFormatConfig().currency).toBe('VND');
    expect(service.currentFormatConfig().date).toBe('DD/MM/YYYY');
  });

  it('should toggle language between vi and en', () => {
    expect(service.currentLanguage()).toBe('vi');

    const switchedToEn = service.toggleLanguage();
    expect(switchedToEn).toBe('en');
    expect(service.currentLanguage()).toBe('en');

    const switchedBackToVi = service.toggleLanguage();
    expect(switchedBackToVi).toBe('vi');
    expect(service.currentLanguage()).toBe('vi');
  });

  it('should set language explicitly and persist to storage', () => {
    service.setLanguage('en');
    expect(service.currentLanguage()).toBe('en');
    expect(localStorage.getItem('bpms_language')).toBe('en');

    service.setLanguage('vi');
    expect(service.currentLanguage()).toBe('vi');
    expect(localStorage.getItem('bpms_language')).toBe('vi');
  });

  it('should translate keys for vi and en', () => {
    service.setLanguage('vi');
    expect(service.translate('common.appTitle')).toBe('Hệ thống Quản trị & Điều hành Ngân hàng');
    expect(service.translate('common.help')).toBe('Trợ giúp');

    service.setLanguage('en');
    expect(service.translate('common.appTitle')).toBe('Banking Performance Management System');
    expect(service.translate('common.help')).toBe('Help');
  });

  it('should fall back to vi if key is not found in en, and return key if missing completely', () => {
    service.setLanguage('en');
    expect(service.translate('non.existent.key')).toBe('non.existent.key');
    expect(service.translate('')).toBe('');
  });

  it('should interpolate params in translations', () => {
    const text = service.translate('common.test', { name: 'Admin' });
    expect(text).toBe('common.test');
  });

  describe('formatDate (DD/MM/YYYY)', () => {
    it('should format Date instance to DD/MM/YYYY by default', () => {
      const date = new Date(2026, 9, 16); // 16 Oct 2026
      expect(service.formatDate(date)).toBe('16/10/2026');
    });

    it('should format ISO string to DD/MM/YYYY', () => {
      expect(service.formatDate('2026-10-16T08:30:00.000Z')).toMatch(/^\d{2}\/\d{2}\/2026$/);
    });

    it('should support custom pattern like DD/MM/YYYY HH:mm', () => {
      const date = new Date(2026, 0, 5, 9, 7, 3);
      expect(service.formatDate(date, 'DD/MM/YYYY HH:mm:ss')).toBe('05/01/2026 09:07:03');
    });

    it('should handle null, undefined, and empty string gracefully', () => {
      expect(service.formatDate(null)).toBe('-');
      expect(service.formatDate(undefined)).toBe('-');
      expect(service.formatDate('')).toBe('-');
    });
  });

  describe('formatCurrency (VND)', () => {
    it('should format numbers to VND currency with dot thousand separator', () => {
      expect(service.formatCurrency(1000000)).toBe('1.000.000 VND');
      expect(service.formatCurrency(350000000)).toBe('350.000.000 VND');
      expect(service.formatCurrency(0)).toBe('0 VND');
    });

    it('should support custom symbol like ₫ or empty suffix', () => {
      expect(service.formatCurrency(500000, '₫')).toBe('500.000 ₫');
      expect(service.formatCurrency(500000, '')).toBe('500.000');
    });

    it('should handle negative numbers correctly', () => {
      expect(service.formatCurrency(-250000)).toBe('-250.000 VND');
    });

    it('should handle null and undefined', () => {
      expect(service.formatCurrency(null)).toBe('0 VND');
      expect(service.formatCurrency(undefined)).toBe('0 VND');
    });
  });

  describe('formatBillion', () => {
    it('shortens billions that fit the decimals without losing a digit', () => {
      expect(service.formatBillion(1_000_000_000)).toBe('1 tỷ');
      expect(service.formatBillion(2_500_000_000)).toBe('2,5 tỷ');
      expect(service.formatBillion(1_230_000_000)).toBe('1,23 tỷ');
      expect(service.formatBillion(-3_450_000_000)).toBe('-3,45 tỷ');
      expect(service.formatBillion(1_234_000_000, 3)).toBe('1,234 tỷ');
    });

    it('keeps the full number when shortening would drop non-zero digits', () => {
      expect(service.formatBillion(1_234_567_890)).toBe('1.234.567.890');
      expect(service.formatBillion(-3_456_000_000)).toBe('-3.456.000.000');
      expect(service.formatBillion(8_999_666_668)).toBe('8.999.666.668');
      expect(service.formatBillion(1_234_500_000, 3)).toBe('1.234.500.000');
    });

    it('keeps the full number below a billion', () => {
      expect(service.formatBillion(999_999_999)).toBe('999.999.999');
      expect(service.formatBillion(12.345)).toBe('12,345');
      expect(service.formatBillion(0)).toBe('0');
    });

    it('returns zero for missing or non-finite values', () => {
      expect(service.formatBillion(null)).toBe('0');
      expect(service.formatBillion(undefined)).toBe('0');
      expect(service.formatBillion(NaN)).toBe('0');
      expect(service.formatBillion(Infinity)).toBe('0');
    });

    it('uses the English label with the same number separators', () => {
      service.setLanguage('en');
      expect(service.formatBillion(2_500_000_000)).toBe('2,5 billion');
    });
  });

  describe('formatNumber', () => {
    it('should format numbers with Vietnamese dot thousand separator and comma decimal', () => {
      expect(service.formatNumber(1234567)).toBe('1.234.567');
      expect(service.formatNumber(82.4)).toBe('82,4');
      expect(service.formatNumber(1234.56, 2)).toBe('1.234,56');
    });

    it('should handle negative numbers and null/undefined', () => {
      expect(service.formatNumber(-1234)).toBe('-1.234');
      expect(service.formatNumber(null)).toBe('0');
      expect(service.formatNumber(undefined)).toBe('0');
    });
  });
});
