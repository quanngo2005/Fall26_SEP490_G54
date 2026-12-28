import { TestBed } from '@angular/core/testing';
import { CampaignCustomer } from '../../core/campaign-customer.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { contactResultText } from './campaign.utils';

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
