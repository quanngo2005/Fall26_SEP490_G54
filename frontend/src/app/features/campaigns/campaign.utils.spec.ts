import { TestBed } from '@angular/core/testing';
import { CampaignCustomer } from '../../core/campaign-customer.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { contactResultText, daysBetween, foldText, periodRange } from './campaign.utils';

describe('contactResultText', () => {
  const at = new Date(2026, 11, 1, 9, 30).toISOString();
  const cases: [Partial<CampaignCustomer>, string, string][] = [
    [{ contactStatus: 'NOT_CONTACTED' }, 'Chưa liên hệ', 'Not contacted yet'],
    [{ contactStatus: 'CALLED', callAnswered: true }, 'Gọi thành công', 'Call answered'],
    [
      { contactStatus: 'CALLED', callAnswered: false, missedCallCount: 2 },
      'Không nghe máy 2 lần',
      'Missed calls: 2',
    ],
    [
      { contactStatus: 'APPOINTMENT_SET', appointmentAt: at },
      'Đã hẹn gặp vào 01/12/2026 09:30',
      'Meeting set for 01/12/2026 09:30',
    ],
    [{ contactStatus: 'MET', metAt: at }, 'Đã gặp vào 01/12/2026 09:30', 'Met on 01/12/2026 09:30'],
    [
      { contactStatus: 'CLOSED', closedWorkTypeName: 'Mở thẻ' },
      'Đã chốt được sản phẩm Mở thẻ',
      'Closed with product Mở thẻ',
    ],
    [
      { contactStatus: 'LOST', lostReason: 'UNREACHABLE', lostNote: null },
      'Không thành công: Không liên lạc được',
      'Unsuccessful: Unreachable',
    ],
    [
      { contactStatus: 'LOST', lostReason: 'OTHER', lostNote: 'Khách chuyển nơi ở' },
      'Không thành công: Khác (Khách chuyển nơi ở)',
      'Unsuccessful: Other (Khách chuyển nơi ở)',
    ],
  ];

  for (const [customer, vi, en] of cases) {
    it(`reads ${customer.contactStatus} as "${vi}" and follows the language`, () => {
      const i18n = TestBed.inject(I18nService);
      i18n.setLanguage('vi');
      expect(contactResultText(i18n, customer as CampaignCustomer)).toBe(vi);
      i18n.setLanguage('en');
      expect(contactResultText(i18n, customer as CampaignCustomer)).toBe(en);
      i18n.setLanguage('vi');
    });
  }
});

describe('campaign list helpers', () => {
  it('folds accents and case so a search matches either way', () => {
    expect(foldText(' Tiền GỬI Đông ')).toBe('tien gui dong');
  });

  it('counts days and fills this month, quarter and year, leap February included', () => {
    expect(daysBetween('2027-02-27', '2027-03-01')).toBe(2);
    expect(daysBetween('2027-03-01', '2027-02-27')).toBe(-2);
    expect(periodRange('month', '2028-02-10')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
    expect(periodRange('quarter', '2027-12-31')).toEqual({ from: '2027-10-01', to: '2027-12-31' });
    expect(periodRange('year', '2027-06-01')).toEqual({ from: '2027-01-01', to: '2027-12-31' });
    expect(periodRange('custom', '2027-06-01')).toEqual({ from: '', to: '' });
  });
});
