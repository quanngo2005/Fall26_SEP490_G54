import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignDetail } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignPlanCustomersModalComponent } from './campaign-plan-customers-modal.component';

const customer = (id: string, customerCif: string | null) => ({
  id,
  customerName: `Khách ${id}`,
  customerCif,
  phone: '0901234567',
});
const list = (items: unknown[], totalCount = items.length) =>
  of({ page: { items, totalCount, page: 1, pageSize: 10 }, summary: {} });

describe('CampaignPlanCustomersModalComponent', () => {
  const api = { list: jasmine.createSpy('list') };

  const open = () => {
    const fixture = TestBed.createComponent(CampaignPlanCustomersModalComponent);
    fixture.componentRef.setInput('campaign', { id: 'c1', code: 'CMP-1' } as CampaignDetail);
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  beforeEach(() => {
    api.list.calls.reset();
    api.list.and.returnValue(list([customer('a', '0012345'), customer('b', null)], 12));
    TestBed.configureTestingModule({
      imports: [CampaignPlanCustomersModalComponent],
      providers: [{ provide: CampaignCustomerService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('lists the customers page by page', () => {
    const { fixture, root } = open();
    const rows = [...root.querySelectorAll('tbody tr')].map((row) => row.textContent);
    expect(rows[0]).toContain('0012345');
    expect(rows[1]).toContain('Chưa có CIF');

    root.querySelector<HTMLButtonElement>('button[aria-label="Next page"]')!.click();
    fixture.detectChanges();
    expect(api.list).toHaveBeenCalledWith('c1', { search: '', page: 2, pageSize: 10 });
  });

  it('searches from the first page and says when nobody is found', async () => {
    const { fixture, root } = open();
    api.list.and.returnValue(list([]));
    const input = root.querySelector('input')!;
    input.value = ' hằng ';
    input.dispatchEvent(new Event('input'));
    await new Promise((resolve) => setTimeout(resolve, 700));
    fixture.detectChanges();

    expect(api.list.calls.mostRecent().args).toEqual([
      'c1',
      { search: 'hằng', page: 1, pageSize: 10 },
    ]);
    expect(root.textContent).toContain('Không tìm thấy khách.');
  });

  it('offers to retry when loading fails', () => {
    api.list.and.returnValue(throwError(() => new Error('500')));
    const { fixture, root } = open();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Không tải được');

    api.list.and.returnValue(list([customer('a', null)]));
    root.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    fixture.detectChanges();
    expect(root.querySelectorAll('tbody tr').length).toBe(1);
  });
});
